using System;
using System.IO;
using RaidLABot.Shared;

namespace RaidLABot;

/// <summary>File-based communication with the desktop app (see Shared/Contracts.cs).</summary>
internal static class Ipc
{
    public static BotSettings Settings { get; private set; } = new();

    static DateTime settingsWriteTime;
    static long lastControlRequestId;

    public static void Initialize()
    {
        Directory.CreateDirectory(DataPaths.Dir);
        if (!File.Exists(DataPaths.Settings)) TryWrite(DataPaths.Settings, new BotSettings());
        ReloadSettingsIfChanged();
        // Ignore any start/stop request left over from a previous session.
        lastControlRequestId = JsonFile.TryRead<BotControl>(DataPaths.Control)?.RequestId ?? 0;
    }

    public static void ReloadSettingsIfChanged()
    {
        try
        {
            var time = File.GetLastWriteTimeUtc(DataPaths.Settings);
            if (time == settingsWriteTime) return;
            var loaded = JsonFile.TryRead<BotSettings>(DataPaths.Settings);
            if (loaded == null) return; // mid-write; try again next poll
            settingsWriteTime = time;
            Settings = loaded.Normalize();
            Plugin.Logger.LogInfo($"settings loaded: {Settings.PickHeroIds.Count} picks, {Settings.BanNames.Count} bans, " +
                                  $"{Settings.LeaderHeroIds.Count} leaders, max matches {Settings.MaxMatches}, " +
                                  $"action delay {Settings.MinActionDelaySeconds:0.#}-{Settings.MaxActionDelaySeconds:0.#}s, " +
                                  $"owned refills {(Settings.UseOwnedRefills ? "on" : "off")}");
        }
        catch (Exception e) { Plugin.Logger.LogWarning("settings: " + e.Message); }
    }

    /// <summary>Returns the requested running state if the app sent a new request, otherwise null.</summary>
    public static bool? TakeControlRequest()
    {
        var control = JsonFile.TryRead<BotControl>(DataPaths.Control);
        if (control == null || control.RequestId == lastControlRequestId) return null;
        lastControlRequestId = control.RequestId;
        return control.Running;
    }

    /// <summary>True (once) if the app asked for the roster to be re-read.</summary>
    public static bool TakeRosterRequest()
    {
        if (!File.Exists(DataPaths.RosterRequest)) return false;
        try { File.Delete(DataPaths.RosterRequest); } catch (IOException) { }
        return true;
    }

    public static void TryWrite<T>(string path, T value)
    {
        try { JsonFile.Write(path, value); }
        catch (Exception e) { Plugin.Logger.LogWarning($"write {Path.GetFileName(path)}: {e.Message}"); }
    }
}
