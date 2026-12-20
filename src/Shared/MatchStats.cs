#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace RaidLABot.Shared;

/// <summary>A number of wins and losses.</summary>
public readonly record struct WinLoss(int Wins, int Losses)
{
    public int Played => Wins + Losses;

    /// <summary>The share of matches won (0 to 1), or null before any match.</summary>
    public double? WinRate => Played == 0 ? null : (double)Wins / Played;

    public WinLoss Add(MatchResult result) =>
        result == MatchResult.Victory ? this with { Wins = Wins + 1 } : this with { Losses = Losses + 1 };
}

/// <summary>
/// How a champion did. For your champions: the matches it fought in, and how often the opponent banned it.
/// For opponents' champions: your results against it, and how often you banned it.
/// </summary>
public sealed record ChampionStats(string Name, WinLoss Results, int Banned);

/// <summary>Win/loss statistics from the match history.</summary>
public static class MatchStats
{
    public static WinLoss Total(IEnumerable<MatchRecord> matches) =>
        matches.Aggregate(new WinLoss(), (total, match) => total.Add(match.Result));

    /// <summary>Your champions; a champion the opponent banned sat that match out, so it counts as banned, not played.</summary>
    public static List<ChampionStats> YourChampions(IEnumerable<MatchRecord> matches) =>
        PerChampion(matches, m => m.Team, m => m.OpponentBanned);

    /// <summary>The opponents' champions; one you banned didn't fight, so it counts as banned, not faced.</summary>
    public static List<ChampionStats> Opponents(IEnumerable<MatchRecord> matches) =>
        PerChampion(matches, m => m.Opponents, m => m.YouBanned);

    /// <summary>Per champion, most played first.</summary>
    static List<ChampionStats> PerChampion(IEnumerable<MatchRecord> matches,
                                           Func<MatchRecord, IReadOnlyList<string>> team, Func<MatchRecord, string> banned)
    {
        var results = new Dictionary<string, WinLoss>(StringComparer.OrdinalIgnoreCase);
        var bans = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var match in matches)
        {
            string ban = banned(match);
            foreach (var name in team(match).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.Equals(name, ban, StringComparison.OrdinalIgnoreCase))
                    bans[name] = bans.GetValueOrDefault(name) + 1;
                else
                    results[name] = results.GetValueOrDefault(name).Add(match.Result);
            }
        }
        return results.Keys.Union(bans.Keys, StringComparer.OrdinalIgnoreCase)
            .Select(name => new ChampionStats(name, results.GetValueOrDefault(name), bans.GetValueOrDefault(name)))
            .OrderByDescending(c => c.Results.Played).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
