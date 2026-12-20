using RaidLABot.Shared;

namespace RaidLABotApp;

/// <summary>
/// Settings and status window. Talks to the in-game plugin only through the JSON files in
/// <see cref="DataPaths.Dir"/>: it writes settings/control requests and reads roster/status.
/// Controls are created in MainForm.Layout.cs.
/// </summary>
public sealed partial class MainForm : Form
{
    const int MinLevelShown = 50;
    const double ConnectedWithinSeconds = 5;

    BotSettings settings = new();
    List<RosterHero> roster = new();
    Dictionary<int, RosterHero> rosterById = new();
    List<ChampionInfo> champions = new();
    DateTime rosterFileTime, championsFileTime;
    bool suppressEvents; // true while controls are being filled from data, so they don't write back

    // Setup: Raid's folder, the mod files bundled with this app, and app updates (see MainForm.Setup.cs).
    readonly AppConfig config = AppConfig.Load();
    readonly ModPayload? payload = ModPayload.Bundled();
    readonly AppUpdater updater = new();
    RaidInstall? raid;
    BotStatus? liveStatus; // the plugin's status while Raid is connected, else null

    readonly ToolTip tips = new();
    readonly System.Windows.Forms.Timer refreshTimer = new() { Interval = 1000 };
    readonly System.Windows.Forms.Timer updateTimer = new() { Interval = (int)TimeSpan.FromHours(6).TotalMilliseconds };

    public MainForm()
    {
        Text = $"Raid LA Bot {BuildInfo.Version}";
        raid = RaidInstall.Find(config.RaidFolder);
        var screen = Screen.PrimaryScreen?.WorkingArea.Size ?? new Size(int.MaxValue, int.MaxValue);
        Size = new Size(Math.Min(Px(1150), screen.Width), Math.Min(Px(800), screen.Height));
        MinimumSize = new Size(Math.Min(Px(950), screen.Width), Math.Min(Px(760), screen.Height));
        Font = new Font("Segoe UI", 9.5f);
        StartPosition = FormStartPosition.CenterScreen;

        Directory.CreateDirectory(DataPaths.Dir);
        BuildLayout();
        LoadSettings();
        ReloadGameDataIfChanged(force: true);
        RefreshStatus();
        RefreshModSwitch();

        refreshTimer.Tick += (_, _) => OnRefreshTick();
        updateTimer.Tick += async (_, _) => await updater.CheckAsync();
        Shown += async (_, _) => await OnFirstShownAsync();
    }

    async Task OnFirstShownAsync()
    {
        if (!ConfirmNotice()) { Close(); return; }
        CheckMod();
        RefreshBanner();
        refreshTimer.Start();
        updateTimer.Start();
        await updater.CheckAsync();
    }

    void OnRefreshTick()
    {
        UpdateRaidRunning();
        ReloadGameDataIfChanged(force: false);
        RefreshStatus();
        RefreshModSwitch();
        RefreshBanner();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            refreshTimer.Dispose();
            updateTimer.Dispose();
            tips.Dispose();
        }
        base.Dispose(disposing);
    }

    // =====================================================================  Settings

    void LoadSettings()
    {
        settings = (JsonFile.TryRead<BotSettings>(DataPaths.Settings) ?? new BotSettings()).Normalize();
        suppressEvents = true;
        numMaxMatches.Value = Math.Min(settings.MaxMatches, (int)numMaxMatches.Maximum);
        numMinDelay.Value = (decimal)settings.MinActionDelaySeconds;
        numMaxDelay.Value = (decimal)settings.MaxActionDelaySeconds;
        numResultDelay.Value = (decimal)settings.ResultDelaySeconds;
        chkUseRefills.Checked = settings.UseOwnedRefills;
        suppressEvents = false;
        FillLists();
    }

    void SaveSettings()
    {
        try { JsonFile.Write(DataPaths.Settings, settings.Normalize()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Could not save settings: " + e.Message, Text);
        }
    }

    /// <summary>Applies a change from an options control and saves, unless controls are being filled from data.</summary>
    void UpdateSetting(Action apply)
    {
        if (suppressEvents) return;
        apply();
        SaveSettings();
    }

    /// <summary>Keeps min &lt;= max by moving the other box, then saves both.</summary>
    void OnDelayRangeChanged(bool minChanged)
    {
        if (suppressEvents) return;
        suppressEvents = true;
        if (minChanged && numMaxDelay.Value < numMinDelay.Value) numMaxDelay.Value = numMinDelay.Value;
        if (!minChanged && numMinDelay.Value > numMaxDelay.Value) numMinDelay.Value = numMaxDelay.Value;
        suppressEvents = false;
        settings.MinActionDelaySeconds = (double)numMinDelay.Value;
        settings.MaxActionDelaySeconds = (double)numMaxDelay.Value;
        SaveSettings();
    }

    // =====================================================================  List editing

    void MoveItem<T>(ListBox list, List<T> items, int direction)
    {
        int from = list.SelectedIndex, to = from + direction;
        if (from < 0 || to < 0 || to >= items.Count) return;
        (items[from], items[to]) = (items[to], items[from]);
        FillLists();
        list.SelectedIndex = to;
        SaveSettings();
    }

    void RemoveItem<T>(ListBox list, List<T> items)
    {
        int index = list.SelectedIndex;
        if (index < 0) return;
        items.RemoveAt(index);
        FillLists();
        if (list.Items.Count > 0) list.SelectedIndex = Math.Min(index, list.Items.Count - 1);
        SaveSettings();
    }

    void ClearItems<T>(List<T> items)
    {
        if (items.Count == 0) return;
        if (MessageBox.Show(this, "Clear this list?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        items.Clear();
        FillLists();
        SaveSettings();
    }

    void AddSelectedTo(List<int> target, int limit, string listName)
    {
        var selected = lvRoster.SelectedItems.Cast<ListViewItem>().Select(i => (RosterHero)i.Tag!).ToList();
        foreach (var hero in selected)
        {
            if (target.Contains(hero.Id)) continue;
            if (target.Count >= limit)
            {
                MessageBox.Show(this, $"{listName} holds up to {limit} champions.", Text);
                break;
            }
            target.Add(hero.Id);
        }
        if (selected.Count == 0) return;
        FillLists();
        SaveSettings();
    }

    /// <summary>The pick-order champions, once per name (tags and skill plans are shared by every copy).</summary>
    List<RosterHero> PickOrderChampions() => settings.PickHeroIds
        .Select(id => rosterById.TryGetValue(id, out var hero) ? hero : null)
        .OfType<RosterHero>()
        .DistinctBy(hero => hero.Name, StringComparer.OrdinalIgnoreCase)
        .ToList();

    void ShowMatchHistory()
    {
        using var dialog = new MatchHistoryForm(DataPaths.Matches);
        dialog.ShowDialog(this);
    }

    void EditTeamTags()
    {
        using var dialog = new TeamTagsForm(settings, PickOrderChampions().Select(h => h.Name).ToList());
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        dialog.ApplyTo(settings);
        FillLists();
        SaveSettings();
    }

    void EditSkillPlans()
    {
        var champions = PickOrderChampions().Select(h => new SkillPlansForm.Champion(h.Name, h.SkillForms)).ToList();
        using var dialog = new SkillPlansForm(settings, champions);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        dialog.ApplyTo(settings);
        FillLists();
        SaveSettings();
    }

    // =====================================================================  Ban search (matching logic is in ChampionSearch)

    void UpdateBanSuggestions()
    {
        var matches = ChampionSearch.Find(champions, txtBan.Text);
        lstBanSuggestions.BeginUpdate();
        lstBanSuggestions.Items.Clear();
        foreach (var m in matches) lstBanSuggestions.Items.Add(m);
        if (matches.Count > 0) lstBanSuggestions.SelectedIndex = 0;
        lstBanSuggestions.EndUpdate();
        if (matches.Count == 0) { HideBanSuggestions(); return; }

        var topLeft = PointToClient(txtBan.Parent!.PointToScreen(new Point(txtBan.Left, txtBan.Bottom + 1)));
        int rows = Math.Min(matches.Count, 8);
        lstBanSuggestions.Bounds = new Rectangle(topLeft.X, topLeft.Y, txtBan.Width, rows * lstBanSuggestions.ItemHeight + 4);
        lstBanSuggestions.Visible = true;
        lstBanSuggestions.BringToFront();
    }

    void HideBanSuggestions() => lstBanSuggestions.Visible = false;

    void OnBanKeyDown(object? sender, KeyEventArgs e)
    {
        bool open = lstBanSuggestions.Visible && lstBanSuggestions.Items.Count > 0;
        switch (e.KeyCode)
        {
            case Keys.Down when open:
                lstBanSuggestions.SelectedIndex = Math.Min(lstBanSuggestions.SelectedIndex + 1, lstBanSuggestions.Items.Count - 1);
                break;
            case Keys.Up when open:
                lstBanSuggestions.SelectedIndex = Math.Max(lstBanSuggestions.SelectedIndex - 1, 0);
                break;
            case Keys.Enter:
                AddBan();
                break;
            case Keys.Escape:
                HideBanSuggestions();
                break;
            default:
                return;
        }
        e.Handled = e.SuppressKeyPress = true;
    }

    /// <summary>
    /// Adds the champion for the current search. The suggestion list always reflects the current text,
    /// so this does not depend on whether it is still visible (clicking Add moves focus and hides it first).
    /// </summary>
    void AddBan()
    {
        string typed = txtBan.Text.Trim();
        var highlighted = (lstBanSuggestions.SelectedItem as ChampionSearch.Match)?.Champion;
        string? name = ChampionSearch.Resolve(champions, typed, highlighted)?.Name;
        if (name == null)
        {
            if (typed.Length == 0) return;
            if (champions.Count > 0)
            {
                MessageBox.Show(this, $"No champion called \"{typed}\". Pick one from the suggestions.", Text);
                return;
            }
            name = typed; // catalogue not loaded yet (Raid never started): accept as typed
        }

        txtBan.Clear();
        HideBanSuggestions();
        txtBan.Focus();
        if (settings.BanNames.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
        settings.BanNames.Add(name);
        FillLists();
        SaveSettings();
    }

    // =====================================================================  Display

    string DescribeHero(int heroId) => rosterById.TryGetValue(heroId, out var h)
        ? $"{h.Name}  {h.Stars}{Star} lv{h.Level}"
        : $"Unknown champion #{heroId}";

    /// <summary>A pick-order entry with its tags and skill plan, e.g. "Pallas  6* lv60  [Support, Reviver]  (skill plan)".</summary>
    string DescribePick(int heroId)
    {
        if (!rosterById.TryGetValue(heroId, out var h)) return DescribeHero(heroId);
        var tags = settings.TagsOf(h.Name);
        return DescribeHero(heroId)
               + (tags.Count > 0 ? $"  [{string.Join(", ", tags)}]" : "")
               + (settings.SkillPlanOf(h.Name) != null ? "  (skill plan)" : "");
    }

    string DescribeBan(string name) =>
        champions.Count == 0 || champions.Any(c => c.IsNamed(name)) ? name : $"{name}  (unknown name)";

    /// <summary>"UndeadHordes" -> "Undead Hordes".</summary>
    static string FactionLabel(string faction) =>
        string.Concat(faction.Select((c, i) => i > 0 && char.IsUpper(c) && !char.IsUpper(faction[i - 1]) ? " " + c : c.ToString()));

    void FillLists()
    {
        FillListBox(lstPicks, settings.PickHeroIds.Select(DescribePick));
        FillListBox(lstLeaders, settings.LeaderHeroIds.Select(DescribeHero));
        FillListBox(lstBans, settings.BanNames.Select(DescribeBan));
    }

    static void FillListBox(ListBox list, IEnumerable<string> lines)
    {
        int selected = list.SelectedIndex;
        list.BeginUpdate();
        list.Items.Clear();
        int n = 1;
        foreach (var line in lines) list.Items.Add($"{n++}. {line}");
        if (selected >= 0 && selected < list.Items.Count) list.SelectedIndex = selected;
        list.EndUpdate();
    }

    void FillRosterView()
    {
        string query = txtSearch.Text.Trim();
        var shown = roster.Where(h =>
            (chkShowAll.Checked || (h.Level >= MinLevelShown && !h.InVault)) &&
            (query.Length == 0 || h.Name.Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();

        lvRoster.BeginUpdate();
        lvRoster.Items.Clear();
        foreach (var h in shown)
        {
            string name = h.InVault ? h.Name + " (Vault)" : h.Name;
            lvRoster.Items.Add(new ListViewItem(new[] { name, h.Level.ToString(), h.Stars.ToString(), h.Rarity, FactionLabel(h.Faction) }) { Tag = h });
        }
        lvRoster.EndUpdate();
        lblRosterCount.Text = roster.Count == 0 ? "" : $"{shown.Count} of {roster.Count} shown";
    }

    // =====================================================================  Files from the plugin

    void ReloadGameDataIfChanged(bool force)
    {
        bool rosterChanged = FileChanged(DataPaths.Roster, ref rosterFileTime) || force;
        bool championsChanged = FileChanged(DataPaths.Champions, ref championsFileTime) || force;

        if (rosterChanged && JsonFile.TryRead<List<RosterHero>>(DataPaths.Roster) is { } loadedRoster)
        {
            roster = loadedRoster;
            rosterById = roster.GroupBy(h => h.Id).ToDictionary(g => g.Key, g => g.First());
            FillRosterView();
            FillLists();
        }
        if (championsChanged && JsonFile.TryRead<List<ChampionInfo>>(DataPaths.Champions) is { } catalogue)
        {
            champions = catalogue;
            if (ChampionSearch.NormalizeNames(settings.BanNames, champions)) SaveSettings();
            FillLists();
        }
    }

    static bool FileChanged(string path, ref DateTime lastSeen)
    {
        if (!File.Exists(path)) return false;
        var time = File.GetLastWriteTimeUtc(path);
        if (time == lastSeen) return false;
        lastSeen = time;
        return true;
    }

    void RequestRosterRefresh()
    {
        try { File.WriteAllText(DataPaths.RosterRequest, DateTime.UtcNow.ToString("O")); }
        catch (IOException e) { MessageBox.Show(this, "Could not request a refresh: " + e.Message, Text); }
    }

    void SendRunRequest(bool run)
    {
        if (run && settings.PickHeroIds.Count == 0 &&
            MessageBox.Show(this, "Your pick order is empty, so the game's auto-pick will choose your champions. Start anyway?",
                Text, MessageBoxButtons.YesNo) != DialogResult.Yes)
            return;
        try { JsonFile.Write(DataPaths.Control, new BotControl { Running = run, RequestId = DateTime.UtcNow.Ticks }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Could not send the request: " + e.Message, Text);
        }
    }

    void RefreshStatus()
    {
        var status = JsonFile.TryRead<BotStatus>(DataPaths.Status);
        bool connected = status != null && (DateTime.Now - status.Updated).TotalSeconds < ConnectedWithinSeconds;
        liveStatus = connected ? status : null;
        // Only the plugin that matches this app, on a Raid version it fully supports, may be started.
        SetButtonEnabled(btnStart, connected && !status!.Running && PluginMatchesApp(status) && status.HooksFailed == 0, Green);
        SetButtonEnabled(btnStop, connected && status!.Running, Red);

        if (!connected)
        {
            lblConnection.Text = $"{Dot} Raid not connected";
            lblConnection.ForeColor = Color.Gray;
            lblStage.Text = modState == ModState.NotInstalled ? "Install the bot into Raid first (see above)."
                          : chkModEnabled.Checked || raid == null ? "Start Raid to connect."
                          : "The bot is switched off (see Bot in Raid).";
            lblCounts.Text = lblMessage.Text = "";
            return;
        }

        lblConnection.Text = status!.Running ? $"{Dot} Bot running" : $"{Dot} Connected, bot stopped";
        lblConnection.ForeColor = status.Running ? Green : Amber;
        lblStage.Text = "Screen: " + status.Stage;
        lblCounts.Text = StatusText.Counts(status);
        lblMessage.Text = roster.Count == 0 ? "Loading your roster from the game..." : status.Message.Trim();

        var recent = Enumerable.Reverse(status.Recent).ToList();
        bool changed = lstActivity.Items.Count != recent.Count ||
                       (recent.Count > 0 && !Equals(lstActivity.Items[0], recent[0]));
        if (!changed) return;
        lstActivity.BeginUpdate();
        lstActivity.Items.Clear();
        foreach (var line in recent) lstActivity.Items.Add(line);
        lstActivity.EndUpdate();
    }

    // =====================================================================  Mod on/off switch

    void RefreshModSwitch()
    {
        bool? enabled = null;
        string note;
        bool installed = raid != null && ModPayload.IsInstalledIn(raid.GameDir);
        btnRepair.Enabled = raid != null && payload != null;
        btnUninstall.Enabled = installed && payload != null;
        if (raid == null) note = "Raid wasn't found.";
        else if (!raid.IsModInstalled) note = "The bot isn't installed in Raid.";
        else
        {
            try { enabled = raid.IsModEnabled; } catch (IOException) { }
            note = enabled == null ? "Couldn't read the bot's on/off setting."
                 : RaidInstall.IsRaidRunning() ? "Changes apply the next time Raid starts."
                 : "";
        }

        suppressEvents = true;
        chkModEnabled.Enabled = enabled != null;
        chkModEnabled.Checked = enabled ?? false;
        suppressEvents = false;
        lblModNote.Text = note;
    }

    void OnModSwitchChanged()
    {
        if (suppressEvents || raid == null) return;
        try
        {
            raid.SetModEnabled(chkModEnabled.Checked);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException)
        {
            MessageBox.Show(this, "Could not change the setting: " + e.Message, Text);
        }
        RefreshModSwitch();
    }
}
