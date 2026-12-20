using System;
using System.IO;
using System.Linq;
using RaidLABot.Shared;
using Xunit;

public class MatchHistoryTests
{
    static readonly DateTime Time = new(2026, 12, 19, 18, 5, 9);

    [Fact]
    public void Header_has_a_column_per_champion_slot()
    {
        Assert.Equal("Time,Result," +
                     "Your champion 1,Your champion 2,Your champion 3,Your champion 4,Your champion 5," +
                     "Opponent champion 1,Opponent champion 2,Opponent champion 3,Opponent champion 4,Opponent champion 5," +
                     "You banned,Opponent banned", MatchHistory.Header);
    }

    [Fact]
    public void Row_lists_both_teams_bans_and_result()
    {
        var match = new MatchRecord(Time, MatchResult.Victory,
            new[] { "A", "B", "C", "D", "E" }, new[] { "F", "G", "H", "I", "J" }, "G", "C");
        Assert.Equal("2026-12-19 18:05:09,Victory,A,B,C,D,E,F,G,H,I,J,G,C", MatchHistory.ToCsv(match));
    }

    [Fact]
    public void Unknown_teams_leave_empty_columns_so_rows_stay_aligned()
    {
        var match = new MatchRecord(Time, MatchResult.Defeat, new[] { "A" }, Array.Empty<string>(), "", "");
        string row = MatchHistory.ToCsv(match);
        Assert.Equal(MatchHistory.Header.Split(',').Length, row.Split(',').Length);
        Assert.StartsWith("2026-12-19 18:05:09,Defeat,A,,", row);
    }

    [Fact]
    public void Names_with_commas_or_quotes_are_quoted()
    {
        var match = new MatchRecord(Time, MatchResult.Victory, new[] { "Lady, the \"Bold\"" }, Array.Empty<string>(), "", "");
        Assert.Contains(",\"Lady, the \"\"Bold\"\"\",", MatchHistory.ToCsv(match));
    }

    [Fact]
    public void Append_writes_the_header_once()
    {
        string path = Path.Combine(Path.GetTempPath(), $"matches-{Guid.NewGuid():N}", "matches.csv");
        try
        {
            MatchHistory.Append(path, new[] { "row 1" });
            MatchHistory.Append(path, new[] { "row 2", "row 3" });
            Assert.Equal(new[] { MatchHistory.Header, "row 1", "row 2", "row 3" }, File.ReadAllLines(path));
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }
}

public class MatchHistoryReadingTests
{
    static MatchRecord Match(MatchResult result, string[] team, string[] opponents, string youBanned = "", string opponentBanned = "") =>
        new(new DateTime(2026, 12, 19, 18, 0, 0), result, team, opponents, youBanned, opponentBanned);

    [Fact]
    public void Written_rows_read_back_the_same()
    {
        var match = Match(MatchResult.Defeat, new[] { "A", "Lady, the \"Bold\"", "C", "D", "E" }, new[] { "F", "G" }, "G", "C");
        var read = MatchHistory.Parse(new[] { MatchHistory.Header, MatchHistory.ToCsv(match) });
        var only = Assert.Single(read);
        Assert.Equal(match.Time, only.Time);
        Assert.Equal(match.Result, only.Result);
        Assert.Equal(match.Team, only.Team);
        Assert.Equal(match.Opponents, only.Opponents); // the empty slots are left out
        Assert.Equal(("G", "C"), (only.YouBanned, only.OpponentBanned));
    }

    [Fact]
    public void Rows_that_are_not_matches_are_skipped()
    {
        var good = MatchHistory.ToCsv(Match(MatchResult.Victory, new[] { "A" }, new[] { "B" }));
        var read = MatchHistory.Parse(new[] { MatchHistory.Header, "", "garbage", good.Replace("Victory", "Draw"), good.Replace("2026-12-19", "yesterday"), good });
        Assert.Single(read);
    }

    [Fact]
    public void Missing_file_has_no_matches()
    {
        Assert.Empty(MatchHistory.Read(Path.Combine(Path.GetTempPath(), $"none-{Guid.NewGuid():N}.csv")));
    }

    [Fact]
    public void Totals_count_wins_and_losses()
    {
        var total = MatchStats.Total(new[]
        {
            Match(MatchResult.Victory, new[] { "A" }, new[] { "B" }),
            Match(MatchResult.Victory, new[] { "A" }, new[] { "B" }),
            Match(MatchResult.Defeat, new[] { "A" }, new[] { "B" }),
        });
        Assert.Equal(new WinLoss(2, 1), total);
        Assert.Equal(2.0 / 3, total.WinRate);
        Assert.Null(new WinLoss().WinRate);
    }

    [Fact]
    public void Banned_champions_count_as_banned_not_played()
    {
        var matches = new[]
        {
            Match(MatchResult.Victory, new[] { "A", "B" }, new[] { "X", "Y" }, youBanned: "Y", opponentBanned: "B"),
            Match(MatchResult.Defeat, new[] { "A", "B" }, new[] { "X", "Y" }),
        };

        var yours = MatchStats.YourChampions(matches).ToDictionary(c => c.Name);
        Assert.Equal(new WinLoss(1, 1), yours["A"].Results);
        Assert.Equal(0, yours["A"].Banned);
        Assert.Equal(new WinLoss(0, 1), yours["B"].Results);
        Assert.Equal(1, yours["B"].Banned);

        var opponents = MatchStats.Opponents(matches).ToDictionary(c => c.Name);
        Assert.Equal(new WinLoss(1, 1), opponents["X"].Results);
        Assert.Equal(new WinLoss(0, 1), opponents["Y"].Results);
        Assert.Equal(1, opponents["Y"].Banned);
    }

    [Fact]
    public void Champions_are_listed_most_played_first_and_names_ignore_case()
    {
        var matches = new[]
        {
            Match(MatchResult.Victory, new[] { "Zed", "amy" }, new[] { "X" }),
            Match(MatchResult.Victory, new[] { "Amy", "Bob" }, new[] { "X" }),
        };
        Assert.Equal(new[] { "amy", "Bob", "Zed" }, MatchStats.YourChampions(matches).Select(c => c.Name));
    }

    [Fact]
    public void A_champion_only_ever_banned_has_no_win_rate()
    {
        var stats = Assert.Single(MatchStats.YourChampions(new[] { Match(MatchResult.Victory, new[] { "A" }, new[] { "X" }, opponentBanned: "A") }));
        Assert.Null(stats.Results.WinRate);
        Assert.Equal(1, stats.Banned);
    }
}
