using System;
using HarmonyLib;
using UnityEngine;
using Client.ViewModel.Contextes;
using Client.ViewModel.Contextes.BattleFinishDialog;
using Client.ViewModel.Contextes.HeroesSelectionDialog;
using Client.ViewModel.DTO;
using Client.ViewModel.Contextes.LiveArenaBattleFinishOverlay;
using Client.ViewModel.Contextes.LiveArenaDialog.Tabs.Battle;
using Client.ViewModel.Contextes.LiveArenaDraftDialog;
using Client.ViewModel.Contextes.LiveArenaMatchFailedDialog;
using Client.ViewModel.Contextes.LiveArenaMatchMakingDialog;
using SharedModel.Battle.Core.Result;
using RaidLABot.Shared;
using ECS.ViewModel;
using ECS.ViewModel.BattleView;

namespace RaidLABot;

/// <summary>
/// Postfixes on Live Arena screens that record which screen is currently up (see <see cref="GameState"/>).
/// Installed one by one by <see cref="Plugin"/>; each must target a method declared on that exact type.
/// Hooks run inside the game's own calls, so they must never throw.
/// </summary>
[HarmonyPatch]
internal static class Hooks
{
    static void Event(string text) => Bot.Note("[game] " + text, showInStatus: false);

    // ---- Live Arena lobby
    [HarmonyPostfix, HarmonyPatch(typeof(LiveArenaBattleTabContext), nameof(LiveArenaBattleTabContext.Initialize))]
    static void LobbyOpened(LiveArenaBattleTabContext __instance)
    {
        GameState.Lobby = __instance;
        // The Live Arena screen can't open during a battle. Clearing the flag here means a battle whose
        // end the game never reported can't leave the bot waiting forever.
        GameState.EndBattle();
        Event("Live Arena screen opened");
    }

    [HarmonyPostfix, HarmonyPatch(typeof(LiveArenaBattleTabContext), nameof(LiveArenaBattleTabContext.Refresh))]
    static void LobbyRefreshed(LiveArenaBattleTabContext __instance) => GameState.Lobby = __instance;

    // ---- Matchmaking
    [HarmonyPostfix, HarmonyPatch(typeof(LiveArenaMatchMakingDialogContext), nameof(LiveArenaMatchMakingDialogContext.OnEnabled))]
    static void SearchShown() { GameState.Searching = true; Event("searching for opponent"); }

    [HarmonyPostfix, HarmonyPatch(typeof(LiveArenaMatchMakingDialogContext), nameof(LiveArenaMatchMakingDialogContext.OnDisabled))]
    static void SearchHidden() => GameState.Searching = false;

    [HarmonyPostfix, HarmonyPatch(typeof(LiveArenaMatchMakingDialogContext), nameof(LiveArenaMatchMakingDialogContext.OpenDraftDialog))]
    static void OpponentFound() => Event("opponent found, draft starting");

    [HarmonyPostfix, HarmonyPatch(typeof(LiveArenaMatchFailedDialogContext), nameof(LiveArenaMatchFailedDialogContext.OnEnabled))]
    static void SearchFailed(LiveArenaMatchFailedDialogContext __instance) { GameState.MatchFailed = __instance; Event("no opponent found"); }

    // ---- Draft
    [HarmonyPostfix, HarmonyPatch(typeof(IterativeHeroSelectionStateContext), nameof(IterativeHeroSelectionStateContext.OnEnabled))]
    static void DraftShown(IterativeHeroSelectionStateContext __instance)
    {
        GameState.Draft = __instance;
        GameState.DraftActive = true;
        GameState.DraftSinceLastBattle = true;
        GameState.BeginMatch();
        MatchLog.DraftOpened();
    }

    [HarmonyPostfix, HarmonyPatch(typeof(IterativeHeroSelectionStateContext), nameof(IterativeHeroSelectionStateContext.OnDisabled))]
    static void DraftHidden(IterativeHeroSelectionStateContext __instance)
    {
        GameState.DraftActive = false;
        MatchLog.DraftClosed(__instance);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(IterativeHeroSelectionStateContext), nameof(IterativeHeroSelectionStateContext.Refresh))]
    static void DraftRefreshed(IterativeHeroSelectionStateContext __instance) => GameState.Draft = __instance;

    // ---- Draft diagnostics: record every draft action, by the bot or by the player, so the log shows
    //      exactly which game handlers a manual pick/ban/leader/confirm goes through.
    static string Who => DraftActions.BotIsActing ? "[bot]" : "[you]";

    [HarmonyPrefix, HarmonyPatch(typeof(SelectableHeroAvatarContext), nameof(SelectableHeroAvatarContext.OnClick))]
    static void TileClicked(SelectableHeroAvatarContext __instance, OnClickDelayType __1, bool __2)
    {
        if (!GameState.DraftActive) return;
        try { Plugin.Logger.LogInfo($"{Who} tile tap: {GameData.HeroName(__instance.Avatar.EntityId)} press={__1} flag={__2} locked={__instance.Locked} selected={__instance.Selected}"); }
        catch (Exception e) { Plugin.Logger.LogWarning("tile tap log: " + e.Message); }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(IterativeHeroSquadContext), nameof(IterativeHeroSquadContext.OnHeroSlotClick))]
    static void SquadSlotClicked(IterativeHeroSquadContext __instance, HeroSlotContext __0, OnClickDelayType __1)
    {
        if (!GameState.DraftActive) return;
        try
        {
            int index = DraftActions.SlotIndex(__instance, __0);
            Plugin.Logger.LogInfo($"{Who} squad slot click: slot {index} press={__1}");
        }
        catch (Exception e) { Plugin.Logger.LogWarning("squad slot click log: " + e.Message); }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(IterativeHeroSelectionStateContext), nameof(IterativeHeroSelectionStateContext.ConfirmImpl))]
    static void ConfirmPressed(IterativeHeroSelectionStateContext __instance)
    {
        try
        {
            var team = DraftActions.SquadHeroIds(__instance._mySquad).ConvertAll(id => id == 0 ? "-" : GameData.HeroName(id));
            Plugin.Logger.LogInfo($"{Who} confirm {DraftActions.Label(__instance.PhaseType)}: team [{string.Join(", ", team)}] canConfirm={__instance._canPressConfirm.Value}");
        }
        catch (Exception e) { Plugin.Logger.LogWarning("confirm log: " + e.Message); }
    }

    // ---- Battle
    [HarmonyPostfix, HarmonyPatch(typeof(BattleHUDContext), nameof(BattleHUDContext.OnEnabled))]
    static void HudShown(BattleHUDContext __instance) => GameState.BattleHud = __instance;

    [HarmonyPostfix, HarmonyPatch(typeof(BattleHUDContext), nameof(BattleHUDContext.Refresh))]
    static void HudRefreshed(BattleHUDContext __instance) => GameState.BattleHud = __instance;

    // The battle screen, shown at the start of every battle; BattleActions reads the battle it runs from it.
    [HarmonyPostfix, HarmonyPatch(typeof(BattleViewContext), nameof(BattleViewContext.OnEnabled))]
    static void BattleViewShown(BattleViewContext __instance) => GameState.BattleView = __instance;

    // Live Arena and Live Boss battles share LiveBattleContext, which declares Initialize; only a battle
    // that follows a Live Arena draft counts. Finish is declared on the Live Arena subclass.
    [HarmonyPostfix, HarmonyPatch(typeof(LiveBattleContext), nameof(LiveBattleContext.Initialize))]
    static void LiveBattleStarted()
    {
        if (!GameState.DraftSinceLastBattle)
        {
            // The game initializes a Live Arena battle twice; only the first one starts it.
            Event(GameState.InLiveBattle ? "battle initialized again" : "battle started (not Live Arena, ignored)");
            return;
        }
        GameState.DraftSinceLastBattle = false;
        GameState.InLiveBattle = true;
        Event("battle started");
    }

    [HarmonyPostfix, HarmonyPatch(typeof(LiveArenaBattleContext), nameof(LiveArenaBattleContext.Finish))]
    static void LiveBattleFinished() { GameState.EndBattle(); Event("battle finished"); }

    // ---- Result screens. A battle fought to the end shows the battle summary; a match the opponent
    //      leaves shows the result overlay. Either one reports the match result.
    /// <summary>Counts the result <paramref name="read"/> returns; null means the battle doesn't count.</summary>
    static void ReportResult(Func<MatchResult?> read)
    {
        try
        {
            if (read() is MatchResult result && GameState.RecordResult(result))
            {
                Event(result.ToString().ToLowerInvariant());
                MatchLog.Record(result);
            }
        }
        catch (Exception e) { Plugin.Logger.LogWarning("result read: " + e.Message); }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(BattleFinishLiveArenaDialogContext), nameof(BattleFinishLiveArenaDialogContext.Initialize))]
    static void ResultDialogShown(BattleFinishLiveArenaDialogContext __instance)
    {
        GameState.ResultDialog = __instance;
        GameState.ResultShownAt = Time.realtimeSinceStartup;
        GameState.EndBattle();
        ReportResult(() => __instance._isFriendlyBattle.Value ? null : ToMatchResult((BattleResultType)__instance._battleResultType.Value));
    }

    /// <summary>Live Arena matches end in a victory or a defeat; any other value isn't counted.</summary>
    static MatchResult? ToMatchResult(BattleResultType type) => type switch
    {
        BattleResultType.Victory => MatchResult.Victory,
        BattleResultType.Defeat => MatchResult.Defeat,
        _ => null,
    };

    [HarmonyPostfix, HarmonyPatch(typeof(BattleFinishLiveArenaDialogContext), nameof(BattleFinishLiveArenaDialogContext.CloseImpl))]
    static void ResultDialogClosed() => GameState.ResultDialog = null;

    [HarmonyPostfix, HarmonyPatch(typeof(LiveArenaBattleFinishOverlayContext), nameof(LiveArenaBattleFinishOverlayContext.Refresh))]
    static void ResultOverlayShown(LiveArenaBattleFinishOverlayContext __instance)
    {
        if (GameState.ResultOverlay != null && GameState.ResultOverlay.Pointer == __instance.Pointer) return; // a refresh of the same screen
        GameState.ResultOverlay = __instance;
        GameState.ResultShownAt = Time.realtimeSinceStartup;
        GameState.EndBattle();
        ReportResult(() => __instance._isVictory.Value ? MatchResult.Victory : MatchResult.Defeat);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(LiveArenaBattleFinishOverlayContext), nameof(LiveArenaBattleFinishOverlayContext.Close))]
    static void ResultOverlayClosed() => GameState.ResultOverlay = null;

    // ---- Token refill popup (opened by the game for any resource; the bot only acts on one it asked for)
    [HarmonyPostfix, HarmonyPatch(typeof(ResourceRefillOverlayContext), nameof(ResourceRefillOverlayContext.Initialize))]
    static void RefillPopupShown(ResourceRefillOverlayContext __instance)
    {
        GameState.RefillPopup = __instance;
        GameState.RefillPopupShownAt = Time.realtimeSinceStartup;
        Event("refill popup opened");
    }
}
