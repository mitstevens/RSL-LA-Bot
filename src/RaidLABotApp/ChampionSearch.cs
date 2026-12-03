using RaidLABot.Shared;

namespace RaidLABotApp;

/// <summary>Champion name search for the ban list. Pure logic, no UI, so it can be unit tested.</summary>
public static class ChampionSearch
{
    public sealed record Match(ChampionInfo Champion, string Label)
    {
        public override string ToString() => Label;
    }

    /// <summary>
    /// Champions whose displayed or internal name contains <paramref name="query"/>, best first:
    /// name starts with it, then a word in the name starts with it, then contains it anywhere,
    /// then only the internal name matches (shown with the internal name in brackets).
    /// </summary>
    public static List<Match> Find(IEnumerable<ChampionInfo> catalogue, string query, int max = 12)
    {
        query = query.Trim();
        if (query.Length == 0) return new();

        return catalogue
            .Select(c => (Champion: c, Rank: RankOf(c, query)))
            .Where(m => m.Rank >= 0)
            .OrderBy(m => m.Rank)
            .ThenBy(m => m.Champion.Name, StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .Select(m => new Match(m.Champion,
                m.Rank == 3 ? $"{m.Champion.Name}  ({m.Champion.InternalName})" : m.Champion.Name))
            .ToList();
    }

    /// <summary>
    /// The champion to add for what the user typed: an exact name match, else the highlighted
    /// suggestion, else the best search match. Null if nothing matches.
    /// </summary>
    public static ChampionInfo? Resolve(IReadOnlyCollection<ChampionInfo> catalogue, string typed, ChampionInfo? highlighted)
    {
        typed = typed.Trim();
        if (typed.Length == 0) return null;
        return catalogue.FirstOrDefault(c => c.IsNamed(typed))
               ?? highlighted
               ?? Find(catalogue, typed, 1).FirstOrDefault()?.Champion;
    }

    /// <summary>Replaces entries saved under a champion's internal name with its displayed name. Returns true if anything changed.</summary>
    public static bool NormalizeNames(List<string> names, IReadOnlyCollection<ChampionInfo> catalogue)
    {
        bool changed = false;
        for (int i = 0; i < names.Count; i++)
        {
            var match = catalogue.FirstOrDefault(c => c.IsNamed(names[i]));
            if (match != null && match.Name != names[i])
            {
                names[i] = match.Name;
                changed = true;
            }
        }
        return changed;
    }

    static int RankOf(ChampionInfo c, string query)
    {
        if (c.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase)) return 0;
        if (WordStartsWith(c.Name, query)) return 1;
        if (c.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) return 2;
        if (c.InternalName.Contains(query, StringComparison.OrdinalIgnoreCase)) return 3;
        return -1;
    }

    // Word separators: space, hyphen, straight apostrophe and the curly apostrophe (U+2019) the game uses.
    static readonly char[] WordSeparators = { ' ', '-', '\'', (char)0x2019 };

    static bool WordStartsWith(string text, string query) =>
        text.Split(WordSeparators).Any(w => w.StartsWith(query, StringComparison.OrdinalIgnoreCase));
}
