using RaidLABot.Shared;

namespace RaidLABotApp;

// Setup: the first-start notice, installing/updating/removing the mod in Raid, app updates,
// and the notice bar at the top of the window that says when any of it needs the user.
public sealed partial class MainForm
{
    /// <summary>What the notice bar shows; null hides it.</summary>
    sealed record Notice(string Text, Color Color, string? ButtonText = null, Action? OnClick = null);

    ModState? modState;          // null until checked, or if Raid or the bundled mod files are missing
    string? modError;            // why the last install/update in Raid failed
    string? modUpdatedTo;        // set after the app updated Raid's copy of the mod, until dismissed
    bool raidRunning;
    int? updateProgress;         // percent while an app update downloads
    Notice? shownNotice;

    const string RiskNotice =
        "Raid LA Bot plays Live Arena for you by modding the Raid game client on this PC.\n\n" +
        "Plarium's Terms of Service don't allow third-party tools that automate the game. Using this bot " +
        "can get your account suspended or banned. Use it at your own risk.\n\n" +
        "Do you want to continue?";

    /// <summary>Shows the risk notice until it has been accepted once. False if the user declines.</summary>
    bool ConfirmNotice()
    {
        if (config.AcceptedNotice) return true;
        if (MessageBox.Show(this, RiskNotice, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return false;
        config.AcceptedNotice = true;
        SaveConfig();
        return true;
    }

    void SaveConfig()
    {
        try { config.Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Could not save the app's settings: " + e.Message, Text);
        }
    }

    static bool PluginMatchesApp(BotStatus status) => status.PluginVersion == BuildInfo.Version;

    /// <summary>Tracks Raid starting and stopping; when it closes, Raid's copy of the mod can be brought up to date.</summary>
    void UpdateRaidRunning()
    {
        bool running = RaidInstall.IsRaidRunning();
        bool closed = raidRunning && !running;
        raidRunning = running;
        if (closed) CheckMod();
    }

    /// <summary>
    /// Checks Raid's copy of the mod against the files bundled with this app. If it is installed but
    /// different (the app was updated) and Raid is closed, updates it right away. A first install is
    /// only ever done when the user asks.
    /// </summary>
    void CheckMod()
    {
        raidRunning = RaidInstall.IsRaidRunning();
        if (raid == null || payload == null) { modState = null; return; }
        try
        {
            modState = raid.GetModState(payload);
            if (modState == ModState.NeedsUpdate && !raidRunning)
            {
                raid.InstallMod(payload);
                modState = ModState.UpToDate;
                modUpdatedTo = BuildInfo.Version;
            }
            modError = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            modError = e.Message;
        }
    }

    // ------------------------------------------------------------------ Notice bar

    /// <summary>The most important thing the user needs to know or do right now, if anything.</summary>
    Notice? CurrentNotice()
    {
        if (updateProgress is int percent)
            return new Notice($"Downloading version {updater.AvailableVersion}... {percent}%", Green);
        if (raid == null)
            return new Notice("Raid wasn't found in the usual Plarium Play folder.", Amber, "Find Raid...", LocateRaid);
        if (payload == null)
            return new Notice("This copy of the app is missing the bot's files. Please reinstall the app.", Red);
        if (modError != null)
            return new Notice("Couldn't update the bot in Raid: " + modError, Red, "Try again", InstallMod);
        if (modState == ModState.NotInstalled)
            return new Notice(raidRunning ? "The bot isn't installed in Raid yet. Close Raid, then click Install."
                                          : "The bot isn't installed in Raid yet.", Amber, "Install", InstallMod);
        if (modState == ModState.NeedsUpdate)
            return new Notice("A new version of the bot is ready for Raid. Close Raid to finish updating it.", Amber);
        if (liveStatus is { } status && !PluginMatchesApp(status))
            return new Notice($"Raid is running a different version of the bot ({DescribeVersion(status.PluginVersion)}). " +
                              $"Restart Raid to use version {BuildInfo.Version}.", Amber);
        if (liveStatus is { HooksFailed: > 0 })
            return updater.AvailableVersion is { } fix
                ? new Notice($"Raid has changed, and this version of the bot doesn't support it yet. Version {fix} is available.", Red, "Update now", InstallUpdate)
                : new Notice("Raid has changed, and this version of the bot doesn't support it yet, so it won't start. Wait for a bot update.", Red);
        if (updater.AvailableVersion is { } version)
            return new Notice($"Version {version} of Raid LA Bot is available.", Green, "Update now", InstallUpdate);
        if (modUpdatedTo != null)
            return new Notice($"The bot in Raid was updated to version {modUpdatedTo}.", Green, "OK", () => modUpdatedTo = null);
        return null;
    }

    static string DescribeVersion(string version) => version.Length == 0 ? "an older one" : version;

    void RefreshBanner()
    {
        var notice = CurrentNotice();
        if (notice == shownNotice) return; // records compare by value: nothing changed
        shownNotice = notice;
        pnlBanner.Visible = notice != null;
        if (notice == null) return;
        lblBanner.Text = notice.Text;
        pnlBanner.BackColor = Tint(notice.Color);
        btnBanner.Visible = notice.ButtonText != null;
        btnBanner.Text = notice.ButtonText ?? "";
    }

    /// <summary>A light, solid version of <paramref name="color"/>. (Semi-transparent colors render unevenly in WinForms.)</summary>
    static Color Tint(Color color)
    {
        const double Strength = 0.18;
        Color back = SystemColors.Control;
        int Mix(int c, int b) => (int)Math.Round(b + (c - b) * Strength);
        return Color.FromArgb(Mix(color.R, back.R), Mix(color.G, back.G), Mix(color.B, back.B));
    }

    void OnBannerButtonClick()
    {
        shownNotice?.OnClick?.Invoke();
        RefreshBanner();
    }

    // ------------------------------------------------------------------ Actions

    void LocateRaid()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Find Raid.exe (in Raid's \"build\" folder)",
            Filter = "Raid|Raid.exe",
            InitialDirectory = Directory.Exists(RaidInstall.DefaultFolder) ? RaidInstall.DefaultFolder : "",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var found = RaidInstall.At(Path.GetDirectoryName(dialog.FileName)!);
        if (found == null) { MessageBox.Show(this, "That isn't Raid's folder.", Text); return; }
        raid = found;
        config.RaidFolder = found.GameDir;
        SaveConfig();
        CheckMod();
    }

    /// <summary>Installs the bot into Raid, or repairs it: every missing or changed file is put back.</summary>
    void InstallMod()
    {
        if (raid == null || payload == null) return;
        if (RaidInstall.IsRaidRunning()) { MessageBox.Show(this, "Close Raid first, then try again.", Text); return; }

        bool firstInstall = !ModPayload.IsInstalledIn(raid.GameDir);
        int changed;
        try { changed = raid.InstallMod(payload); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageBox.Show(this, "Couldn't install the bot into Raid: " + e.Message, Text);
            return;
        }
        modUpdatedTo = null;
        CheckMod();
        RefreshModSwitch();
        MessageBox.Show(this,
            firstInstall ? "The bot is installed in Raid.\n\nStart Raid as usual. The first start takes a few minutes " +
                           "longer while the mod loader prepares, and Raid may look frozen. After that, this window connects by itself."
            : changed == 0 ? "Everything was already in place. Nothing needed repairing."
            : $"Repaired: {changed} file{(changed == 1 ? "" : "s")} put back.", Text);
    }

    void UninstallMod()
    {
        if (raid == null || payload == null || !ModPayload.IsInstalledIn(raid.GameDir)) return;
        if (RaidInstall.IsRaidRunning()) { MessageBox.Show(this, "Close Raid first, then try again.", Text); return; }
        if (MessageBox.Show(this, "Remove the bot and its mod loader (BepInEx) from Raid? Raid will start unmodified.\n\n" +
                                  "Your bot settings are kept, and you can install it again at any time.",
                Text, MessageBoxButtons.YesNo) != DialogResult.Yes)
            return;
        try { raid.UninstallMod(payload); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageBox.Show(this, "Couldn't remove everything: " + e.Message, Text);
        }
        modUpdatedTo = null;
        CheckMod();
        RefreshModSwitch();
    }

    async void InstallUpdate()
    {
        updateProgress = 0;
        RefreshBanner();
        try
        {
            // Progress is reported from a background thread.
            await updater.InstallAndRestartAsync(p => BeginInvoke(() => { updateProgress = p; RefreshBanner(); }));
        }
        catch (Exception e)
        {
            // async void: every failure must be handled here, or it would crash the app.
            updateProgress = null;
            RefreshBanner();
            MessageBox.Show(this, "The update couldn't be installed: " + e.Message + "\n\nYou can try again later.", Text);
        }
    }
}
