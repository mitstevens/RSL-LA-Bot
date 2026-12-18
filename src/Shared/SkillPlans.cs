#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace RaidLABot.Shared;

/// <summary>How a skill is used. Ranked skills are used before "AI decides" ones; see <see cref="SkillPlanner"/>.</summary>
public enum SkillPriority
{
    AiDecides = 0,
    First = 1,
    Second = 2,
    Third = 3,
    Fourth = 4,
    DontUse = 10,
}

/// <summary>A skill as the player sees it on the battle screen (exported by the plugin with the roster).</summary>
public sealed class SkillInfo
{
    public string Name { get; set; } = "";
    /// <summary>Base cooldown in turns (0 for the A1), before skill books.</summary>
    public int Cooldown { get; set; }
}

/// <summary>The skills of one form, in battle-screen order: the A1 first.</summary>
public sealed class SkillForm
{
    public List<SkillInfo> Skills { get; set; } = new();
}

/// <summary>
/// A champion's skill plan, like the game's own preset skill priorities. Skills are identified by their
/// position in the form (0 = A1), so a plan stays valid for every copy and ascension of the champion.
/// </summary>
public sealed class SkillPlan
{
    /// <summary>Priorities per form (0 = the form the champion starts in), per skill position.</summary>
    public List<List<SkillPriority>> Forms { get; set; } = new();

    /// <summary>Position of the skill (in the starting form) used as the champion's first move, or null.</summary>
    public int? Opener { get; set; }

    public SkillPriority PriorityOf(int form, int slot) =>
        form >= 0 && form < Forms.Count && slot >= 0 && slot < Forms[form].Count ? Forms[form][slot] : SkillPriority.AiDecides;

    /// <summary>True if the plan leaves every choice to the game.</summary>
    [JsonIgnore]
    public bool IsEmpty => Opener == null && Forms.All(f => f.All(p => p == SkillPriority.AiDecides));

    /// <summary>
    /// Repairs a hand-edited or older plan: unknown values become "AI decides", the A1 can't be
    /// "Don't use" (so there is always a move), and neither can the opener.
    /// </summary>
    public void Normalize()
    {
        Forms = (Forms ?? new List<List<SkillPriority>>())
            .Select(form => (form ?? new List<SkillPriority>())
                .Select(p => Enum.IsDefined(typeof(SkillPriority), p) ? p : SkillPriority.AiDecides)
                .ToList())
            .ToList();
        foreach (var form in Forms)
            if (form.Count > 0 && form[0] == SkillPriority.DontUse) form[0] = SkillPriority.AiDecides;

        if (Opener < 0) Opener = null;
        if (Opener is int opener && PriorityOf(0, opener) == SkillPriority.DontUse) Forms[0][opener] = SkillPriority.AiDecides;
    }
}

/// <summary>
/// Turns a skill plan into the order in which skills are tried on a turn. The game's AI then picks the
/// target (and, within a group of equal skills, the skill), so the plan only ever narrows its choice.
/// </summary>
public static class SkillPlanner
{
    static readonly SkillPriority[] Ranks = { SkillPriority.First, SkillPriority.Second, SkillPriority.Third, SkillPriority.Fourth };

    /// <param name="plan">The champion's plan, or null for none.</param>
    /// <param name="form">The champion's current form (0 = starting form).</param>
    /// <param name="usableSlots">
    /// The skills the champion can use right now: each one's position in the current form, or null for a
    /// skill outside the form's list (treated as "AI decides").
    /// </param>
    /// <param name="firstTurn">True on the champion's first turn of the battle.</param>
    /// <returns>
    /// Groups of indexes into <paramref name="usableSlots"/>, best first: the opener on the first turn, then
    /// each rank, then "AI decides". As a last resort every usable skill, even "Don't use" ones, so a turn
    /// is never skipped. The caller takes the first group for which the game finds a valid move.
    /// </returns>
    public static List<List<int>> CandidateGroups(SkillPlan? plan, int form, IReadOnlyList<int?> usableSlots, bool firstTurn)
    {
        var all = Enumerable.Range(0, usableSlots.Count).ToList();
        var groups = new List<List<int>>();
        if (plan != null)
        {
            SkillPriority PriorityAt(int i) => usableSlots[i] is int slot ? plan.PriorityOf(form, slot) : SkillPriority.AiDecides;

            if (firstTurn && form == 0 && plan.Opener is int opener)
                groups.Add(all.Where(i => usableSlots[i] == opener).ToList());
            foreach (var rank in Ranks)
                groups.Add(all.Where(i => PriorityAt(i) == rank).ToList());
            groups.Add(all.Where(i => PriorityAt(i) == SkillPriority.AiDecides).ToList());
        }
        groups.Add(all);

        var result = new List<List<int>>();
        foreach (var group in groups)
            if (group.Count > 0 && !result.Any(g => g.SequenceEqual(group))) result.Add(group);
        return result;
    }
}
