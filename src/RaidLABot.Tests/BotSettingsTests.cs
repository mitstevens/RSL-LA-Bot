using RaidLABot.Shared;
using Xunit;

namespace RaidLABot.Tests;

public class BotSettingsTests
{
    [Fact]
    public void Normalize_removes_duplicates_and_caps_picks()
    {
        var s = new BotSettings
        {
            PickHeroIds = Enumerable.Range(1, 12).Concat(new[] { 3, 3 }).ToList(),
            LeaderHeroIds = new() { 5, 5, 6 },
            BanNames = new() { "Fabian", " fabian ", "", "Arbiter" },
        }.Normalize();

        Assert.Equal(Enumerable.Range(1, BotSettings.MaxPicks), s.PickHeroIds);
        Assert.Equal(new[] { 5, 6 }, s.LeaderHeroIds);
        Assert.Equal(new[] { "Fabian", "Arbiter" }, s.BanNames);
    }

    [Fact]
    public void Owned_refills_are_off_unless_turned_on_and_survive_a_save()
    {
        Assert.False(new BotSettings().UseOwnedRefills);
        // Settings files saved before this option existed must load with it off.
        Assert.False(System.Text.Json.JsonSerializer.Deserialize<BotSettings>("{\"MaxMatches\":3}")!.UseOwnedRefills);

        var json = System.Text.Json.JsonSerializer.Serialize(new BotSettings { UseOwnedRefills = true });
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<BotSettings>(json)!.UseOwnedRefills);
    }

    [Fact]
    public void Normalize_clamps_and_orders_delays()
    {
        var s = new BotSettings { MinActionDelaySeconds = 8, MaxActionDelaySeconds = 3, ResultDelaySeconds = 500, MaxMatches = -2 }.Normalize();
        Assert.Equal(8, s.MinActionDelaySeconds);
        Assert.Equal(8, s.MaxActionDelaySeconds);          // max raised to min
        Assert.Equal(BotSettings.MaxDelayLimit, s.ResultDelaySeconds);
        Assert.Equal(0, s.MaxMatches);

        var low = new BotSettings { MinActionDelaySeconds = 0, MaxActionDelaySeconds = double.NaN }.Normalize();
        Assert.Equal(BotSettings.MinDelayLimit, low.MinActionDelaySeconds);
        Assert.Equal(BotSettings.MinDelayLimit, low.MaxActionDelaySeconds);
    }

    [Fact]
    public void Normalize_handles_null_lists_from_old_files()
    {
        var s = new BotSettings { PickHeroIds = null!, BanNames = null!, LeaderHeroIds = null! }.Normalize();
        Assert.Empty(s.PickHeroIds);
        Assert.Empty(s.BanNames);
        Assert.Empty(s.LeaderHeroIds);
    }

    [Fact]
    public void Action_delay_stays_within_range()
    {
        var s = new BotSettings { MinActionDelaySeconds = 2, MaxActionDelaySeconds = 5 };
        var random = new Random(1);
        var delays = Enumerable.Range(0, 1000).Select(_ => s.NextActionDelay(random)).ToList();
        Assert.All(delays, d => Assert.InRange(d, 2, 5));
        Assert.True(delays.Max() - delays.Min() > 2.5, "delays should actually vary across the range");
    }

    [Fact]
    public void Settings_without_tags_get_the_built_in_tags_with_no_minimums()
    {
        var s = System.Text.Json.JsonSerializer.Deserialize<BotSettings>("{\"MaxMatches\":3}")!.Normalize();
        Assert.Equal(BotSettings.BuiltInTags, s.Tags.Select(t => t.Name));
        Assert.All(s.Tags, t => Assert.Equal(0, t.Minimum));
        Assert.Empty(s.ChampionTags);

        var nulls = new BotSettings { Tags = null!, ChampionTags = null! }.Normalize();
        Assert.Equal(BotSettings.BuiltInTags, nulls.Tags.Select(t => t.Name));
        Assert.Empty(nulls.ChampionTags);
    }

    [Fact]
    public void Normalize_cleans_tags()
    {
        var s = new BotSettings
        {
            Tags = new()
            {
                new() { Name = " Cleanser ", Minimum = 9 },
                new() { Name = "nuker", Minimum = 2 },
                new() { Name = "CLEANSER", Minimum = 1 },
                new() { Name = "", Minimum = 1 },
                new() { Name = "Tank", Minimum = -1 },
            },
        }.Normalize();

        // Built-ins first with their proper names (missing ones added), then the player's own tags once each.
        Assert.Equal(new[] { "Nuker", "Support", "Reviver", "Cleanser", "Tank" }, s.Tags.Select(t => t.Name));
        Assert.Equal(new[] { 2, 0, 0, BotSettings.TeamSize, 0 }, s.Tags.Select(t => t.Minimum));
    }

    [Fact]
    public void Normalize_cleans_champion_tags_and_lookups_ignore_case()
    {
        var s = new BotSettings
        {
            Tags = new() { new() { Name = "Cleanser" } },
            ChampionTags = new()
            {
                ["Pallas"] = new() { "support", "Reviver", "Support", "Deleted tag" },
                [" pallas "] = new() { "Cleanser" },
                ["Arbiter"] = new() { "Deleted tag" },
            },
        };
        var json = System.Text.Json.JsonSerializer.Serialize(s);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<BotSettings>(json)!.Normalize();

        Assert.Equal(new[] { "Support", "Reviver", "Cleanser" }, loaded.TagsOf("PALLAS"));
        Assert.Empty(loaded.TagsOf("Arbiter"));
        Assert.Single(loaded.ChampionTags);
    }

    [Fact]
    public void Old_settings_file_with_TurnDelaySeconds_loads_with_defaults()
    {
        string path = Path.Combine(Path.GetTempPath(), $"raidlabot-test-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{"PickHeroIds":[1,2],"BanNames":["Fabian"],"LeaderHeroIds":[1],"MaxMatches":1,"TurnDelaySeconds":2,"ResultDelaySeconds":3}""");
            var s = JsonFile.TryRead<BotSettings>(path)!.Normalize();
            Assert.Equal(new[] { 1, 2 }, s.PickHeroIds);
            Assert.Equal(2.0, s.MinActionDelaySeconds);
            Assert.Equal(5.0, s.MaxActionDelaySeconds);
        }
        finally { File.Delete(path); }
    }
}
