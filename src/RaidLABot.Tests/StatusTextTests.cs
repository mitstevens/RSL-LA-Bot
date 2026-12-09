using RaidLABot.Shared;
using RaidLABotApp;
using Xunit;

namespace RaidLABot.Tests;

public class StatusTextTests
{
    static BotStatus Status(long? seasonPoints) =>
        new() { MatchesStarted = 7, Wins = 4, Losses = 3, SeasonPoints = seasonPoints };

    [Fact]
    public void No_season_shows_only_match_counts() =>
        Assert.Equal("Matches: 7    Wins: 4    Losses: 3", StatusText.Counts(Status(null)));

    [Theory]
    [InlineData(45, "+45")]
    [InlineData(-20, "-20")]
    [InlineData(0, "0")]
    public void Season_shows_signed_change(long change, string shown) =>
        Assert.Equal("Matches: 7    Wins: 4    Losses: 3\nSeason points: " + shown, StatusText.Counts(Status(change)));
}
