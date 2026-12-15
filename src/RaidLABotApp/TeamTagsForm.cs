using RaidLABot.Shared;

namespace RaidLABotApp;

/// <summary>
/// Edits the team tags: each tag's minimum, the player's own tags, and which tags each pick-order
/// champion has. Works on a copy; <see cref="ApplyTo"/> writes the result back when the player clicks OK.
/// </summary>
public sealed class TeamTagsForm : Form
{
    readonly List<TeamTag> tags;
    readonly List<string> champions;
    readonly Dictionary<string, HashSet<string>> championTags = new(StringComparer.OrdinalIgnoreCase);

    readonly TableLayoutPanel tblMinimums;
    readonly TextBox txtNewTag;
    readonly DataGridView grid;
    readonly ToolTip tips = new();

    /// <param name="championNames">The pick-order champions, in order, without duplicates.</param>
    public TeamTagsForm(BotSettings settings, IReadOnlyList<string> championNames)
    {
        tags = settings.Tags.Select(t => new TeamTag { Name = t.Name, Minimum = t.Minimum }).ToList();
        champions = championNames.ToList();
        foreach (var name in champions)
            championTags[name] = new HashSet<string>(settings.TagsOf(name), StringComparer.OrdinalIgnoreCase);

        Text = "Team tags and minimums";
        Font = new Font("Segoe UI", 9.5f);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        Size = new Size(Px(620), Px(680));
        MinimumSize = new Size(Px(480), Px(520));

        tblMinimums = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 3, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        tblMinimums.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        tblMinimums.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(70)));
        tblMinimums.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(80)));
        var minimumsScroller = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        minimumsScroller.Controls.Add(tblMinimums);

        txtNewTag = new TextBox { Dock = DockStyle.Fill, PlaceholderText = "New tag, e.g. Cleanser", AccessibleName = "New tag name" };
        txtNewTag.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddTag(); } };
        var addTag = new Button { Text = "Add tag", Dock = DockStyle.Fill };
        addTag.Click += (_, _) => AddTag();
        var newTagRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        newTagRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        newTagRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(90)));
        newTagRow.Controls.Add(txtNewTag, 0, 0);
        newTagRow.Controls.Add(addTag, 1, 0);

        var minimumsLayout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2 };
        minimumsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        minimumsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(34)));
        minimumsLayout.Controls.Add(minimumsScroller, 0, 0);
        minimumsLayout.Controls.Add(newTagRow, 0, 1);

        grid = new DataGridView
        {
            Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
            RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.CellSelect, MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = SystemColors.Window,
            AccessibleName = "Champion tags",
        };
        // Checkbox clicks only count once the cell leaves edit mode; commit right away so they apply immediately.
        grid.CurrentCellDirtyStateChanged += (_, _) => { if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        grid.CellValueChanged += OnGridCellChanged;
        var noChampions = new Label
        {
            Text = "Add champions to your pick order to tag them here.", Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.DimGray, Visible = champions.Count == 0,
        };

        var note = new Label
        {
            Text = "The bot follows your pick order, but picks a champion further down when the next one would leave " +
                   "the team short of a minimum. If a minimum can't be met any more, it gets as close as it can. " +
                   "The opponent's ban can still remove one of your champions after the draft.",
            Dock = DockStyle.Fill, ForeColor = Color.DimGray,
        };

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = Px(90), Height = Px(30) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = Px(90), Height = Px(30) };
        AcceptButton = ok;
        CancelButton = cancel;
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.AddRange(new Control[] { cancel, ok });

        var championsGroup = Group("Tags of your pick-order champions (a champion can have several)", grid);
        championsGroup.Controls.Add(noChampions);
        noChampions.BringToFront();

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4, Padding = new Padding(Px(10)) };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 42));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 58));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(64)));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(40)));
        root.Controls.Add(Group("Minimum champions per tag on your team of 5 (0 = no minimum)", minimumsLayout), 0, 0);
        root.Controls.Add(championsGroup, 0, 1);
        root.Controls.Add(note, 0, 2);
        root.Controls.Add(buttons, 0, 3);
        Controls.Add(root);

        FillMinimums();
        FillGrid();
        Shown += (_, _) => grid.ClearSelection(); // the grid highlights its first cell by default, which looks like a choice
    }

    /// <summary>Writes the edited tags back. Tags of champions not shown here are left as they were.</summary>
    public void ApplyTo(BotSettings settings)
    {
        settings.Tags = tags;
        foreach (var (champion, set) in championTags)
            settings.ChampionTags[champion] = tags.Select(t => t.Name).Where(set.Contains).ToList();
        settings.Normalize(); // also drops deleted tags from champions not shown here, and empty entries
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) tips.Dispose();
        base.Dispose(disposing);
    }

    int Px(int logical) => LogicalToDeviceUnits(logical);

    static GroupBox Group(string title, Control content)
    {
        var group = new GroupBox { Text = title, Dock = DockStyle.Fill };
        group.Controls.Add(content);
        return group;
    }

    // ---------------------------------------------------------------- Minimums and custom tags

    void FillMinimums()
    {
        tblMinimums.SuspendLayout();
        tblMinimums.Controls.Clear();
        tblMinimums.RowStyles.Clear();
        tblMinimums.RowCount = 0;
        foreach (var tag in tags)
        {
            int row = tblMinimums.RowCount++;
            var minimum = new NumericUpDown { Minimum = 0, Maximum = BotSettings.TeamSize, Value = tag.Minimum, Width = Px(60), AccessibleName = $"{tag.Name} minimum" };
            minimum.ValueChanged += (_, _) => tag.Minimum = (int)minimum.Value;
            tblMinimums.Controls.Add(new Label { Text = tag.Name, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
            tblMinimums.Controls.Add(minimum, 1, row);
            if (!BotSettings.IsBuiltInTag(tag.Name))
            {
                var remove = new Button { Text = "Remove", AutoSize = true };
                tips.SetToolTip(remove, $"Delete the {tag.Name} tag");
                remove.Click += (_, _) => RemoveTag(tag);
                tblMinimums.Controls.Add(remove, 2, row);
            }
        }
        tblMinimums.ResumeLayout();
    }

    void AddTag()
    {
        string name = txtNewTag.Text.Trim();
        if (name.Length == 0) return;
        if (tags.Any(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, $"There is already a tag called {name}.", Text);
            return;
        }
        tags.Add(new TeamTag { Name = name });
        txtNewTag.Clear();
        FillMinimums();
        FillGrid();
    }

    void RemoveTag(TeamTag tag)
    {
        tags.Remove(tag);
        foreach (var set in championTags.Values) set.Remove(tag.Name);
        FillMinimums();
        FillGrid();
    }

    // ---------------------------------------------------------------- Champion tags

    void FillGrid()
    {
        grid.CellValueChanged -= OnGridCellChanged; // filling isn't an edit
        grid.Columns.Clear();
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Champion", ReadOnly = true, FillWeight = 200, SortMode = DataGridViewColumnSortMode.NotSortable });
        foreach (var tag in tags)
            grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = tag.Name, Tag = tag.Name, FillWeight = 80, SortMode = DataGridViewColumnSortMode.NotSortable });

        foreach (var champion in champions)
        {
            var values = new object[] { champion }.Concat(tags.Select(t => (object)championTags[champion].Contains(t.Name))).ToArray();
            grid.Rows[grid.Rows.Add(values)].Tag = champion;
        }
        grid.CellValueChanged += OnGridCellChanged;
    }

    void OnGridCellChanged(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || grid.Columns[e.ColumnIndex].Tag is not string tag || grid.Rows[e.RowIndex].Tag is not string champion) return;
        var set = championTags[champion];
        if (grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value is true) set.Add(tag);
        else set.Remove(tag);
    }
}
