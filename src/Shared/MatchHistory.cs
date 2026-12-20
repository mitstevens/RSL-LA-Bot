#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace RaidLABot.Shared;

/// <summary>How a Live Arena match ended.</summary>
public enum MatchResult { Victory, Defeat }

/// <summary>
/// One finished Live Arena match: both drafted teams in slot order, the bans (empty if unknown) and the result.
/// </summary>
public sealed record MatchRecord(
    DateTime Time,
    MatchResult Result,
    IReadOnlyList<string> Team,
    IReadOnlyList<string> Opponents,
    string YouBanned,
    string OpponentBanned);

/// <summary>
/// The match history: a CSV file with one row per match, to open in Excel or any spreadsheet
/// (e.g. filter by a champion to see its wins and losses).
/// </summary>
public static class MatchHistory
{
    const string TimeFormat = "yyyy-MM-dd HH:mm:ss";

    public static string Header { get; } = string.Join(",",
        new[] { "Time", "Result" }
            .Concat(Slots("Your champion"))
            .Concat(Slots("Opponent champion"))
            .Concat(new[] { "You banned", "Opponent banned" }));

    public static string ToCsv(MatchRecord match) => string.Join(",",
        new[] { match.Time.ToString(TimeFormat, CultureInfo.InvariantCulture), match.Result.ToString() }
            .Concat(Padded(match.Team))
            .Concat(Padded(match.Opponents))
            .Concat(new[] { match.YouBanned, match.OpponentBanned })
            .Select(Field));

    /// <summary>Appends rows to the history file, starting a new file with the header row.</summary>
    public static void Append(string path, IEnumerable<string> rows)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var lines = File.Exists(path) ? rows : rows.Prepend(Header);
        File.AppendAllLines(path, lines);
    }

    /// <summary>Every match in the history file, oldest first; empty if there is none yet.</summary>
    public static List<MatchRecord> Read(string path) =>
        File.Exists(path) ? Parse(ReadShared(path)) : new List<MatchRecord>();

    /// <summary>Matches from the file's lines. The header and rows that aren't a match (e.g. edited by hand) are skipped.</summary>
    public static List<MatchRecord> Parse(IEnumerable<string> lines)
    {
        int size = BotSettings.TeamSize;
        var matches = new List<MatchRecord>();
        foreach (var line in lines)
        {
            var fields = SplitFields(line);
            if (fields.Count < 2 + 2 * size + 2
                || !DateTime.TryParseExact(fields[0], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
                || !Enum.TryParse(fields[1], out MatchResult result) || !Enum.IsDefined(typeof(MatchResult), result))
                continue;
            matches.Add(new MatchRecord(time, result, Names(fields, 2), Names(fields, 2 + size), fields[2 + 2 * size], fields[3 + 2 * size]));
        }
        return matches;

        List<string> Names(List<string> fields, int start) => fields.GetRange(start, size).Where(n => n.Length > 0).ToList();
    }

    /// <summary>The file's lines, read without blocking the bot from appending to it.</summary>
    static List<string> ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        var lines = new List<string>();
        while (reader.ReadLine() is string line) lines.Add(line);
        return lines;
    }

    /// <summary>The fields of one CSV row (the format <see cref="Field"/> writes).</summary>
    static List<string> SplitFields(string line)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c != '"') field.Append(c);
                else if (i + 1 < line.Length && line[i + 1] == '"') { field.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { fields.Add(field.ToString()); field.Clear(); }
            else field.Append(c);
        }
        fields.Add(field.ToString());
        return fields;
    }

    static IEnumerable<string> Slots(string label) =>
        Enumerable.Range(1, BotSettings.TeamSize).Select(i => $"{label} {i}");

    static IEnumerable<string> Padded(IReadOnlyList<string> names) =>
        Enumerable.Range(0, BotSettings.TeamSize).Select(i => i < names.Count ? names[i] : "");

    /// <summary>A CSV field, quoted when it contains a separator, a quote or a line break.</summary>
    static string Field(string value) =>
        value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
}
