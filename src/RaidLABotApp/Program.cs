using Velopack;

namespace RaidLABotApp;

static class Program
{
    [STAThread]
    static void Main()
    {
        // Must come first: when the installer runs the app for an install/update/uninstall step,
        // this handles it and exits; on a normal start it returns at once.
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => RemoveModFromRaid())
            .Run();

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }

    /// <summary>
    /// Uninstalling the app also takes the bot out of Raid. If Raid is running its files are locked,
    /// so the mod is switched off instead and Raid starts unmodified next time.
    /// </summary>
    static void RemoveModFromRaid()
    {
        try
        {
            var raid = RaidInstall.Find(AppConfig.Load().RaidFolder);
            var payload = ModPayload.Bundled();
            if (raid == null || payload == null || !ModPayload.IsInstalledIn(raid.GameDir)) return;
            if (RaidInstall.IsRaidRunning()) raid.SetModEnabled(false);
            else raid.UninstallMod(payload);
        }
        catch (Exception)
        {
            // Best effort: a problem here must never stop the app from uninstalling.
        }
    }
}
