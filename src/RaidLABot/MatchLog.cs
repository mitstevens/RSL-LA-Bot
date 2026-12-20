using System;
using System.Collections.Generic;
using System.IO;
using Client.ViewModel.Contextes.LiveArenaDraftDialog;
using RaidLABot.Shared;

namespace RaidLABot;

/// <summary>Both teams of a draft in slot order, and the bans (empty if none).</summary>
internal sealed record DraftOutcome(List<string> Team, List<string> Opponents, string YouBanned, string OpponentBanned);

/// <summary>
/// Keeps the match history file (<see cref="MatchHistory"/>). The teams are read when the draft closes
/// and written with the match result. Rows that can't be written yet (e.g. the file is open in Excel)
/// are kept and written after the next match.
/// </summary>
internal static class MatchLog
{
    static DraftOutcome draft; // the current match's teams, once its draft has closed
    static readonly List<string> unwritten = new();

    public static void DraftOpened() => draft = null;

    public static void DraftClosed(IterativeHeroSelectionStateContext context) => draft = Read(context) ?? draft;

    public static void Record(MatchResult result)
    {
        // A match can end during the draft (the opponent leaves), before the draft has closed.
        var teams = draft ?? (GameState.DraftActive ? Read(GameState.Draft) : null);
        draft = null;
        var none = new List<string>();
        unwritten.Add(MatchHistory.ToCsv(new MatchRecord(DateTime.Now, result, teams?.Team ?? none, teams?.Opponents ?? none,
                                                         teams?.YouBanned ?? "", teams?.OpponentBanned ?? "")));
        try
        {
            MatchHistory.Append(DataPaths.Matches, unwritten);
            unwritten.Clear();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Plugin.Logger.LogWarning($"match history: {e.Message} ({unwritten.Count} match(es) will be written after the next match)");
        }
    }

    static DraftOutcome Read(IterativeHeroSelectionStateContext context)
    {
        if (!GameState.IsAlive(context)) return null;
        try { return DraftActions.ReadOutcome(context); }
        catch (Exception e) { Plugin.Logger.LogWarning("match history, reading the teams: " + e.Message); return null; }
    }
}
