using RaidLABot.Shared;
using Xunit;
using P = RaidLABot.Shared.SkillPriority;

namespace RaidLABot.Tests;

public class SkillPlannerTests
{
    static SkillPlan Plan(int? opener, params P[][] forms) => new() { Opener = opener, Forms = forms.Select(f => f.ToList()).ToList() };

    static int[][] Groups(SkillPlan? plan, int?[] usableSlots, bool firstTurn = false, int form = 0) =>
        SkillPlanner.CandidateGroups(plan, form, usableSlots, firstTurn).Select(g => g.ToArray()).ToArray();

    [Fact]
    public void Without_a_plan_the_AI_chooses_from_every_usable_skill()
    {
        Assert.Equal(new[] { new[] { 0, 1, 2 } }, Groups(null, new int?[] { 0, 1, 2 }));
    }

    [Fact]
    public void Ranked_skills_come_first_in_rank_order()
    {
        // A3 first, A2 second, A1 left to the AI. Usable skills listed as A1, A2, A3.
        var plan = Plan(null, new[] { P.AiDecides, P.Second, P.First });
        Assert.Equal(new[] { new[] { 2 }, new[] { 1 }, new[] { 0 }, new[] { 0, 1, 2 } }, Groups(plan, new int?[] { 0, 1, 2 }));
    }

    [Fact]
    public void A_ranked_skill_on_cooldown_is_skipped()
    {
        var plan = Plan(null, new[] { P.AiDecides, P.Second, P.First });
        // A3 isn't usable: only A1 and A2 are offered.
        Assert.Equal(new[] { new[] { 1 }, new[] { 0 }, new[] { 0, 1 } }, Groups(plan, new int?[] { 0, 1 }));
    }

    [Fact]
    public void Dont_use_skills_are_only_a_last_resort()
    {
        var plan = Plan(null, new[] { P.AiDecides, P.DontUse, P.AiDecides });
        var groups = Groups(plan, new int?[] { 0, 1, 2 });
        Assert.Equal(new[] { 0, 2 }, groups[0]);
        Assert.Equal(new[] { 0, 1, 2 }, groups[^1]); // never skip a turn, even if only "Don't use" skills are usable
        Assert.Equal(2, groups.Length);
    }

    [Fact]
    public void Equal_ranks_let_the_AI_choose_between_them()
    {
        var plan = Plan(null, new[] { P.AiDecides, P.First, P.First });
        Assert.Equal(new[] { 1, 2 }, Groups(plan, new int?[] { 0, 1, 2 })[0]);
    }

    [Fact]
    public void Opener_is_used_on_the_first_turn_only()
    {
        var plan = Plan(2, new[] { P.AiDecides, P.First, P.AiDecides });
        Assert.Equal(new[] { 2 }, Groups(plan, new int?[] { 0, 1, 2 }, firstTurn: true)[0]);
        Assert.Equal(new[] { 1 }, Groups(plan, new int?[] { 0, 1, 2 }, firstTurn: false)[0]);
    }

    [Fact]
    public void Opener_that_isnt_usable_falls_back_to_the_priorities()
    {
        var plan = Plan(2, new[] { P.AiDecides, P.First, P.AiDecides });
        Assert.Equal(new[] { 1 }, Groups(plan, new int?[] { 0, 1 }, firstTurn: true)[0]);
    }

    [Fact]
    public void Each_mythical_form_follows_its_own_priorities()
    {
        // Form 1: A2 first. Form 2: A3 (say, the transform back) first. The opener belongs to the starting form.
        var plan = Plan(1, new[] { P.AiDecides, P.First, P.AiDecides, P.AiDecides }, new[] { P.AiDecides, P.AiDecides, P.First, P.AiDecides });
        Assert.Equal(new[] { 2 }, Groups(plan, new int?[] { 0, 1, 2, 3 }, firstTurn: true, form: 1)[0]);
        Assert.Equal(new[] { 1 }, Groups(plan, new int?[] { 0, 1, 2, 3 }, firstTurn: true, form: 0)[0]);
    }

    [Fact]
    public void Skills_outside_the_plan_are_left_to_the_AI()
    {
        var plan = Plan(null, new[] { P.AiDecides, P.First });
        Assert.Equal(new[] { new[] { 1 }, new[] { 0, 2 }, new[] { 0, 1, 2 } }, Groups(plan, new int?[] { 0, 1, null }));
    }

    [Fact]
    public void Normalize_keeps_the_A1_and_the_opener_usable()
    {
        var plan = Plan(2, new[] { P.DontUse, P.First, P.DontUse }, new[] { P.DontUse, (P)77 });
        plan.Normalize();
        Assert.Equal(new[] { P.AiDecides, P.First, P.AiDecides }, plan.Forms[0]);
        Assert.Equal(new[] { P.AiDecides, P.AiDecides }, plan.Forms[1]);
        Assert.Equal(2, plan.Opener);

        var odd = new SkillPlan { Forms = null!, Opener = -3 };
        odd.Normalize();
        Assert.Empty(odd.Forms);
        Assert.Null(odd.Opener);
        Assert.True(odd.IsEmpty);
    }

    [Fact]
    public void Settings_keep_only_plans_that_change_something_and_survive_a_save()
    {
        var settings = new BotSettings
        {
            SkillPlans = new()
            {
                ["Mavara"] = Plan(null, new[] { P.AiDecides, P.Second, P.First }),
                ["Arbiter"] = Plan(null, new[] { P.AiDecides, P.AiDecides }),
            },
        };
        var json = System.Text.Json.JsonSerializer.Serialize(settings.Normalize());
        Assert.DoesNotContain("IsEmpty", json); // a calculated value, not a setting
        var loaded = System.Text.Json.JsonSerializer.Deserialize<BotSettings>(json)!.Normalize();

        Assert.Single(loaded.SkillPlans);
        Assert.Equal(new[] { P.AiDecides, P.Second, P.First }, loaded.SkillPlanOf("MAVARA")!.Forms[0]);
        Assert.Null(loaded.SkillPlanOf("Arbiter"));

        Assert.Empty(System.Text.Json.JsonSerializer.Deserialize<BotSettings>("{}")!.Normalize().SkillPlans);
    }
}
