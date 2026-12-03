using RaidLABot.Shared;
using RaidLABotApp;
using Xunit;

namespace RaidLABot.Tests;

public class ChampionSearchTests
{
    // Built from a code point so this file stays plain ASCII.
    static readonly string AshNar = "Ash" + (char)0x2019 + "nar Dragonsoul";

    static ChampionInfo C(string name, string? internalName = null) => new() { Name = name, InternalName = internalName ?? name };

    static readonly List<ChampionInfo> Catalogue = new()
    {
        C("Fabian", "Lord Entertainer Fabian"),
        C("Fahrakin the Fat"),
        C("Solanar the Gleaming"),
        C("Siphi the Lost Bride"),
        C("Arbiter"),
        C(AshNar),
        C("Acelin the Stalwart", "Acelin the Stalwar"),
    };

    [Fact]
    public void Finds_Fabian_by_partial_name()
    {
        var results = ChampionSearch.Find(Catalogue, "fab");
        Assert.Equal("Fabian", results[0].Champion.Name);
    }

    [Fact]
    public void Finds_by_word_in_the_middle_of_a_name()
    {
        var results = ChampionSearch.Find(Catalogue, "gleam");
        Assert.Single(results);
        Assert.Equal("Solanar the Gleaming", results[0].Champion.Name);
    }

    [Fact]
    public void Finds_by_internal_name_and_shows_it_in_brackets()
    {
        var results = ChampionSearch.Find(Catalogue, "entertainer");
        Assert.Single(results);
        Assert.Equal("Fabian", results[0].Champion.Name);
        Assert.Equal("Fabian  (Lord Entertainer Fabian)", results[0].Label);
    }

    [Fact]
    public void Ranks_name_prefix_before_word_prefix_before_substring()
    {
        // "a": Arbiter / Acelin / Ash'nar start with it; others only contain it.
        var names = ChampionSearch.Find(Catalogue, "a").Select(m => m.Champion.Name).ToList();
        Assert.Equal(new[] { "Acelin the Stalwart", "Arbiter", AshNar }, names.Take(3));
    }

    [Fact]
    public void Word_split_handles_curly_apostrophe()
    {
        var results = ChampionSearch.Find(Catalogue, "nar");
        Assert.Contains(results, m => m.Champion.Name == AshNar);
    }

    [Fact]
    public void Empty_or_unmatched_query_returns_nothing()
    {
        Assert.Empty(ChampionSearch.Find(Catalogue, "   "));
        Assert.Empty(ChampionSearch.Find(Catalogue, "zzz"));
    }

    [Fact]
    public void Respects_result_limit()
    {
        Assert.Equal(2, ChampionSearch.Find(Catalogue, "a", max: 2).Count);
    }

    [Fact]
    public void Resolve_prefers_exact_name_over_highlighted_suggestion()
    {
        var resolved = ChampionSearch.Resolve(Catalogue, "arbiter", highlighted: Catalogue[0]);
        Assert.Equal("Arbiter", resolved?.Name);
    }

    [Fact]
    public void Resolve_uses_highlighted_suggestion_for_partial_text()
    {
        var resolved = ChampionSearch.Resolve(Catalogue, "fa", highlighted: Catalogue[1]);
        Assert.Equal("Fahrakin the Fat", resolved?.Name);
    }

    [Fact]
    public void Resolve_falls_back_to_best_match_when_nothing_highlighted()
    {
        // This is the "clicked Add after the suggestion list closed" case.
        var resolved = ChampionSearch.Resolve(Catalogue, "gleam", highlighted: null);
        Assert.Equal("Solanar the Gleaming", resolved?.Name);
    }

    [Fact]
    public void Resolve_returns_null_for_unknown_or_empty_text()
    {
        Assert.Null(ChampionSearch.Resolve(Catalogue, "zzz", null));
        Assert.Null(ChampionSearch.Resolve(Catalogue, "  ", Catalogue[0]));
    }

    [Fact]
    public void Normalize_converts_internal_names_and_keeps_others()
    {
        var bans = new List<string> { "Lord Entertainer Fabian", "Arbiter", "Nobody Real" };
        bool changed = ChampionSearch.NormalizeNames(bans, Catalogue);
        Assert.True(changed);
        Assert.Equal(new[] { "Fabian", "Arbiter", "Nobody Real" }, bans);
        Assert.False(ChampionSearch.NormalizeNames(bans, Catalogue)); // already normalized
    }

    [Theory]
    [InlineData("Fabian", true)]
    [InlineData("lord entertainer fabian", true)]   // the plugin matches enemy champions this way
    [InlineData("  Fabian  ", true)]
    [InlineData("Fab", false)]
    public void IsNamed_matches_display_or_internal_name_exactly(string entry, bool expected)
    {
        Assert.Equal(expected, Catalogue[0].IsNamed(entry));
    }
}
