#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace RaidLABot.Shared;

/// <summary>
/// Decides which champion to pick next so the team keeps its tag minimums (e.g. 2 Nukers, 1 Reviver).
///
/// The pick order comes first: the next champion in it is taken unless taking it would leave the team
/// further from its minimums than it could otherwise end up. Then the first champion further down the
/// order that keeps the best reachable outcome is taken instead. When a minimum can't be fully met any
/// more (the opponent took the champions it needs), the team still gets as close to it as it can.
///
/// "Further from its minimums" is the total number of champions missing across all tags. A champion
/// with several tags counts toward each of them. With a 10-champion pick order and 5 team slots, every
/// combination can simply be tried, so the answer is always exact.
/// </summary>
public static class TeamPlanner
{
    /// <summary>The chosen champion and how many tag slots the team will be short of even at best.</summary>
    public readonly record struct Choice(int Index, int Missing);

    /// <param name="team">Tags of each champion already on the team, including picks made earlier this turn.</param>
    /// <param name="candidates">Tags of each champion that can still be picked, in pick order.</param>
    /// <param name="openSlots">Team slots still to fill, including this pick.</param>
    /// <param name="tags">Tags and their minimums.</param>
    /// <returns>The candidate to pick, or null if there are no candidates.</returns>
    public static Choice? NextPick(IReadOnlyList<IReadOnlyList<string>> team, IReadOnlyList<IReadOnlyList<string>> candidates,
                                   int openSlots, IReadOnlyList<TeamTag> tags)
    {
        if (candidates.Count == 0 || openSlots <= 0) return null;

        var required = tags.Where(t => t.Minimum > 0).ToList();
        int[] minimums = required.Select(t => t.Minimum).ToArray();
        int[] counts = new int[required.Count];
        foreach (var champion in team) Add(counts, Roles(champion, required), +1);
        var roles = candidates.Select(c => Roles(c, required)).ToList();

        int best = FewestMissing(counts, minimums, roles, Enumerable.Range(0, roles.Count).ToList(), openSlots);
        for (int i = 0; i < roles.Count; i++)
        {
            var others = Enumerable.Range(0, roles.Count).Where(j => j != i).ToList();
            Add(counts, roles[i], +1);
            bool keepsBest = FewestMissing(counts, minimums, roles, others, openSlots - 1) == best;
            Add(counts, roles[i], -1);
            if (keepsBest) return new Choice(i, best);
        }
        // Unreachable: the best outcome is reached by picking some candidate (or, if none helps, by any of them).
        throw new InvalidOperationException("no candidate keeps the best reachable team");
    }

    /// <summary>Indexes (into the required tags) of the tags a champion has.</summary>
    static int[] Roles(IReadOnlyList<string> championTags, List<TeamTag> required) =>
        Enumerable.Range(0, required.Count)
            .Where(i => championTags.Contains(required[i].Name, StringComparer.OrdinalIgnoreCase))
            .ToArray();

    static void Add(int[] counts, int[] roles, int delta)
    {
        foreach (int role in roles) counts[role] += delta;
    }

    static int Missing(int[] counts, int[] minimums)
    {
        int missing = 0;
        for (int i = 0; i < counts.Length; i++) missing += Math.Max(0, minimums[i] - counts[i]);
        return missing;
    }

    /// <summary>The fewest missing tag slots reachable by adding up to <paramref name="slots"/> of the given candidates.</summary>
    static int FewestMissing(int[] counts, int[] minimums, List<int[]> roles, List<int> pool, int slots, int start = 0)
    {
        int best = Missing(counts, minimums);
        for (int k = start; k < pool.Count && best > 0 && slots > 0; k++)
        {
            Add(counts, roles[pool[k]], +1);
            best = Math.Min(best, FewestMissing(counts, minimums, roles, pool, slots - 1, k + 1));
            Add(counts, roles[pool[k]], -1);
        }
        return best;
    }
}
