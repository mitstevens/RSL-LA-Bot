using RaidLABot.Shared;
using Velopack;
using Velopack.Sources;

namespace RaidLABotApp;

/// <summary>
/// Updates the app from the project's GitHub Releases (published by release.ps1). Only an installed copy
/// can update itself; a development build run from the build folder never checks.
/// An update replaces the app and its bundled mod files; the app then brings Raid's copy of the mod up
/// to date the next time Raid is closed.
/// </summary>
public sealed class AppUpdater
{
    readonly UpdateManager manager = new(new GithubSource(BuildInfo.RepositoryUrl, accessToken: null, prerelease: false));
    UpdateInfo? available;

    public bool IsInstalled => manager.IsInstalled;

    /// <summary>The newer version found by the last check, or null.</summary>
    public string? AvailableVersion => available?.TargetFullRelease.Version.ToString();

    /// <summary>
    /// Looks for a newer release. Any failure (offline, GitHub unreachable or rate-limited) just means
    /// "no update found this time": a background check must never interrupt the user.
    /// </summary>
    public async Task CheckAsync()
    {
        if (!manager.IsInstalled) return;
        try { available = await manager.CheckForUpdatesAsync(); }
        catch (Exception) { available = null; }
    }

    /// <summary>Downloads the available update, then closes the app, applies it and restarts.</summary>
    public async Task InstallAndRestartAsync(Action<int> progress)
    {
        if (available == null) throw new InvalidOperationException("No update is available.");
        await manager.DownloadUpdatesAsync(available, progress);
        manager.ApplyUpdatesAndRestart(available);
    }
}
