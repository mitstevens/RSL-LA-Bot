using RaidLABot.Shared;

namespace RaidLABotApp;

/// <summary>Text for the Status panel.</summary>
public static class StatusText
{
    /// <summary>
    /// Matches, wins and losses since Start; while a season is on, a second line with the season points
    /// gained or lost.
    /// </summary>
    public static string Counts(BotStatus status) =>
        $"Matches: {status.MatchesStarted}    Wins: {status.Wins}    Losses: {status.Losses}" +
        (status.SeasonPoints is long points ? $"\nSeason points: {points:+0;-0;0}" : "");
}
