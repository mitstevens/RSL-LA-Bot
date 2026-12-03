using RaidLABotApp;
using Xunit;

namespace RaidLABot.Tests;

/// <summary>Installing, updating and removing the mod, against temporary folders standing in for the app and Raid.</summary>
public sealed class ModPayloadTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "RaidLABotTests", Guid.NewGuid().ToString("N"));
    string PayloadDir => Path.Combine(root, "mod");
    string GameDir => Path.Combine(root, "raid");

    public ModPayloadTests()
    {
        Write(PayloadDir, "winhttp.dll", "loader");
        Write(PayloadDir, "doorstop_config.ini", "enabled = true\n");
        Write(PayloadDir, @"BepInEx\core\BepInEx.Core.dll", "core");
        Write(PayloadDir, ModPayload.PluginFile, "bot v2");
        Write(PayloadDir, @"dotnet\coreclr.dll", "runtime");
        Write(GameDir, "Raid.exe", "the game");
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    static void Write(string dir, string relativePath, string content)
    {
        string path = Path.Combine(dir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    string Read(string relativePath) => File.ReadAllText(Path.Combine(GameDir, relativePath));
    bool InGame(string relativePath) => Path.Exists(Path.Combine(GameDir, relativePath));

    [Fact]
    public void Install_copies_every_file_and_leaves_nothing_outdated()
    {
        var payload = new ModPayload(PayloadDir);
        Assert.False(ModPayload.IsInstalledIn(GameDir));

        Assert.Equal(5, payload.InstallTo(GameDir));

        Assert.True(ModPayload.IsInstalledIn(GameDir));
        Assert.Empty(payload.OutdatedFiles(GameDir));
        Assert.Equal("bot v2", Read(ModPayload.PluginFile));
        Assert.Equal("the game", Read("Raid.exe"));
        Assert.Empty(Directory.GetFiles(GameDir, "*.new", SearchOption.AllDirectories));
    }

    [Fact]
    public void Update_replaces_only_changed_or_missing_files()
    {
        var payload = new ModPayload(PayloadDir);
        payload.InstallTo(GameDir);
        Write(GameDir, ModPayload.PluginFile, "bot v1");          // an older bot
        File.Delete(Path.Combine(GameDir, @"dotnet\coreclr.dll")); // a missing file

        Assert.Equal(new[] { ModPayload.PluginFile, @"dotnet\coreclr.dll" }, payload.OutdatedFiles(GameDir).OrderBy(f => f));
        Assert.Equal(2, payload.InstallTo(GameDir));
        Assert.Equal("bot v2", Read(ModPayload.PluginFile));
        Assert.Empty(payload.OutdatedFiles(GameDir));
    }

    [Fact]
    public void Same_size_but_different_content_counts_as_changed()
    {
        var payload = new ModPayload(PayloadDir);
        payload.InstallTo(GameDir);
        Write(GameDir, ModPayload.PluginFile, "bot v3"); // same length as "bot v2"

        Assert.Equal(new[] { ModPayload.PluginFile }, payload.OutdatedFiles(GameDir));
    }

    [Fact]
    public void The_users_on_off_switch_is_kept()
    {
        var payload = new ModPayload(PayloadDir);
        payload.InstallTo(GameDir);
        Write(GameDir, "doorstop_config.ini", "enabled = false\n");

        Assert.Empty(payload.OutdatedFiles(GameDir));
        payload.InstallTo(GameDir);
        Assert.Equal("enabled = false\n", Read("doorstop_config.ini"));
    }

    [Fact]
    public void Uninstall_removes_the_mod_and_what_BepInEx_generated_but_nothing_else()
    {
        var payload = new ModPayload(PayloadDir);
        payload.InstallTo(GameDir);
        Write(GameDir, @"BepInEx\interop\Generated.dll", "generated");
        Write(GameDir, @"BepInEx\LogOutput.log", "log");
        Directory.CreateDirectory(Path.Combine(GameDir, @"BepInEx\patchers")); // empty folder from the BepInEx zip
        Write(GameDir, @"BepInEx\plugins\SomeoneElses.dll", "other mod");

        payload.UninstallFrom(GameDir);

        Assert.False(ModPayload.IsInstalledIn(GameDir));
        foreach (string gone in new[] { "winhttp.dll", "doorstop_config.ini", "dotnet", @"BepInEx\core", @"BepInEx\interop", @"BepInEx\patchers", @"BepInEx\LogOutput.log" })
            Assert.False(InGame(gone), gone + " should be removed");
        Assert.Equal("other mod", Read(@"BepInEx\plugins\SomeoneElses.dll"));
        Assert.Equal("the game", Read("Raid.exe"));
    }

    [Fact]
    public void Uninstall_twice_is_harmless()
    {
        var payload = new ModPayload(PayloadDir);
        payload.InstallTo(GameDir);
        payload.UninstallFrom(GameDir);
        payload.UninstallFrom(GameDir);

        Assert.Equal(new[] { "Raid.exe" }, Directory.GetFileSystemEntries(GameDir).Select(Path.GetFileName));
    }

    [Fact]
    public void Raid_is_found_only_where_Raid_exe_is()
    {
        Assert.Equal(GameDir, RaidInstall.At(GameDir)?.GameDir);
        Assert.Null(RaidInstall.At(PayloadDir));
    }
}
