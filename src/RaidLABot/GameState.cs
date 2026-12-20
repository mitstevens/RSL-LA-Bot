using System;
using System.Collections.Generic;
using Client.MVVM.Base.ViewModel.Contexts;
using Il2CppInterop.Runtime.InteropTypes;
using Client.ViewModel.Contextes;
using Client.ViewModel.Contextes.BattleFinishDialog;
using Client.ViewModel.Contextes.LiveArenaBattleFinishOverlay;
using Client.ViewModel.Contextes.LiveArenaDialog.Tabs.Battle;
using Client.ViewModel.Contextes.LiveArenaDraftDialog;
using Client.ViewModel.Contextes.LiveArenaMatchFailedDialog;
using ECS.ViewModel;
using ECS.ViewModel.BattleView;
using RaidLABot.Shared;

namespace RaidLABot;

/// <summary>
/// The Live Arena screens currently alive in the game, captured by <see cref="Hooks"/>.
/// Only touched from Unity's main thread (hooks and Update both run there).
/// </summary>
internal static class GameState
{
    public static LiveArenaBattleTabContext Lobby;
    public static bool Searching;
    public static LiveArenaMatchFailedDialogContext MatchFailed;
    public static IterativeHeroSelectionStateContext Draft;
    public static bool DraftActive;
    public static BattleHUDContext BattleHud;
    public static bool InLiveBattle;
    /// <summary>The battle screen; its battle mode holds the running battle's state and accepts target taps.</summary>
    public static BattleViewContext BattleView;
    /// <summary>A Live Arena draft was shown since the last battle started, so the next battle is a Live Arena one.</summary>
    public static bool DraftSinceLastBattle;
    public static BattleFinishLiveArenaDialogContext ResultDialog;
    public static LiveArenaBattleFinishOverlayContext ResultOverlay;
    public static float ResultShownAt;
    /// <summary>The game's resource refill popup (any resource), and when it last opened.</summary>
    public static ResourceRefillOverlayContext RefillPopup;
    public static float RefillPopupShownAt = float.MinValue;
    public static int Wins, Losses;
    static bool resultRecorded; // for the current match

    /// <summary>A new match has begun (its draft opened), so its result hasn't been counted yet.</summary>
    public static void BeginMatch() => resultRecorded = false;

    /// <summary>The battle is over: forget it, so the next battle never sees this one's battle screen.</summary>
    public static void EndBattle()
    {
        InLiveBattle = false;
        BattleView = null;
    }

    public static void ResetResults()
    {
        Wins = Losses = 0;
        resultRecorded = false;
    }

    /// <summary>
    /// Counts a match result. A match can end on either result screen (and a screen can refresh), so only
    /// the first result reported for each match is counted. Returns false if this match was already counted.
    /// </summary>
    public static bool RecordResult(MatchResult result)
    {
        if (resultRecorded) return false;
        resultRecorded = true;
        if (result == MatchResult.Victory) Wins++; else Losses++;
        return true;
    }

    /// <summary>The entries of a game UI list.</summary>
    public static IEnumerable<T> Items<T>(ContextList<T> list) where T : Il2CppObjectBase
    {
        var inner = list._list;
        for (int i = 0; i < inner.Count; i++) yield return inner[i];
    }

    /// <summary>True if the wrapper still points at a live game object.</summary>
    public static bool IsAlive(Il2CppObjectBase obj)
    {
        try { return obj != null && obj.Pointer != IntPtr.Zero && !obj.WasCollected; }
        catch { return false; }
    }

    public static string StageName()
    {
        if (IsAlive(ResultOverlay) || IsAlive(ResultDialog)) return "Result screen";
        if (InLiveBattle) return "Battle";
        if (DraftActive) return "Draft";
        if (Searching) return "Searching for opponent";
        if (IsAlive(Lobby)) return "Live Arena";
        return "Not on Live Arena";
    }
}
