using System;
using System.Collections.Generic;
using System.Linq;
using Client.ViewModel.Contextes.HeroesSelectionDialog;
using Client.ViewModel.Contextes.LiveArenaDraftDialog;
using Client.ViewModel.DTO;
using RaidLABot.Shared;
using SharedModel.Meta.LiveArena.Dto;

namespace RaidLABot;

/// <summary>
/// Plays the draft through the same handlers the game's buttons use: tap champions / slots, then Confirm.
///
/// Each of our turns: wait a random action delay, make the selection (verifying each tap took effect),
/// wait again, then confirm. If the selection is incomplete (e.g. every listed champion is unavailable),
/// Confirm still goes through and the game's own auto-pick fills the rest, so a turn never times out.
/// </summary>
internal static class DraftActions
{
    // If it's still our turn this long after pressing Confirm (and the game isn't busy sending it),
    // the press was missed: press once more. Never more than once, so the bot can't spam the server.
    const float ConfirmRetryAfter = 8f;
    static readonly Random random = new();

    enum Step { Waiting, Selected, Confirmed, Retried }

    static string turnKey = "";
    static Step step;
    static float nextActionAt;

    /// <summary>True while the bot itself is calling game handlers (lets the hooks label actions as bot vs. player).</summary>
    public static bool BotIsActing { get; private set; }

    public static void Reset() => turnKey = "";

    static bool IsOurPhase(LiveArenaDraftTurnType phase) =>
        phase is LiveArenaDraftTurnType.HeroPick or LiveArenaDraftTurnType.HeroBan or LiveArenaDraftTurnType.LeaderSlotSelection;

    public static void Tick(IterativeHeroSelectionStateContext draft, BotSettings settings, float now)
    {
        bool myTurn = draft._isPlayerTurn.Value;
        var phase = draft.PhaseType;

        string key = $"{phase}/{draft._phase.Value}/{myTurn}";
        if (key != turnKey)
        {
            turnKey = key;
            step = Step.Waiting;
            nextActionAt = now + (float)settings.NextActionDelay(random);
            if (myTurn && IsOurPhase(phase)) Bot.Note($"my turn: {Label(phase)}");
        }

        // Only pick, ban and leader turns need us; other phases (e.g. StartBattle) are driven by the game.
        // While the game is sending a turn (_executingCmd) we never press anything.
        if (!IsOurPhase(phase) || !myTurn || draft._executingCmd || now < nextActionAt) return;

        switch (step)
        {
            case Step.Waiting:
                RunAsBot(() => MakeSelection(draft, settings, phase));
                step = Step.Selected;
                nextActionAt = now + (float)settings.NextActionDelay(random) / 2; // a short pause before confirming
                break;

            case Step.Selected:
                Bot.Note($"confirming {Label(phase)}" + (draft._canPressConfirm.Value ? "" : " (incomplete, the game fills the rest)"));
                RunAsBot(draft.ConfirmImpl);
                step = Step.Confirmed;
                nextActionAt = now + ConfirmRetryAfter;
                break;

            case Step.Confirmed:
                Bot.Note($"Confirm didn't register, pressing it once more ({Label(phase)})");
                RunAsBot(draft.ConfirmImpl);
                step = Step.Retried;
                break;

            case Step.Retried:
                break; // pressed twice already; the game's own turn timer finishes the turn
        }
    }

    static void MakeSelection(IterativeHeroSelectionStateContext draft, BotSettings settings, LiveArenaDraftTurnType phase)
    {
        try
        {
            switch (phase)
            {
                case LiveArenaDraftTurnType.HeroPick: SelectPicks(draft, settings); break;
                case LiveArenaDraftTurnType.HeroBan: SelectBan(draft, settings); break;
                case LiveArenaDraftTurnType.LeaderSlotSelection: SelectLeader(draft, settings); break;
            }
        }
        catch (Exception e)
        {
            Bot.Note($"couldn't make the {Label(phase)} selection, the game will choose: {e.Message}");
            Plugin.Logger.LogError(e);
        }
    }

    static void RunAsBot(Action action)
    {
        BotIsActing = true;
        try { action(); }
        finally { BotIsActing = false; }
    }

    public static string Label(LiveArenaDraftTurnType phase) => phase switch
    {
        LiveArenaDraftTurnType.HeroPick => "pick",
        LiveArenaDraftTurnType.HeroBan => "ban",
        LiveArenaDraftTurnType.LeaderSlotSelection => "leader",
        _ => phase.ToString(),
    };

    // ------------------------------------------------------------------ Picks

    /// <summary>
    /// Taps champions from the pick order until the turn's slots are filled (the game enables Confirm).
    /// Champions already taken, locked, or not offered are skipped. <see cref="TeamPlanner"/> may take a
    /// champion further down the order when the next one would leave the team short of its tag minimums.
    /// </summary>
    static void SelectPicks(IterativeHeroSelectionStateContext draft, BotSettings settings)
    {
        var tiles = new Dictionary<int, SelectableHeroAvatarContext>();
        foreach (var tile in GameState.Items(draft._pickingCollection.Heroes))
            tiles[tile.Avatar.EntityId] = tile;

        var team = SquadHeroIds(draft._mySquad).Where(id => id != 0).ToList();
        var available = new List<int>();
        foreach (int heroId in settings.PickHeroIds)
        {
            if (team.Contains(heroId)) continue;
            string name = GameData.HeroName(heroId);
            if (!tiles.TryGetValue(heroId, out var tile))
                Bot.Note($"  {name} isn't offered in this draft, skipping", showInStatus: false);
            else if (tile.Locked)
                Bot.Note($"  {name} is unavailable (taken or locked), skipping", showInStatus: false);
            else
                available.Add(heroId);
        }

        int openSlots = draft._mySquad.SlotsCount - team.Count;
        int picked = 0;
        bool notedShortfall = false;
        while (!TurnComplete(draft)
               && TeamPlanner.NextPick(TagsOf(team, settings), TagsOf(available, settings), openSlots, settings.Tags) is { } choice)
        {
            int heroId = available[choice.Index];
            string name = GameData.HeroName(heroId);
            if (choice.Missing > 0 && !notedShortfall)
            {
                notedShortfall = true;
                Bot.Note("  your team minimums can't all be met with the champions left, getting as close as possible", showInStatus: false);
            }
            if (choice.Index > 0)
            {
                var passed = available.Take(choice.Index).Select(GameData.HeroName);
                Bot.Note($"  picking {name} before {string.Join(", ", passed)} to keep your team minimums");
            }
            available.RemoveAt(choice.Index);

            var tile = tiles[heroId];
            tile.OnClick(tile.Avatar, OnClickDelayType.Short, false); // the same call a real tap makes
            if (IsSelected(draft, heroId))
            {
                picked++;
                team.Add(heroId);
                openSlots--;
                Bot.Note($"  picked {name}");
            }
            else Bot.Note($"  tapped {name} but it wasn't selected", showInStatus: false);
        }

        if (!TurnComplete(draft))
            Bot.Note($"  picked {picked} from your list, the game will fill the rest");
    }

    static List<IReadOnlyList<string>> TagsOf(List<int> heroIds, BotSettings settings) =>
        heroIds.Select(id => settings.TagsOf(GameData.HeroName(id))).ToList();

    static bool TurnComplete(IterativeHeroSelectionStateContext draft)
    {
        draft.CheckCanPressConfirm();
        return draft._canPressConfirm.Value;
    }

    static bool IsSelected(IterativeHeroSelectionStateContext draft, int heroId)
    {
        if (SquadHeroIds(draft._mySquad).Contains(heroId)) return true;
        var selected = draft._pickingCollection?.SelectedHeroesIds;
        if (selected != null) for (int i = 0; i < selected.Count; i++) if (selected[i] == heroId) return true;
        return false;
    }

    // ------------------------------------------------------------------ Ban and leader

    static void SelectBan(IterativeHeroSelectionStateContext draft, BotSettings settings)
    {
        var enemySquad = draft._enemySquad;
        var enemies = GameState.Items(enemySquad._squad).Select(EnemyNames).ToList();
        Bot.Note($"  enemy team: {string.Join(", ", enemies.Select(e => e?.Name ?? "?"))}", showInStatus: false);

        foreach (string wanted in settings.BanNames)
        {
            int slot = enemies.FindIndex(e => e != null && e.IsNamed(wanted));
            if (slot < 0) continue;
            if (SelectSlot(draft, enemySquad, slot))
            {
                Bot.Note($"  banning {enemies[slot].Name}");
                return;
            }
            Bot.Note($"  couldn't select {enemies[slot].Name} to ban, trying the next", showInStatus: false);
        }
        Bot.Note("  no champion from your ban list could be banned, using the game's suggested ban");
    }

    /// <summary>
    /// Makes the first champion from the leader list leader. Skips champions the opponent banned
    /// (a banned champion can't lead) and moves on if a slot can't be selected.
    /// </summary>
    static void SelectLeader(IterativeHeroSelectionStateContext draft, BotSettings settings)
    {
        var mySquad = draft._mySquad;
        var team = SquadHeroIds(mySquad);
        var slots = GameState.Items(mySquad._squad).ToList();
        foreach (int heroId in settings.LeaderHeroIds)
        {
            int slot = team.IndexOf(heroId);
            if (slot < 0) continue;
            string name = GameData.HeroName(heroId);
            if (slot < slots.Count && IsBlocked(slots[slot]))
            {
                Bot.Note($"  {name} was banned, trying the next leader", showInStatus: false);
                continue;
            }
            if (SelectSlot(draft, mySquad, slot))
            {
                Bot.Note($"  leader: {name}");
                return;
            }
            Bot.Note($"  couldn't make {name} leader, trying the next", showInStatus: false);
        }
        Bot.Note("  no leader from your list could be chosen, using the game's choice");
    }

    /// <summary>
    /// True if the opponent banned this squad slot. Uses only the ban-specific flags: the general
    /// IsLocked flag may be set on every slot once picks are confirmed, so it can't tell a ban apart.
    /// </summary>
    static bool IsBlocked(SelectableHeroSlotContext slot)
    {
        try { return slot.SquadSlotBlocked || slot._isSquadSlotBlocked.Value; }
        catch (Exception e) { Plugin.Logger.LogWarning("slot blocked check: " + e.Message); return false; }
    }

    /// <summary>
    /// Selects a squad slot (ban or leader) the way a tap on it does, through the squad's own slot-tap
    /// handler, and verifies it by the game enabling Confirm with that slot chosen.
    /// </summary>
    static bool SelectSlot(IterativeHeroSelectionStateContext draft, IterativeHeroSquadContext squad, int slot)
    {
        // Already visibly chosen: tapping again could undo it. (Stricter than SlotChosen: if the game
        // pre-selected its own choice, Confirm is enabled without our slot being chosen.)
        if (SelectedSlot(squad) == slot && TurnComplete(draft)) return true;
        var slots = GameState.Items(squad._squad).ToList();
        if (slot >= slots.Count) return false;
        squad.OnHeroSlotClick(slots[slot], OnClickDelayType.Short, false);
        return SlotChosen(draft, squad, slot);
    }

    /// <summary>Confirm is enabled and no other slot of this squad shows as selected.</summary>
    static bool SlotChosen(IterativeHeroSelectionStateContext draft, IterativeHeroSquadContext squad, int slot)
    {
        if (!TurnComplete(draft)) return false;
        int selected = SelectedSlot(squad);
        return selected == slot || selected == -1; // the leader choice isn't always shown via the "selected" flag
    }

    /// <summary>
    /// The selected slot index in a squad, or -1 if none. Reads each slot's own "selected" flag:
    /// the squad's SelectedSlotIndex is a nullable that throws when read while nothing is selected.
    /// </summary>
    static int SelectedSlot(IterativeHeroSquadContext squad)
    {
        int index = 0;
        foreach (var slot in GameState.Items(squad._squad))
        {
            if (slot._isSelected.Value) return index;
            index++;
        }
        return -1;
    }

    // ------------------------------------------------------------------ Helpers

    /// <summary>Index of a slot within its squad, or -1.</summary>
    public static int SlotIndex(IterativeHeroSquadContext squad, HeroSlotContext slot)
    {
        int index = 0;
        foreach (var s in GameState.Items(squad._squad))
        {
            if (s.Pointer == slot.Pointer) return index;
            index++;
        }
        return -1;
    }

    /// <summary>Hero ids in squad slot order (0 for an empty slot).</summary>
    public static List<int> SquadHeroIds(IterativeHeroSquadContext squad)
    {
        var ids = new List<int>(squad.SlotsCount);
        for (int i = 0; i < squad.SlotsCount; i++) ids.Add(squad.HeroIdFromSlot(i));
        return ids;
    }

    /// <summary>Enemy champion names from the same catalogue the ban list uses, falling back to the on-screen name.</summary>
    static ChampionInfo EnemyNames(SelectableHeroSlotContext slot)
    {
        var avatar = slot.Hero;
        if (avatar == null) return null;
        var known = GameData.ChampionNames(avatar._typeId.Value);
        if (known != null) return known;
        string shown = avatar._name?.Value;
        return shown == null ? null : new ChampionInfo { Name = shown, InternalName = shown };
    }

    /// <summary>Both teams and the bans as the draft shows them (a ban blocks a squad slot).</summary>
    public static DraftOutcome ReadOutcome(IterativeHeroSelectionStateContext draft)
    {
        var team = new List<string>();
        string opponentBanned = "";
        var mySlots = GameState.Items(draft._mySquad._squad).ToList();
        var myIds = SquadHeroIds(draft._mySquad);
        for (int i = 0; i < myIds.Count; i++)
        {
            string name = myIds[i] == 0 ? "" : GameData.HeroName(myIds[i]);
            team.Add(name);
            if (i < mySlots.Count && IsBlocked(mySlots[i])) opponentBanned = name;
        }

        var opponents = new List<string>();
        string youBanned = "";
        foreach (var slot in GameState.Items(draft._enemySquad._squad))
        {
            string name = EnemyNames(slot)?.Name ?? "";
            opponents.Add(name);
            if (IsBlocked(slot)) youBanned = name;
        }
        return new DraftOutcome(team, opponents, youBanned, opponentBanned);
    }

    public static void LogDiagnostics(IterativeHeroSelectionStateContext draft)
    {
        Plugin.Logger.LogInfo($"  draft: active={GameState.DraftActive} phase={draft.PhaseType} step={draft._phase.Value} " +
                              $"myTurn={draft._isPlayerTurn.Value} canConfirm={draft._canPressConfirm.Value} busy={draft._executingCmd}");
        Plugin.Logger.LogInfo($"  my team: [{string.Join(", ", SquadHeroIds(draft._mySquad).Select(id => id == 0 ? "-" : GameData.HeroName(id)))}] selected slot {SelectedSlot(draft._mySquad)}");
        Plugin.Logger.LogInfo($"  enemy team: [{string.Join(", ", GameState.Items(draft._enemySquad._squad).Select(s => EnemyNames(s)?.Name ?? "?"))}] selected slot {SelectedSlot(draft._enemySquad)}");
    }
}
