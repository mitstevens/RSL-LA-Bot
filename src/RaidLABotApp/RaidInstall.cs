using System.Diagnostics;
using System.Text.RegularExpressions;

namespace RaidLABotApp;

/// <summary>Whether Raid's folder holds this app's version of the mod.</summary>
public enum ModState
{
    /// <summary>The bot isn't in Raid; it is only added when the user asks.</summary>
    NotInstalled,
    /// <summary>The bot is in Raid, but some files differ from the ones bundled with this app.</summary>
    NeedsUpdate,
    /// <summary>Raid holds exactly the files bundled with this app.</summary>
    UpToDate,
}

/// <summary>
/// Raid's install folder: installing and removing the mod there, and the mod on/off switch.
/// The switch is BepInEx's loader setting ("enabled" in doorstop_config.ini): when off, Raid starts
/// completely unmodified. Raid reads it at launch, so a change applies the next time Raid starts.
/// Raid locks the mod's files while it runs, so installing and removing need it closed.
/// </summary>
public sealed class RaidInstall
{
    public string GameDir { get; }
    string LoaderConfig => Path.Combine(GameDir, "doorstop_config.ini");

    RaidInstall(string gameDir) => GameDir = gameDir;

    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PlariumPlay", "StandAloneApps", "raid-shadow-legends", "build");

    /// <summary>Raid in <paramref name="savedFolder"/> if given and valid, else in the usual Plarium Play folder; null if neither.</summary>
    public static RaidInstall? Find(string? savedFolder) =>
        (savedFolder != null ? At(savedFolder) : null) ?? At(DefaultFolder);

    /// <summary>Raid in <paramref name="folder"/>, or null if Raid.exe isn't there.</summary>
    public static RaidInstall? At(string folder) =>
        File.Exists(Path.Combine(folder, "Raid.exe")) ? new RaidInstall(folder) : null;

    public static bool IsRaidRunning() => Process.GetProcessesByName("Raid").Length > 0;

    // ------------------------------------------------------------------ The mod

    public ModState GetModState(ModPayload payload) =>
        !ModPayload.IsInstalledIn(GameDir) ? ModState.NotInstalled
        : payload.OutdatedFiles(GameDir).Count > 0 ? ModState.NeedsUpdate
        : ModState.UpToDate;

    /// <summary>Installs or updates the mod; returns how many files changed.</summary>
    public int InstallMod(ModPayload payload)
    {
        EnsureRaidClosed();
        return payload.InstallTo(GameDir);
    }

    public void UninstallMod(ModPayload payload)
    {
        EnsureRaidClosed();
        payload.UninstallFrom(GameDir);
    }

    static void EnsureRaidClosed()
    {
        if (IsRaidRunning()) throw new InvalidOperationException("Close Raid first: it locks the mod's files while it runs.");
    }

    // ------------------------------------------------------------------ On/off switch

    /// <summary>True if the mod loader files are present in Raid's folder.</summary>
    public bool IsModInstalled =>
        File.Exists(LoaderConfig) && File.Exists(Path.Combine(GameDir, "winhttp.dll"));

    /// <summary>Whether the mod loads when Raid starts; null if the setting can't be read.</summary>
    public bool? IsModEnabled => IsModInstalled ? LoaderSettings.ReadEnabled(File.ReadAllText(LoaderConfig)) : null;

    public void SetModEnabled(bool enabled)
    {
        string text = File.ReadAllText(LoaderConfig);
        string updated = LoaderSettings.WithEnabled(text, enabled);
        if (updated == text) return;
        string tmp = LoaderConfig + ".tmp";
        File.WriteAllText(tmp, updated);
        File.Move(tmp, LoaderConfig, overwrite: true);
    }
}

/// <summary>Reads and edits the "enabled = true|false" line of doorstop_config.ini. Pure text logic, unit tested.</summary>
public static class LoaderSettings
{
    // Only spaces/tabs around the value, and the line ending is matched by lookahead, so editing the
    // line never touches "\r\n". "^" anchors to line start, so e.g. "debug_enabled" doesn't match.
    static readonly Regex EnabledLine = new(@"^(?<key>[ \t]*enabled[ \t]*=[ \t]*)(?<value>true|false)(?=[ \t]*\r?$)",
        RegexOptions.Multiline | RegexOptions.IgnoreCase);

    public static bool? ReadEnabled(string config)
    {
        var match = EnabledLine.Match(config);
        return match.Success ? bool.Parse(match.Groups["value"].Value) : null;
    }

    /// <summary>The config with the first "enabled" line (the [General] one) set to <paramref name="enabled"/>.</summary>
    public static string WithEnabled(string config, bool enabled)
    {
        if (!EnabledLine.IsMatch(config)) throw new FormatException("doorstop_config.ini has no 'enabled' setting");
        return EnabledLine.Replace(config, m => m.Groups["key"].Value + (enabled ? "true" : "false"), count: 1);
    }
}
