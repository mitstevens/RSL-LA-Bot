using RaidLABot.Shared;

namespace RaidLABotApp;

// Builds the window's controls. Behaviour lives in MainForm.cs.
public sealed partial class MainForm
{
    // Symbols are built from code points so this source file stays plain ASCII (no encoding issues).
    static readonly string Star = Sym(0x2605), Up = Sym(0x25B2), Down = Sym(0x25BC), Play = Sym(0x25B6),
                           StopSign = Sym(0x25A0), Arrow = Sym(0x2192), Dot = Sym(0x25CF);
    static string Sym(int codePoint) => char.ConvertFromUtf32(codePoint);

    /// <summary>
    /// Converts a size designed at 100% display scaling to this screen's pixels. Fonts grow with Windows
    /// scaling on their own; every fixed pixel size must go through this so it grows with them.
    /// </summary>
    int Px(int logical) => LogicalToDeviceUnits(logical);

    static readonly Color Green = Color.FromArgb(46, 160, 67), Red = Color.FromArgb(200, 55, 55), Amber = Color.FromArgb(200, 120, 0);

    // Notice bar (setup, updates)
    TableLayoutPanel pnlBanner = null!;
    Label lblBanner = null!;
    Button btnBanner = null!;
    // Status
    Label lblConnection = null!, lblStage = null!, lblCounts = null!, lblMessage = null!;
    Button btnStart = null!, btnStop = null!;
    ListBox lstActivity = null!;
    // Roster
    TextBox txtSearch = null!;
    CheckBox chkShowAll = null!;
    Label lblRosterCount = null!;
    ListView lvRoster = null!;
    // Lists
    ListBox lstPicks = null!, lstLeaders = null!, lstBans = null!, lstBanSuggestions = null!;
    TextBox txtBan = null!;
    // Options
    NumericUpDown numMaxMatches = null!, numMinDelay = null!, numMaxDelay = null!, numResultDelay = null!;
    CheckBox chkUseRefills = null!;
    // Bot in Raid
    CheckBox chkModEnabled = null!;
    Label lblModNote = null!;
    Button btnRepair = null!, btnUninstall = null!;

    void BuildLayout()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, Padding = new Padding(Px(10)) };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(225)));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(BuildBanner(), 0, 0);

        var top = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(270)));
        top.Controls.Add(BuildStatusPanel(), 0, 0);
        top.Controls.Add(BuildModGroup(), 1, 0);
        root.Controls.Add(top, 0, 1);

        var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3 };
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
        columns.Controls.Add(BuildRosterPanel(), 0, 0);
        columns.Controls.Add(BuildPickAndLeaderPanel(), 1, 0);
        columns.Controls.Add(BuildBanAndOptionsPanel(), 2, 0);
        root.Controls.Add(columns, 0, 2);

        Controls.Add(root);
    }

    /// <summary>A bar across the top for anything that needs the user (see CurrentNotice); hidden otherwise.</summary>
    Control BuildBanner()
    {
        // Anchored on both sides, so long text wraps within the bar instead of running past the button.
        lblBanner = new Label { AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(Px(8), Px(6), Px(8), Px(6)) };
        btnBanner = new Button { AutoSize = true, Anchor = AnchorStyles.Right, MinimumSize = new Size(Px(110), Px(30)), Margin = new Padding(Px(4)) };
        btnBanner.Click += (_, _) => OnBannerButtonClick();

        pnlBanner = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Visible = false, Margin = new Padding(0, 0, 0, Px(6)) };
        pnlBanner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pnlBanner.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pnlBanner.Controls.Add(lblBanner, 0, 0);
        pnlBanner.Controls.Add(btnBanner, 1, 0);
        return pnlBanner;
    }

    Control BuildStatusPanel()
    {
        lblConnection = new Label { AutoSize = true, Font = new Font(Font.FontFamily, 11f, FontStyle.Bold) };
        lblStage = new Label { AutoSize = true };
        lblCounts = new Label { AutoSize = true };
        // The message is the only part whose length varies: it gets the space left over and wraps within it,
        // ending in "..." if it still doesn't fit (hovering shows all of it; the activity list has it too).
        lblMessage = new Label { Dock = DockStyle.Fill, AutoEllipsis = true };
        btnStart = ColoredButton($"{Play}  Start", Green);
        btnStop = ColoredButton($"{StopSign}  Stop", Red);
        btnStart.Click += (_, _) => SendRunRequest(true);
        btnStop.Click += (_, _) => SendRunRequest(false);

        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, Px(4), 0, 0) };
        var history = new Button { Text = "Match history", Width = Px(115), Height = Px(36) };
        history.Click += (_, _) => ShowMatchHistory();
        tips.SetToolTip(history, "Wins and losses: overall, per champion, against each opponent champion, and every match");
        buttons.Controls.AddRange(new Control[] { btnStart, btnStop, history });

        var footnote = new Label { Text = "Settings save automatically. F8 in game: start/stop.", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, Px(2), 3, 0) };

        // Fixed-size rows above and below the message, so the buttons and footnote always stay in view.
        var left = Rows((SizeType.AutoSize, 0), (SizeType.AutoSize, 0), (SizeType.AutoSize, 0), (SizeType.Percent, 100), (SizeType.AutoSize, 0), (SizeType.AutoSize, 0));
        left.Margin = Padding.Empty;
        Control[] parts = { lblConnection, lblStage, lblCounts, lblMessage, buttons, footnote };
        for (int row = 0; row < parts.Length; row++) left.Controls.Add(parts[row], 0, row);

        lstActivity = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true, Font = new Font("Consolas", 9f), AccessibleName = "Activity" };

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(370)));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.Controls.Add(left, 0, 0);
        layout.Controls.Add(lstActivity, 1, 0);
        return Group("Status", layout);
    }

    /// <summary>The bot's installation in Raid: on/off switch, repair, uninstall.</summary>
    Control BuildModGroup()
    {
        chkModEnabled = new CheckBox { Text = "Load the bot when Raid starts", AutoSize = true };
        chkModEnabled.CheckedChanged += (_, _) => OnModSwitchChanged();
        tips.SetToolTip(chkModEnabled, "When off, Raid starts completely unmodified. Takes effect the next time Raid starts.");
        lblModNote = WrappingNote("");
        btnRepair = new Button { Text = "Repair", AutoSize = true };
        btnRepair.Click += (_, _) => InstallMod();
        tips.SetToolTip(btnRepair, "Puts back any of the bot's files in Raid that are missing or changed. Raid must be closed.");
        btnUninstall = new Button { Text = "Uninstall from Raid", AutoSize = true };
        btnUninstall.Click += (_, _) => UninstallMod();
        tips.SetToolTip(btnUninstall, "Removes the bot and its mod loader from Raid. Raid must be closed. Your settings are kept.");
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, Px(4), 0, 0) };
        buttons.Controls.AddRange(new Control[] { btnRepair, btnUninstall });

        var layout = Rows((SizeType.AutoSize, 0), (SizeType.AutoSize, 0), (SizeType.AutoSize, 0));
        layout.Controls.Add(chkModEnabled, 0, 0);
        layout.Controls.Add(lblModNote, 0, 1);
        layout.Controls.Add(buttons, 0, 2);
        return Group("Bot in Raid", layout);
    }

    Control BuildRosterPanel()
    {
        txtSearch = new TextBox { Dock = DockStyle.Fill, PlaceholderText = "Search your champions...", AccessibleName = "Roster search" };
        txtSearch.TextChanged += (_, _) => FillRosterView();
        chkShowAll = new CheckBox { Text = "Show all champions", AutoSize = true };
        tips.SetToolTip(chkShowAll, $"When unchecked, only champions at level {MinLevelShown}+ that are not in the Vault are listed.");
        chkShowAll.CheckedChanged += (_, _) => FillRosterView();
        lblRosterCount = new Label { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 6, 3, 0) };

        lvRoster = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, AccessibleName = "Roster" };
        lvRoster.Columns.Add("Name", Px(165));
        lvRoster.Columns.Add("Lv", Px(36));
        lvRoster.Columns.Add(Star, Px(28));
        lvRoster.Columns.Add("Rarity", Px(82));
        lvRoster.Columns.Add("Faction", Px(100));
        lvRoster.DoubleClick += (_, _) => AddSelectedTo(settings.PickHeroIds, BotSettings.MaxPicks, "Pick order");

        var addPick = new Button { Text = $"Add to picks {Arrow}", AutoSize = true };
        addPick.Click += (_, _) => AddSelectedTo(settings.PickHeroIds, BotSettings.MaxPicks, "Pick order");
        var addLeader = new Button { Text = $"Add to leaders {Arrow}", AutoSize = true };
        addLeader.Click += (_, _) => AddSelectedTo(settings.LeaderHeroIds, BotSettings.MaxPicks, "Leader preference");
        var refresh = new Button { Text = "Refresh roster", AutoSize = true };
        refresh.Click += (_, _) => RequestRosterRefresh();

        var options = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        options.Controls.AddRange(new Control[] { chkShowAll, lblRosterCount });
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill };
        buttons.Controls.AddRange(new Control[] { addPick, addLeader, refresh });

        var layout = Rows((SizeType.Absolute, 32), (SizeType.Absolute, 30), (SizeType.Percent, 100), (SizeType.Absolute, 40));
        layout.Controls.Add(txtSearch, 0, 0);
        layout.Controls.Add(options, 0, 1);
        layout.Controls.Add(lvRoster, 0, 2);
        layout.Controls.Add(buttons, 0, 3);
        return Group("Your champions (double-click to add to pick order)", layout);
    }

    Control BuildPickAndLeaderPanel()
    {
        lstPicks = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true, AccessibleName = "Pick order" }; // tags can make entries long
        lstLeaders = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, AccessibleName = "Leader preference" };

        var layout = Rows((SizeType.Percent, 62), (SizeType.Percent, 38));
        var tags = DialogButton("Tags...", "Tag champions (Nuker, Support, Reviver, your own) and set how many of each the team needs", EditTeamTags);
        var skills = DialogButton("Skills...", "Choose how champions use their skills in battle: priorities, skills not to use, and an opener", EditSkillPlans);

        layout.Controls.Add(OrderedListGroup($"Pick order (top = first choice, up to {BotSettings.MaxPicks})", lstPicks, () => settings.PickHeroIds, tags, skills), 0, 0);
        layout.Controls.Add(OrderedListGroup("Leader preference (first one on your team)", lstLeaders, () => settings.LeaderHeroIds), 0, 1);
        return layout;
    }

    Control BuildBanAndOptionsPanel()
    {
        var layout = Rows((SizeType.Percent, 50), (SizeType.Percent, 50));
        layout.Controls.Add(BuildBanGroup(), 0, 0);
        layout.Controls.Add(BuildOptionsGroup(), 0, 1);
        return layout;
    }

    Control BuildBanGroup()
    {
        txtBan = new TextBox { Dock = DockStyle.Fill, PlaceholderText = "Search any champion...", AccessibleName = "Ban search" };
        txtBan.TextChanged += (_, _) => UpdateBanSuggestions();
        txtBan.KeyDown += OnBanKeyDown;
        txtBan.Leave += (_, _) => BeginInvoke(() => { if (!lstBanSuggestions.Focused) HideBanSuggestions(); });
        var addBan = new Button { Text = "Add", Dock = DockStyle.Fill };
        addBan.Click += (_, _) => AddBan();

        // Suggestions float over the form below the search box (a plain ListBox, so it never steals typing focus).
        lstBanSuggestions = new ListBox { Visible = false, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle, AccessibleName = "Ban suggestions" };
        lstBanSuggestions.Click += (_, _) => AddBan();
        lstBanSuggestions.KeyDown += OnBanKeyDown;
        lstBanSuggestions.Leave += (_, _) => { if (!txtBan.Focused) HideBanSuggestions(); };
        Controls.Add(lstBanSuggestions);

        var entry = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        entry.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        entry.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(60)));
        entry.Controls.Add(txtBan, 0, 0);
        entry.Controls.Add(addBan, 1, 0);

        lstBans = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, AccessibleName = "Ban priority" };
        var hint = WrappingNote("None on the enemy team? The game's suggested ban is used.");

        var layout = Rows((SizeType.Absolute, 32), (SizeType.Percent, 100), (SizeType.Absolute, 38), (SizeType.AutoSize, 0));
        layout.Controls.Add(entry, 0, 0);
        layout.Controls.Add(lstBans, 0, 1);
        layout.Controls.Add(ListButtons(lstBans, () => settings.BanNames), 0, 2);
        layout.Controls.Add(hint, 0, 3);
        return Group("Ban priority (enemy champions)", layout);
    }

    Control BuildOptionsGroup()
    {
        decimal min = (decimal)BotSettings.MinDelayLimit, max = (decimal)BotSettings.MaxDelayLimit;
        numMaxMatches = new NumericUpDown { Minimum = 0, Maximum = 999, Width = Px(70) };
        numMinDelay = new NumericUpDown { Minimum = min, Maximum = max, DecimalPlaces = 1, Increment = 0.5m, Width = Px(70) };
        numMaxDelay = new NumericUpDown { Minimum = min, Maximum = max, DecimalPlaces = 1, Increment = 0.5m, Width = Px(70) };
        numResultDelay = new NumericUpDown { Minimum = min, Maximum = max, DecimalPlaces = 1, Increment = 0.5m, Width = Px(70) };
        numMaxMatches.ValueChanged += (_, _) => UpdateSetting(() => settings.MaxMatches = (int)numMaxMatches.Value);
        numMinDelay.ValueChanged += (_, _) => OnDelayRangeChanged(minChanged: true);
        numMaxDelay.ValueChanged += (_, _) => OnDelayRangeChanged(minChanged: false);
        numResultDelay.ValueChanged += (_, _) => UpdateSetting(() => settings.ResultDelaySeconds = (double)numResultDelay.Value);
        tips.SetToolTip(numMinDelay, "Each pick, ban, leader choice and the pause before the next match waits a random time between min and max.");
        tips.SetToolTip(numMaxDelay, "Each pick, ban, leader choice and the pause before the next match waits a random time between min and max.");

        chkUseRefills = new CheckBox { Text = "Use Inbox refills when out of tokens", AutoSize = true };
        chkUseRefills.CheckedChanged += (_, _) => UpdateSetting(() => settings.UseOwnedRefills = chkUseRefills.Checked);
        tips.SetToolTip(chkUseRefills, "Uses Live Arena token refills you already own. Never buys refills with gems: with none left, the bot stops.");

        var refillNote = WrappingNote("Never buys with gems.");
        refillNote.Margin = new Padding(Px(20), 0, 3, Px(6));

        // As tall as its contents, inside a panel that scrolls when the window is too short to show them all.
        var table = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(80)));
        AddOption(table, "Max matches (0 = no limit)", numMaxMatches);
        AddOption(table, "Action delay, min (sec)", numMinDelay);
        AddOption(table, "Action delay, max (sec)", numMaxDelay);
        AddOption(table, "Result screen time (sec)", numResultDelay);
        AddFullRow(table, chkUseRefills);
        AddFullRow(table, refillNote);

        var scroller = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        scroller.Controls.Add(table);
        return Group("Options", scroller);
    }

    /// <summary>Grey note text that wraps to the width of its table column instead of running past it.</summary>
    static Label WrappingNote(string text) => new()
    {
        Text = text, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, ForeColor = Color.DimGray,
    };

    // ---------------------------------------------------------------- Small layout helpers

    static GroupBox Group(string title, Control content)
    {
        var group = new GroupBox { Text = title, Dock = DockStyle.Fill };
        group.Controls.Add(content);
        return group;
    }

    /// <summary>A one-column table with the given rows; Absolute heights are in 100%-scaling pixels.</summary>
    TableLayoutPanel Rows(params (SizeType Type, int Size)[] rows)
    {
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = rows.Length };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); // contents never widen the table past its space
        foreach (var (type, size) in rows)
            table.RowStyles.Add(new RowStyle(type, type == SizeType.Absolute ? Px(size) : size));
        return table;
    }

    static void AddOption(TableLayoutPanel table, string text, Control input)
    {
        int row = table.RowCount++;
        table.Controls.Add(new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
        table.Controls.Add(input, 1, row);
    }

    static void AddFullRow(TableLayoutPanel table, Control control)
    {
        int row = table.RowCount++;
        table.Controls.Add(control, 0, row);
        table.SetColumnSpan(control, 2);
    }

    Button ColoredButton(string text, Color color) => new()
    {
        Text = text, Width = Px(115), Height = Px(36), BackColor = color, ForeColor = Color.White, FlatStyle = FlatStyle.Flat,
    };

    /// <summary>Flat colored buttons don't look disabled on their own, so grey them out explicitly.</summary>
    static void SetButtonEnabled(Button button, bool enabled, Color color)
    {
        button.Enabled = enabled;
        button.BackColor = enabled ? color : Color.Gainsboro;
    }

    /// <summary>A list with its move/remove buttons, and optionally a second row of buttons below them.</summary>
    GroupBox OrderedListGroup<T>(string title, ListBox list, Func<List<T>> items, params Control[] extraButtons)
    {
        var layout = extraButtons.Length == 0
            ? Rows((SizeType.Percent, 100), (SizeType.Absolute, 38))
            : Rows((SizeType.Percent, 100), (SizeType.Absolute, 38), (SizeType.Absolute, 38));
        layout.Controls.Add(list, 0, 0);
        layout.Controls.Add(ListButtons(list, items), 0, 1);
        if (extraButtons.Length > 0)
        {
            var extra = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            extra.Controls.AddRange(extraButtons);
            layout.Controls.Add(extra, 0, 2);
        }
        return Group(title, layout);
    }

    Button DialogButton(string text, string tip, Action onClick)
    {
        var button = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(Px(80), Px(30)) };
        tips.SetToolTip(button, tip);
        button.Click += (_, _) => onClick();
        return button;
    }

    FlowLayoutPanel ListButtons<T>(ListBox list, Func<List<T>> items)
    {
        Button Make(string text, string tip, Action onClick)
        {
            var b = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(Px(36), Px(30)) };
            tips.SetToolTip(b, tip);
            b.Click += (_, _) => onClick();
            return b;
        }

        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        panel.Controls.Add(Make(Up, "Move up", () => MoveItem(list, items(), -1)));
        panel.Controls.Add(Make(Down, "Move down", () => MoveItem(list, items(), +1)));
        panel.Controls.Add(Make("Remove", "Remove the selected entry", () => RemoveItem(list, items())));
        panel.Controls.Add(Make("Clear", "Remove every entry", () => ClearItems(items())));
        return panel;
    }
}
