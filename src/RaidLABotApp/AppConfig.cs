using RaidLABot.Shared;

namespace RaidLABotApp;

/// <summary>The app's own settings (app.json in the data folder). The plugin never reads these.</summary>
public sealed class AppConfig
{
    /// <summary>Raid's folder, if the user had to locate it; null means the usual Plarium Play folder.</summary>
    public string? RaidFolder { get; set; }

    /// <summary>The user has read and accepted the notice shown on first start.</summary>
    public bool AcceptedNotice { get; set; }

    static string FilePath => Path.Combine(DataPaths.Dir, "app.json");

    public static AppConfig Load() => JsonFile.TryRead<AppConfig>(FilePath) ?? new AppConfig();

    public void Save() => JsonFile.Write(FilePath, this);
}
