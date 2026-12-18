using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Client.Model;
using Client.Model.Common.Localization;
using Client.ViewModel.Contextes.Extensions;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using RaidLABot.Shared;
using SharedModel.Common.Localization;
using SharedModel.Meta.Account;
using SharedModel.Meta.Heroes;
using SharedModel.Meta.Inbox;
using SharedModel.Meta.Skills;

namespace RaidLABot;

/// <summary>Reads the player's roster and the game's champion catalogue from the game's root model.</summary>
internal static class GameData
{
    sealed record ChampionType(ChampionInfo Names, string Rarity, int RarityRank, string Faction, HeroType Type);

    /// <summary>A champion's tappable skills per form: their skill type ids, and what the app shows for them.</summary>
    public sealed record ChampionSkills(List<List<int>> Ids, List<SkillForm> Forms);

    static MethodInfo appModelGetter;
    static Dictionary<int, ChampionType> championTypes = new();  // by hero type id
    static Dictionary<int, string> rosterNames = new();          // by hero instance id
    static Il2CppSystem.Collections.Generic.Dictionary<int, SkillType> skillTypes;
    static readonly Dictionary<int, ChampionSkills> skillsByHeroType = new(); // cleared when localization changes
    static string lastCatalogueSignature;

    /// <summary>Displayed name of one of the player's champions, by instance id.</summary>
    public static string HeroName(int heroId) => rosterNames.TryGetValue(heroId, out var n) ? n : $"champion #{heroId}";

    /// <summary>Names (displayed and internal) for a hero type id, or null if unknown.</summary>
    public static ChampionInfo ChampionNames(int typeId) =>
        championTypes.TryGetValue(typeId, out var t) ? t.Names : null;

    /// <summary>The game's AppModel singleton, or null while the game is still starting.</summary>
    static AppModel GetAppModel()
    {
        if (appModelGetter == null)
        {
            // AppModel derives from a generic singleton base with a static instance property.
            for (var type = typeof(AppModel); type != null && appModelGetter == null; type = type.BaseType)
            {
                appModelGetter = type
                    .GetProperties(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                    .FirstOrDefault(p => p.GetMethod != null && p.PropertyType.IsAssignableFrom(typeof(AppModel)))
                    ?.GetMethod;
            }
            if (appModelGetter == null) throw new InvalidOperationException("AppModel singleton accessor not found");
        }
        return appModelGetter.Invoke(null, null) as AppModel;
    }

    /// <summary>The player's Live Arena tokens, as the game currently has them, or null if they can't be read.</summary>
    public static double? LiveArenaTokens()
    {
        try { return GetAppModel()?._userWrapper?.Account?.AccountData?.Resources?.LiveArenaTokens; }
        catch (Exception e) { Plugin.Logger.LogWarning("token count: " + e.Message); return null; }
    }

    /// <summary>
    /// The player's points in the current Live Arena season (not their overall Live Arena points), as the
    /// game shows them, or null if they can't be read.
    /// </summary>
    public static long? SeasonPoints()
    {
        try { return GetAppModel()?._userWrapper?.LiveArena?.LiveArenaData?.SeasonsData?.CurrentSeasonPoints; }
        catch (Exception e) { Plugin.Logger.LogWarning("season points: " + e.Message); return null; }
    }

    /// <summary>
    /// True if this Inbox item is a Live Arena token refill the player already owns. Bought refills
    /// wait in the Inbox until used, so using one never costs gems.
    /// </summary>
    public static bool IsOwnedTokenRefill(InboxItem item)
    {
        if (item == null) return false;
        try
        {
            return InboxItemExtensions.HaveRefillFor(item, ResourceTypeId.LiveArenaToken)
                || InboxItemExtensions.HaveTokensFor(item, ResourceTypeId.LiveArenaToken);
        }
        catch { return false; }
    }

    /// <summary>Number of Live Arena token refills waiting in the Inbox, or 0 if the Inbox can't be read.</summary>
    public static int OwnedTokenRefills()
    {
        try
        {
            var items = GetAppModel()?._userWrapper?.Inbox?.Items;
            if (items == null) return 0;
            int count = 0;
            for (int i = 0; i < items.Count; i++)
                if (IsOwnedTokenRefill(items[i])) count++;
            return count;
        }
        catch (Exception e) { Plugin.Logger.LogWarning("inbox refills: " + e.Message); return 0; }
    }

    /// <summary>
    /// Writes roster.json and champions.json. Returns the number of champions exported,
    /// or -1 if the game has not finished loading the account yet.
    /// </summary>
    public static int ExportRoster()
    {
        var app = GetAppModel();
        if (app == null) return -1;
        var heroData = app._userWrapper?.Heroes?.HeroData;
        if (heroData == null) return -1;

        // Re-read the catalogue each time: display names depend on localization, which loads after startup.
        if (!RefreshChampionCatalogue(app)) return -1;

        var reader = new FieldReader();
        var dict = heroData.HeroById;
        var ids = new List<int>(dict.Count);
        var keys = dict.Keys.GetEnumerator();
        while (keys.MoveNext()) ids.Add(keys.Current);

        var roster = new List<(RosterHero Hero, int RarityRank)>(ids.Count);
        foreach (int id in ids)
        {
            var hero = reader.Read("lookup", () => dict[id], null);
            if (hero == null) continue;

            int typeId = reader.Read("TypeId", () => hero.TypeId, 0);
            championTypes.TryGetValue(typeId, out var type);
            roster.Add((new RosterHero
            {
                Id = id,
                TypeId = typeId,
                Name = type?.Names.Name ?? $"Unknown ({typeId})",
                Rarity = type?.Rarity ?? "",
                Faction = type?.Faction ?? "",
                Level = reader.Read("Level", () => hero.Level, 0),
                Stars = reader.Read("Grade", () => StarsFrom(hero.Grade), 0),
                InVault = reader.Read("InStorage", () => hero.InStorage, false),
                SkillForms = reader.Read("Skills", () => SkillsOf(type?.Type).Forms, new List<SkillForm>()),
            }, type?.RarityRank ?? -1));
        }

        var sorted = roster
            .OrderByDescending(r => r.Hero.Stars)
            .ThenByDescending(r => r.RarityRank)
            .ThenByDescending(r => r.Hero.Level)
            .ThenBy(r => r.Hero.Name, StringComparer.OrdinalIgnoreCase)
            .Select(r => r.Hero)
            .ToList();
        rosterNames = sorted.ToDictionary(h => h.Id, h => h.Name);
        Ipc.TryWrite(DataPaths.Roster, sorted);

        Plugin.Logger.LogInfo($"roster exported: {sorted.Count} of {ids.Count} champions");
        reader.LogFailures();
        return sorted.Count;
    }

    /// <summary>Rebuilds the type map and writes champions.json if it changed. False if static data isn't loaded yet.</summary>
    static bool RefreshChampionCatalogue(AppModel app)
    {
        var types = app.StaticData?.HeroData?.HeroTypes;
        if (types == null || types.Count == 0) return false;
        var map = new Dictionary<int, ChampionType>(types.Count);
        var catalogue = new Dictionary<string, ChampionInfo>(StringComparer.OrdinalIgnoreCase); // by display name
        for (int i = 0; i < types.Count; i++)
        {
            var t = types[i];
            if (t == null) continue;
            string internalName = DefaultName(t);
            var names = new ChampionInfo { Name = DisplayName(t) ?? internalName, InternalName = internalName };
            map[t.Id] = new ChampionType(names, t.Rarity.ToString(), (int)t.Rarity, t.Fraction.ToString(), t);
            if (!t.IsLocationOnly && !names.Name.StartsWith("Unknown")) catalogue.TryAdd(names.Name, names);
        }
        championTypes = map;
        skillTypes = app.StaticData?.SkillData?.SkillTypeById;

        var list = catalogue.Values.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        string signature = string.Join("|", list.Select(c => c.Name + "/" + c.InternalName));
        if (signature == lastCatalogueSignature) return true; // unchanged, don't rewrite the file
        lastCatalogueSignature = signature;
        skillsByHeroType.Clear(); // localization changed, so skill names may have too
        Ipc.TryWrite(DataPaths.Champions, list);
        int renamed = list.Count(c => !string.Equals(c.Name, c.InternalName, StringComparison.OrdinalIgnoreCase));
        Plugin.Logger.LogInfo($"champion catalogue: {list.Count} champions ({renamed} display names differ from internal names)");
        return true;
    }

    /// <summary>The name as the game displays it (localized), or null if localization isn't available.</summary>
    static string DisplayName(HeroType t)
    {
        try { return Localized(t.Name); }
        catch { return null; }
    }

    /// <summary>Text as the game displays it (localized), or null if it isn't available.</summary>
    static string Localized(SharedLTextKey key)
    {
        try
        {
            if (key == null) return null;
            string text = SharedLTextKeyExtension.GetLocalizedOrDefault(key, new Il2CppReferenceArray<Il2CppSystem.Object>(0));
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }
        catch { return null; }
    }

    // ------------------------------------------------------------------ Skills

    /// <summary>
    /// The skills a player can tap for a champion, per form (two forms for Mythicals), in battle-screen
    /// order with the A1 first. Passive and hidden skills are left out. Empty if static data isn't loaded.
    /// </summary>
    public static ChampionSkills SkillsOf(HeroType type)
    {
        if (type == null || skillTypes == null) return new ChampionSkills(new(), new());
        if (skillsByHeroType.TryGetValue(type.Id, out var cached)) return cached;

        var ids = new List<List<int>>();
        var forms = new List<SkillForm>();
        var heroForms = type.Forms;
        int formCount = heroForms?.Length ?? 0;
        for (int f = 0; f < Math.Max(formCount, 1); f++)
        {
            var source = formCount > 0 ? heroForms[f]?.SkillTypeIds : type.DefaultSkillTypeIds;
            var formIds = new List<int>();
            var form = new SkillForm();
            for (int i = 0; i < (source?.Count ?? 0); i++)
            {
                int id = source[i];
                if (!skillTypes.ContainsKey(id)) continue;
                var skill = skillTypes[id];
                if (!skill.IsActive || skill.IsHiddenOnHud) continue;
                if (formIds.Count == 0 && !skill.IsDefault)
                    Plugin.Logger.LogWarning($"skills of hero type {type.Id}: the first tappable skill ({id}) isn't marked as the A1");
                formIds.Add(id);
                form.Skills.Add(new SkillInfo { Name = Localized(skill.Name) ?? $"Skill {formIds.Count}", Cooldown = skill.Cooldown });
            }
            ids.Add(formIds);
            forms.Add(form);
        }
        var result = new ChampionSkills(ids, forms);
        skillsByHeroType[type.Id] = result;
        return result;
    }

    /// <summary>A skill's displayed name, or its id if unknown.</summary>
    public static string SkillName(int skillTypeId)
    {
        try { if (skillTypes != null && skillTypes.ContainsKey(skillTypeId)) return Localized(skillTypes[skillTypeId].Name) ?? $"skill {skillTypeId}"; }
        catch (Exception e) { Plugin.Logger.LogWarning("skill name: " + e.Message); }
        return $"skill {skillTypeId}";
    }

    /// <summary>The game's built-in default text for the name.</summary>
    static string DefaultName(HeroType t)
    {
        string name = null;
        try { name = t.Name?.DefaultValue; } catch { }
        if (string.IsNullOrWhiteSpace(name)) try { name = t.Name?.Key; } catch { }
        return string.IsNullOrWhiteSpace(name) ? $"Unknown ({t.Id})" : name.Trim();
    }

    /// <summary>HeroGrade values are named Stars1..Stars6.</summary>
    static int StarsFrom(HeroGrade grade)
    {
        var s = grade.ToString();
        return s.Length > 0 && char.IsDigit(s[^1]) ? s[^1] - '0' : 0;
    }

    /// <summary>Reads fields one at a time and records which ones fail, instead of losing the whole champion.</summary>
    sealed class FieldReader
    {
        readonly Dictionary<string, (int Count, Exception First)> failures = new();

        public T Read<T>(string field, Func<T> read, T fallback)
        {
            try { return read(); }
            catch (Exception e)
            {
                failures.TryGetValue(field, out var f);
                failures[field] = (f.Count + 1, f.First ?? e);
                return fallback;
            }
        }

        public void LogFailures()
        {
            foreach (var (field, (count, first)) in failures)
                Plugin.Logger.LogWarning($"  field '{field}' failed for {count} champions: {first}");
        }
    }
}
