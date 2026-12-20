using System.Diagnostics;
using RaidLABot.Shared;

namespace RaidLABotApp;

/// <summary>
/// Shows the match history the bot keeps (<see cref="MatchHistory"/>): totals, how each of your champions
/// does, how you do against the opponents' champions, and every match. Columns sort by clicking their header.
/// </summary>
public sealed class MatchHistoryForm : Form
{
    static readonly Color WinColor = Color.FromArgb(30, 130, 50), LossColor = Color.FromArgb(190, 45, 45);

    readonly string path;
    readonly Label lblTotal, lblToday, lblEmpty;
    readonly DataGridView gridYours, gridOpponents, gridMatches;
    readonly Button btnOpenFile;
    readonly TabControl tabs;

    public MatchHistoryForm(string path)
    {
        this.path = path;
        Text = "Match history";
        Font = new Font("Segoe UI", 9.5f);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        Size = new Size(Px(900), Px(640));
        MinimumSize = new Size(Px(640), Px(440));

        lblTotal = new Label { AutoSize = true, Font = new Font(Font, FontStyle.Bold) };
        lblToday = new Label { AutoSize = true, Margin = new Padding(3, Px(2), 3, Px(6)) };
        var summary = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
        summary.Controls.AddRange(new Control[] { lblTotal, lblToday });

        gridYours = Grid("Your champions");
        AddTextColumn(gridYours, "Champion", 200);
        AddNumberColumns(gridYours, "Played", "Wins", "Losses");
        AddRateColumn(gridYours, "Win rate");
        AddNumberColumns(gridYours, "Banned by opponent");

        gridOpponents = Grid("Opponents' champions");
        AddTextColumn(gridOpponents, "Champion", 200);
        AddNumberColumns(gridOpponents, "Faced", "Your wins", "Your losses");
        AddRateColumn(gridOpponents, "Your win rate");
        AddNumberColumns(gridOpponents, "You banned it");

        gridMatches = Grid("Matches");
        gridMatches.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Time", FillWeight = 110, ValueType = typeof(DateTime),
            DefaultCellStyle = { Format = "MMM d, HH:mm" },
        });
        AddTextColumn(gridMatches, "Result", 70);
        AddTextColumn(gridMatches, "Your team", 260);
        AddTextColumn(gridMatches, "Opponent's team", 260);
        AddTextColumn(gridMatches, "You banned", 110);
        AddTextColumn(gridMatches, "Opponent banned", 110);

        tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(Page("Your champions", gridYours));
        tabs.TabPages.Add(Page("Opponents", gridOpponents));
        tabs.TabPages.Add(Page("Matches", gridMatches));

        lblEmpty = new Label
        {
            Text = "No matches yet. After each Live Arena match the bot adds it here.",
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.DimGray,
        };
        var content = new Panel { Dock = DockStyle.Fill };
        content.Controls.Add(tabs);
        content.Controls.Add(lblEmpty);

        var note = new Label
        {
            Text = "A champion banned by the opponent sat the match out, so it counts as banned, not played.",
            AutoSize = true, ForeColor = Color.DimGray, Anchor = AnchorStyles.Left,
        };
        var refresh = new Button { Text = "Refresh", AutoSize = true, MinimumSize = new Size(Px(90), Px(30)) };
        refresh.Click += (_, _) => LoadMatches();
        btnOpenFile = new Button { Text = "Open in Excel", AutoSize = true, MinimumSize = new Size(Px(110), Px(30)) };
        btnOpenFile.Click += (_, _) => OpenFile();
        var close = new Button { Text = "Close", DialogResult = DialogResult.Cancel, MinimumSize = new Size(Px(90), Px(30)), AutoSize = true };
        CancelButton = close;
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Anchor = AnchorStyles.Right };
        buttons.Controls.AddRange(new Control[] { close, btnOpenFile, refresh });
        var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(note, 0, 0);
        bottom.Controls.Add(buttons, 1, 0);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, Padding = new Padding(Px(10)) };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(42)));
        root.Controls.Add(summary, 0, 0);
        root.Controls.Add(content, 0, 1);
        root.Controls.Add(bottom, 0, 2);
        Controls.Add(root);

        LoadMatches();
    }

    int Px(int logical) => LogicalToDeviceUnits(logical);

    // ---------------------------------------------------------------- Data

    void LoadMatches()
    {
        List<MatchRecord> matches;
        try { matches = MatchHistory.Read(path); }
        catch (IOException e)
        {
            MessageBox.Show(this, $"The match history couldn't be read: {e.Message}", Text);
            return;
        }

        var total = MatchStats.Total(matches);
        var today = MatchStats.Total(matches.Where(m => m.Time.Date == DateTime.Today));
        lblTotal.Text = $"All matches: {Describe(total)}";
        lblToday.Text = $"Today: {Describe(today)}";
        tabs.Visible = matches.Count > 0;
        lblEmpty.Visible = !tabs.Visible;
        btnOpenFile.Enabled = File.Exists(path);

        FillChampions(gridYours, MatchStats.YourChampions(matches));
        FillChampions(gridOpponents, MatchStats.Opponents(matches));
        FillMatches(matches);
    }

    static string Describe(WinLoss record) => record.Played == 0
        ? "no matches"
        : $"{record.Played} played, {record.Wins} won, {record.Losses} lost ({record.WinRate:0%} won)";

    static void FillChampions(DataGridView grid, List<ChampionStats> champions)
    {
        grid.Rows.Clear();
        foreach (var c in champions)
            grid.Rows.Add(c.Name, c.Results.Played, c.Results.Wins, c.Results.Losses, c.Results.WinRate, c.Banned);
        grid.ClearSelection();
    }

    void FillMatches(List<MatchRecord> matches)
    {
        gridMatches.Rows.Clear();
        foreach (var m in Enumerable.Reverse(matches)) // newest first
        {
            int row = gridMatches.Rows.Add(m.Time, m.Result == MatchResult.Victory ? "Win" : "Loss",
                                           string.Join(", ", m.Team), string.Join(", ", m.Opponents), m.YouBanned, m.OpponentBanned);
            gridMatches.Rows[row].Cells[1].Style.ForeColor = m.Result == MatchResult.Victory ? WinColor : LossColor;
        }
        gridMatches.ClearSelection();
    }

    void OpenFile()
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            MessageBox.Show(this, $"The match history couldn't be opened: {e.Message}\n\nIt's saved at {path}", Text);
        }
    }

    // ---------------------------------------------------------------- Grid building

    static DataGridView Grid(string name)
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = SystemColors.Window,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize, // long headers wrap instead of being cut off
            AccessibleName = name,
        };
        // A grid highlights its first row when it's shown, which reads as if that row were special.
        grid.VisibleChanged += (_, _) => grid.ClearSelection();
        return grid;
    }

    static void AddTextColumn(DataGridView grid, string header, int weight) =>
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = header, FillWeight = weight, ValueType = typeof(string) });

    static void AddNumberColumns(DataGridView grid, params string[] headers)
    {
        foreach (var header in headers)
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = header, FillWeight = 80, ValueType = typeof(int),
                DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleRight },
            });
    }

    /// <summary>A win-rate column: a share from 0 to 1 shown as a percentage, "-" before any match.</summary>
    static void AddRateColumn(DataGridView grid, string header) =>
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = header, FillWeight = 80, ValueType = typeof(double),
            DefaultCellStyle = { Format = "0%", NullValue = "-", Alignment = DataGridViewContentAlignment.MiddleRight },
        });

    static TabPage Page(string title, Control content)
    {
        var page = new TabPage(title);
        page.Controls.Add(content);
        return page;
    }
}
