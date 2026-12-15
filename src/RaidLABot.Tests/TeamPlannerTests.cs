using RaidLABot.Shared;
using Xunit;

namespace RaidLABot.Tests;

public class TeamPlannerTests
{
    static readonly string[] Nuker = { "Nuker" }, Support = { "Support" }, Reviver = { "Reviver" }, None = { };
    static readonly string[] SupportReviver = { "Support", "Reviver" };

    static List<TeamTag> Minimums(int nukers = 0, int supports = 0, int revivers = 0) => new()
    {
        new() { Name = "Nuker", Minimum = nukers },
        new() { Name = "Support", Minimum = supports },
        new() { Name = "Reviver", Minimum = revivers },
    };

    static TeamPlanner.Choice? Pick(string[][] team, string[][] candidates, List<TeamTag> tags) =>
        TeamPlanner.NextPick(team, candidates, BotSettings.TeamSize - team.Length, tags);

    [Fact]
    public void Without_minimums_the_pick_order_is_followed()
    {
        Assert.Equal(new TeamPlanner.Choice(0, 0), Pick(new[] { Support, Support }, new[] { Support, Nuker }, Minimums()));
    }

    [Fact]
    public void Order_is_followed_while_the_minimums_stay_reachable()
    {
        // 2 nukers needed, 5 slots open: taking supports first still leaves room for both nukers.
        Assert.Equal(0, Pick(new string[0][], new[] { Support, Support, Nuker, Nuker }, Minimums(nukers: 2))!.Value.Index);
        Assert.Equal(0, Pick(new[] { Support, Support }, new[] { Support, Nuker, Nuker }, Minimums(nukers: 2))!.Value.Index);
    }

    [Fact]
    public void Skips_down_the_order_when_the_next_pick_would_break_a_minimum()
    {
        // 3 supports picked, 2 slots left, 2 nukers needed: the next support would make that impossible.
        var choice = Pick(new[] { Support, Support, Support }, new[] { Support, Nuker, Support, Nuker }, Minimums(nukers: 2));
        Assert.Equal(new TeamPlanner.Choice(1, 0), choice);
    }

    [Fact]
    public void Gets_as_close_as_possible_when_a_minimum_can_no_longer_be_met()
    {
        // Only one nuker is left for a minimum of 2, and one slot: still take that nuker rather than another support.
        var choice = Pick(new[] { Support, Support, Support, Support }, new[] { Support, Support, Nuker }, Minimums(nukers: 2));
        Assert.Equal(new TeamPlanner.Choice(2, 1), choice);

        // With two slots, a support first still leaves room for that one nuker, so the order is kept.
        Assert.Equal(new TeamPlanner.Choice(0, 1), Pick(new[] { Support, Support, Support }, new[] { Support, Support, Nuker }, Minimums(nukers: 2)));
    }

    [Fact]
    public void Follows_the_order_when_a_minimum_is_out_of_reach_entirely()
    {
        var choice = Pick(new[] { Support }, new[] { Support, Reviver }, Minimums(nukers: 2));
        Assert.Equal(new TeamPlanner.Choice(0, 2), choice);
    }

    [Fact]
    public void A_champion_with_several_tags_counts_for_each()
    {
        // One slot left, a support and a reviver both missing: only the support-reviver covers both.
        var choice = Pick(new[] { Nuker, Nuker, Nuker, Nuker }, new[] { Support, Reviver, SupportReviver }, Minimums(supports: 1, revivers: 1));
        Assert.Equal(new TeamPlanner.Choice(2, 0), choice);
    }

    [Fact]
    public void Keeps_every_minimum_reachable_together()
    {
        // 2 slots left, nuker and reviver missing. The next pick (a nuker) is fine; the support isn't.
        Assert.Equal(0, Pick(new[] { Support, Support, Support }, new[] { Nuker, Support, Reviver }, Minimums(nukers: 1, revivers: 1))!.Value.Index);
        Assert.Equal(1, Pick(new[] { Support, Support, Support }, new[] { Support, Nuker, Reviver }, Minimums(nukers: 1, revivers: 1))!.Value.Index);
    }

    [Fact]
    public void Untagged_champions_and_tag_case_are_handled()
    {
        var choice = Pick(new[] { None, None, None, None }, new[] { None, new[] { "nuker" } }, Minimums(nukers: 1));
        Assert.Equal(new TeamPlanner.Choice(1, 0), choice);
    }

    [Fact]
    public void Nothing_to_pick_gives_no_choice()
    {
        Assert.Null(Pick(new[] { Nuker }, new string[0][], Minimums(nukers: 2)));
        Assert.Null(TeamPlanner.NextPick(new[] { Nuker }, new[] { Nuker }, 0, Minimums(nukers: 2)));
    }
}
