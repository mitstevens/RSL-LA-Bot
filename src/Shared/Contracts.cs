// Data shared between the in-game plugin and the desktop app.
// Both projects compile this same file, so the JSON formats can never drift apart.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace RaidLABot.Shared;

/// <summary>User-editable bot settings (written by the app, read by the plugin).</summary>
public sealed class BotSettings
{
    public const int MaxPicks = 10;
    public const double MinDelayLimit = 1, MaxDelayLimit = 30;

    /// <summary>Champions each player drafts in Live Arena.</summary>
    public const int TeamSize = 5;

    public static readonly IReadOnlyList<string> BuiltInTags = new[] { "Nuker", "Support", "Reviver" };

    /// <summary>Your champions' instance ids, in pick priority order.</summary>
    public List<int> PickHeroIds { get; set; } = new();

    /// <summary>Enemy champion names to ban, in priority order.</summary>
    public List<string> BanNames { get; set; } = new();

    /// <summary>Your champions' instance ids, in leader priority order.</summary>
    public List<int> LeaderHeroIds { get; set; } = new();

    /// <summary>Stop after this many matches; 0 means run until out of tokens.</summary>
    public int MaxMatches { get; set; }

    /// <summary>
    /// Each draft action (pick, ban, leader) and the pause before starting the next match waits a
    /// random time between these, so the bot doesn't act with machine-perfect timing.
    /// </summary>
    public double MinActionDelaySeconds { get; set; } = 2.0;
    public double MaxActionDelaySeconds { get; set; } = 5.0;

    /// <summary>Seconds to leave the result screen up before closing it.</summary>
    public double ResultDelaySeconds { get; set; } = 3.0;

    /// <summary>
    /// When out of Live Arena tokens, use a token refill the player already owns (in the Inbox).
    /// The bot never buys refills with gems; with no owned refill it stops.
    /// </summary>
    public bool UseOwnedRefills { get; set; }

    /// <summary>
    /// Champion roles with the minimum number of each the team should have. The built-in tags always
    /// exist; players can add their own. A minimum of 0 means no requirement. See <see cref="TeamPlanner"/>.
    /// </summary>
    public List<TeamTag> Tags { get; set; } = BuiltInTags.Select(name => new TeamTag { Name = name }).ToList();

    /// <summary>
    /// Tags per champion, keyed by champion name so every copy of a champion shares them.
    /// A champion can have several tags (e.g. a support that also revives).
    /// </summary>
    public Dictionary<string, List<string>> ChampionTags { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The tags of a champion, or none.</summary>
    public IReadOnlyList<string> TagsOf(string championName) =>
        ChampionTags.TryGetValue(championName, out var tags) ? tags : Array.Empty<string>();

    /// <summary>
    /// How champions use their skills in battle, keyed by champion name so every copy shares it.
    /// While any champion on the team has one, the bot plays the team's turns itself (see <see cref="SkillPlanner"/>).
    /// </summary>
    public Dictionary<string, SkillPlan> SkillPlans { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A champion's skill plan, or null if it has none.</summary>
    public SkillPlan? SkillPlanOf(string championName) =>
        SkillPlans.TryGetValue(championName, out var plan) ? plan : null;

    /// <summary>
    /// Repairs values a hand-edited or older settings file might contain: out-of-range or inverted
    /// delays, duplicate entries, too many picks, unknown tags, invalid skill plans. Returns this instance for chaining.
    /// </summary>
    public BotSettings Normalize()
    {
        var picks = Distinct(PickHeroIds);
        PickHeroIds = picks.GetRange(0, Math.Min(MaxPicks, picks.Count));
        LeaderHeroIds = Distinct(LeaderHeroIds);
        BanNames = DistinctNames(BanNames);
        MaxMatches = Math.Max(0, MaxMatches);
        MinActionDelaySeconds = Clamp(MinActionDelaySeconds);
        MaxActionDelaySeconds = Math.Max(MinActionDelaySeconds, Clamp(MaxActionDelaySeconds));
        ResultDelaySeconds = Clamp(ResultDelaySeconds);
        Tags = NormalizeTags(Tags);
        ChampionTags = NormalizeChampionTags(ChampionTags, Tags);
        SkillPlans = NormalizeSkillPlans(SkillPlans);
        return this;
    }

    /// <summary>A random delay in [MinActionDelaySeconds, MaxActionDelaySeconds].</summary>
    public double NextActionDelay(Random random) =>
        MinActionDelaySeconds + random.NextDouble() * (MaxActionDelaySeconds - MinActionDelaySeconds);

    static double Clamp(double seconds) => double.IsNaN(seconds) ? MinDelayLimit : Math.Clamp(seconds, MinDelayLimit, MaxDelayLimit);

    static List<int> Distinct(List<int>? ids)
    {
        var seen = new HashSet<int>();
        var result = new List<int>();
        foreach (int id in ids ?? new List<int>()) if (seen.Add(id)) result.Add(id);
        return result;
    }

    /// <summary>Built-in tags first (added if missing), then the player's own; no blanks or duplicates.</summary>
    static List<TeamTag> NormalizeTags(List<TeamTag>? tags)
    {
        var minimums = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var names = new List<string>(BuiltInTags);
        foreach (var tag in tags ?? new List<TeamTag>())
        {
            string name = tag?.Name?.Trim() ?? "";
            if (name.Length == 0 || minimums.ContainsKey(name)) continue;
            minimums[name] = Math.Clamp(tag!.Minimum, 0, TeamSize);
            if (!IsBuiltInTag(name)) names.Add(name);
        }
        return names.Select(name => new TeamTag { Name = name, Minimum = minimums.TryGetValue(name, out int min) ? min : 0 }).ToList();
    }

    /// <summary>Keeps only existing tags (spelled as defined, once each) and only champions that have one.</summary>
    static Dictionary<string, List<string>> NormalizeChampionTags(Dictionary<string, List<string>>? championTags, List<TeamTag> tags)
    {
        var defined = tags.ToDictionary(t => t.Name, t => t.Name, StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (champion, names) in championTags ?? new Dictionary<string, List<string>>())
        {
            string key = champion?.Trim() ?? "";
            if (key.Length == 0) continue;
            if (!result.TryGetValue(key, out var list)) result[key] = list = new List<string>();
            foreach (var name in names ?? new List<string>())
                if (name != null && defined.TryGetValue(name.Trim(), out var tag) && !list.Contains(tag)) list.Add(tag);
        }
        foreach (var key in result.Where(e => e.Value.Count == 0).Select(e => e.Key).ToList()) result.Remove(key);
        return result;
    }

    /// <summary>Repaired plans only, without the ones that change nothing.</summary>
    static Dictionary<string, SkillPlan> NormalizeSkillPlans(Dictionary<string, SkillPlan>? plans)
    {
        var result = new Dictionary<string, SkillPlan>(StringComparer.OrdinalIgnoreCase);
        foreach (var (champion, plan) in plans ?? new Dictionary<string, SkillPlan>())
        {
            string key = champion?.Trim() ?? "";
            if (key.Length == 0 || plan == null || result.ContainsKey(key)) continue;
            plan.Normalize();
            if (!plan.IsEmpty) result[key] = plan;
        }
        return result;
    }

    public static bool IsBuiltInTag(string name) => BuiltInTags.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase);

    static List<string> DistinctNames(List<string>? names)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var name in names ?? new List<string>())
        {
            var trimmed = name?.Trim();
            if (!string.IsNullOrEmpty(trimmed) && seen.Add(trimmed!)) result.Add(trimmed!);
        }
        return result;
    }
}

/// <summary>A champion role and the minimum number of champions with it the team should have.</summary>
public sealed class TeamTag
{
    public string Name { get; set; } = "";
    public int Minimum { get; set; }
}

/// <summary>Start/stop request from the app.</summary>
public sealed class BotControl
{
    public bool Running { get; set; }
    public long RequestId { get; set; }
}

/// <summary>One champion in the player's roster (roster.json, sorted strongest first).</summary>
public sealed class RosterHero
{
    public int Id { get; set; }
    public int TypeId { get; set; }
    public string Name { get; set; } = "";
    public int Level { get; set; }
    public int Stars { get; set; }
    public string Rarity { get; set; } = "";
    public string Faction { get; set; } = "";
    public bool InVault { get; set; }

    /// <summary>
    /// The skills a player can tap, per form: one form for most champions, two for Mythicals.
    /// Empty if the plugin that wrote the roster didn't export skills yet.
    /// </summary>
    public List<SkillForm> SkillForms { get; set; } = new();
}

/// <summary>
/// One entry of the game's champion catalogue (champions.json), used for the ban list.
/// <see cref="Name"/> is what the game displays; <see cref="InternalName"/> is the game's
/// built-in default text, which sometimes differs (e.g. "Lord Entertainer Fabian" vs "Fabian").
/// A ban entry matches a champion if it equals either one.
/// </summary>
public sealed class ChampionInfo
{
    public string Name { get; set; } = "";
    public string InternalName { get; set; } = "";

    public bool IsNamed(string name) =>
        string.Equals(Name, name.Trim(), StringComparison.OrdinalIgnoreCase) ||
        string.Equals(InternalName, name.Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>Live status written by the plugin about once per second.</summary>
public sealed class BotStatus
{
    public bool Running { get; set; }

    /// <summary>Version of the plugin running in Raid; the app checks it matches its own.</summary>
    public string PluginVersion { get; set; } = "";

    /// <summary>
    /// Game hooks that could not be installed. Non-zero means Raid has changed in a way this version
    /// doesn't know about, so the bot refuses to start until it is updated.
    /// </summary>
    public int HooksFailed { get; set; }

    public string Stage { get; set; } = "";
    public string Message { get; set; } = "";
    public int MatchesStarted { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }

    /// <summary>
    /// Change in the player's Live Arena season points since the bot was started (positive or negative);
    /// null while no season is running or before the first match.
    /// </summary>
    public long? SeasonPoints { get; set; }

    public int RosterCount { get; set; }
    public DateTime Updated { get; set; }
    public List<string> Recent { get; set; } = new();
}

/// <summary>Locations of the files the two programs exchange.</summary>
public static class DataPaths
{
    /// <summary>Data folder. The RAIDLABOT_DATA environment variable overrides it (used for testing).</summary>
    public static readonly string Dir =
        Environment.GetEnvironmentVariable("RAIDLABOT_DATA") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "RaidLABot", "data");

    public static string Settings => Path.Combine(Dir, "settings.json");
    public static string Control => Path.Combine(Dir, "control.json");
    public static string Status => Path.Combine(Dir, "status.json");
    public static string Roster => Path.Combine(Dir, "roster.json");
    public static string Champions => Path.Combine(Dir, "champions.json");
    public static string RosterRequest => Path.Combine(Dir, "roster.request");
    public static string Matches => Path.Combine(Dir, "matches.csv");
}

/// <summary>Small JSON file helpers. Writes are atomic so a reader never sees half a file.</summary>
public static class JsonFile
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Reads a file, returning null if it is missing or unreadable.</summary>
    public static T? TryRead<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null; }
        catch (IOException) { return null; }      // being written by the other program
        catch (JsonException) { return null; }
    }
}
