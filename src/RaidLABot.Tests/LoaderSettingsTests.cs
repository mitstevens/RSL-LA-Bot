using RaidLABotApp;
using Xunit;

namespace RaidLABot.Tests;

public class LoaderSettingsTests
{
    // Shape of BepInEx's doorstop_config.ini, with Windows line endings.
    const string Config =
        "# General options for Unity Doorstop\r\n[General]\r\n\r\n# Enable Doorstop?\r\nenabled = true\r\n\r\n" +
        "target_assembly = BepInEx\\core\\BepInEx.Unity.IL2CPP.dll\r\n\r\n[UnityMono]\r\ndebug_enabled = false\r\n";

    [Fact]
    public void Reads_the_General_enabled_setting_not_debug_enabled()
    {
        Assert.True(LoaderSettings.ReadEnabled(Config));
        Assert.False(LoaderSettings.ReadEnabled(Config.Replace("enabled = true", "enabled = false")));
    }

    [Fact]
    public void Switching_off_changes_only_that_value_and_keeps_line_endings()
    {
        string off = LoaderSettings.WithEnabled(Config, false);
        Assert.Equal(Config.Replace("\r\nenabled = true\r\n", "\r\nenabled = false\r\n"), off);
        Assert.Contains("debug_enabled = false", off);
        Assert.Equal(Config, LoaderSettings.WithEnabled(off, true)); // round trip restores the original exactly
    }

    [Fact]
    public void Works_with_unix_line_endings_and_extra_spaces()
    {
        const string unix = "[General]\nenabled=true  \nother = 1\n";
        Assert.Equal("[General]\nenabled=false  \nother = 1\n", LoaderSettings.WithEnabled(unix, false));
    }

    [Fact]
    public void Missing_setting_is_reported()
    {
        Assert.Null(LoaderSettings.ReadEnabled("[General]\n"));
        Assert.Throws<FormatException>(() => LoaderSettings.WithEnabled("[General]\n", true));
    }
}
