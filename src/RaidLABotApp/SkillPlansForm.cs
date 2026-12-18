using RaidLABot.Shared;

namespace RaidLABotApp;

/// <summary>
/// Edits skill plans for the pick-order champions: a priority per skill (per form for Mythicals) and an
/// opener. Works on a copy; <see cref="ApplyTo"/> writes the result back when the player clicks OK.
/// </summary>
public sealed class SkillPlansForm : Form
{
    /// <summary>A pick-order champion and the skills the plugin exported for it.</summary>
    public sealed record Champion(string Name, List<SkillForm> Forms);

    static readonly (SkillPriority Value, string Text)[] Choices =
    {
        (SkillPriority.AiDecides, "AI decides"), (SkillPriority.First, "1st"), (SkillPriority.Second, "2nd"),
        (SkillPriority.Third, "3rd"), (SkillPriority.Fourth, "4th"), (SkillPriority.DontUse, "Don't use"),
    };

    readonly List<Champion> champions;
    readonly Dictionary<string, SkillPlan> plans = new(StringComparer.OrdinalIgnoreCase);
    readonly ListBox lstChampions;
    readonly Panel pnlEditor;
    bool filling; // true while controls are being filled, so they don't write back

    // The selected champion's controls, kept so they can show the plan again after each change.
    ComboBox? openerBox;
    readonly List<(ComboBox Box, int Form, int Slot, List<(SkillPriority Value, string Text)> Choices)> priorityBoxes = new();

    public SkillPlansForm(BotSettings settings, IReadOnlyList<Champion> pickOrder)
    {
        champions = pickOrder.ToList();
        foreach (var champion in champions)
            if (settings.SkillPlanOf(champion.Name) is { } plan) plans[champion.Name] = Copy(plan);

        Text = "Skill plans";
        Font = new Font("Segoe UI", 9.5f);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        Size = new Size(Px(760), Px(620));
        MinimumSize = new Size(Px(640), Px(500));

        lstChampions = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, AccessibleName = "Champions" };
        lstChampions.SelectedIndexChanged += (_, _) => FillEditor();
        pnlEditor = new Panel { Dock = DockStyle.Fill, AutoScroll = true };

        var note = new Label
        {
            Text = "In battles where a champion has a plan, the bot plays your turns by tapping skills and targets " +
                   "like you would. Each turn it uses the opener (first turn only), else the highest-ranked skill " +
                   "that's ready, else the game's AI picks among \"AI decides\" skills. The AI always picks the target. " +
                   "The A1 can't be \"Don't use\", so there's always a move.",
            Dock = DockStyle.Fill, ForeColor = Color.DimGray,
        };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = Px(90), Height = Px(30) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = Px(90), Height = Px(30) };
        AcceptButton = ok;
        CancelButton = cancel;
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.AddRange(new Control[] { cancel, ok });

        var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(220)));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        columns.Controls.Add(Group("Pick-order champions", lstChampions), 0, 0);
        columns.Controls.Add(Group("Skills", pnlEditor), 1, 0);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, Padding = new Padding(Px(10)) };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(64)));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(40)));
        root.Controls.Add(columns, 0, 0);
        root.Controls.Add(note, 0, 1);
        root.Controls.Add(buttons, 0, 2);
        Controls.Add(root);

        FillChampionList();
        if (champions.Count > 0) lstChampions.SelectedIndex = 0;
        else FillEditor();
    }

    /// <summary>Writes the edited plans back. Plans of champions not shown here are left as they were.</summary>
    public void ApplyTo(BotSettings settings)
    {
        foreach (var champion in champions)
        {
            if (plans.TryGetValue(champion.Name, out var plan)) settings.SkillPlans[champion.Name] = plan;
            else settings.SkillPlans.Remove(champion.Name);
        }
        settings.Normalize(); // drops plans that change nothing
    }

    int Px(int logical) => LogicalToDeviceUnits(logical);

    static GroupBox Group(string title, Control content)
    {
        var group = new GroupBox { Text = title, Dock = DockStyle.Fill };
        group.Controls.Add(content);
        return group;
    }

    static SkillPlan Copy(SkillPlan plan) => new() { Opener = plan.Opener, Forms = plan.Forms.Select(f => f.ToList()).ToList() };

    bool HasPlan(string name) => plans.TryGetValue(name, out var plan) && !plan.IsEmpty;

    void FillChampionList()
    {
        int selected = lstChampions.SelectedIndex;
        lstChampions.BeginUpdate();
        lstChampions.Items.Clear();
        foreach (var champion in champions)
            lstChampions.Items.Add(HasPlan(champion.Name) ? $"{champion.Name}  (plan)" : champion.Name);
        if (selected >= 0 && selected < lstChampions.Items.Count) lstChampions.SelectedIndex = selected;
        lstChampions.EndUpdate();
    }

    // ---------------------------------------------------------------- Editor for one champion

    Champion? Selected => lstChampions.SelectedIndex >= 0 ? champions[lstChampions.SelectedIndex] : null;

    void FillEditor()
    {
        filling = true;
        pnlEditor.SuspendLayout();
        pnlEditor.Controls.Clear();
        openerBox = null;
        priorityBoxes.Clear();
        var table = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(120)));
        pnlEditor.Controls.Add(table);

        var champion = Selected;
        if (champion == null)
            AddNote(table, "Add champions to your pick order to give them skill plans.");
        else if (champion.Forms.Count == 0 || champion.Forms.All(f => f.Skills.Count == 0))
            AddNote(table, "This champion's skills haven't been loaded yet. Start Raid with this version of the bot, " +
                           "then press \"Refresh roster\".");
        else
            FillChampion(table, champion);

        pnlEditor.ResumeLayout();
        filling = false;
    }

    void FillChampion(TableLayoutPanel table, Champion champion)
    {
        bool mythical = champion.Forms.Count > 1;

        // Opener: a skill of the starting form, used as the champion's first move.
        var opener = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, AccessibleName = "Opener" };
        opener.Items.Add("(none)");
        foreach (var (skill, i) in champion.Forms[0].Skills.Select((s, i) => (s, i))) opener.Items.Add(SkillLabel(skill, i));
        opener.SelectedIndexChanged += (_, _) => Edit(champion, p => p.Opener = opener.SelectedIndex > 0 ? opener.SelectedIndex - 1 : null);
        openerBox = opener;
        AddHeading(table, "First move (opener)" + (mythical ? ", from Form 1" : ""));
        AddFullRow(table, opener);

        for (int f = 0; f < champion.Forms.Count; f++)
        {
            AddHeading(table, mythical ? $"Form {f + 1}" : "Skill priorities");
            var skills = champion.Forms[f].Skills;
            for (int slot = 0; slot < skills.Count; slot++)
            {
                int form = f, s = slot;
                var choices = Choices.Where(c => IsChoiceAllowed(c.Value, s, skills.Count)).ToList();
                var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = Px(110), AccessibleName = $"{SkillLabel(skills[s], s)} priority" };
                foreach (var c in choices) box.Items.Add(c.Text);
                box.SelectedIndexChanged += (_, _) => Edit(champion, p => SetPriority(p, champion, form, s, choices[box.SelectedIndex].Value));
                priorityBoxes.Add((box, form, s, choices));
                table.Controls.Add(new Label { Text = SkillLabel(skills[s], s), AutoSize = true, Anchor = AnchorStyles.Left }, 0, table.RowCount);
                table.Controls.Add(box, 1, table.RowCount++);
            }
        }

        var reset = new Button { Text = "Clear this champion's plan", AutoSize = true, Margin = new Padding(3, Px(12), 3, 3) };
        reset.Click += (_, _) => { plans.Remove(champion.Name); FillChampionList(); ShowPlan(champion); };
        AddFullRow(table, reset);
        ShowPlan(champion);
    }

    /// <summary>Sets the selected champion's controls to its plan (without counting as edits).</summary>
    void ShowPlan(Champion champion)
    {
        var plan = plans.TryGetValue(champion.Name, out var existing) ? existing : new SkillPlan();
        bool wasFilling = filling;
        filling = true;
        if (openerBox != null)
            openerBox.SelectedIndex = plan.Opener is int o && o + 1 < openerBox.Items.Count ? o + 1 : 0;
        foreach (var (box, form, slot, choices) in priorityBoxes)
            box.SelectedIndex = Math.Max(0, choices.FindIndex(c => c.Value == plan.PriorityOf(form, slot)));
        filling = wasFilling;
    }

    /// <summary>The A1 can never be "Don't use"; ranks go no higher than the form has skills.</summary>
    static bool IsChoiceAllowed(SkillPriority choice, int slot, int skillCount) => choice switch
    {
        SkillPriority.DontUse => slot > 0,
        SkillPriority.AiDecides => true,
        _ => (int)choice <= skillCount,
    };

    static string SkillLabel(SkillInfo skill, int slot) =>
        $"A{slot + 1}  {skill.Name}" + (skill.Cooldown > 0 ? $"  (cooldown {skill.Cooldown})" : "");

    static void SetPriority(SkillPlan plan, Champion champion, int form, int slot, SkillPriority value)
    {
        while (plan.Forms.Count <= form) plan.Forms.Add(new List<SkillPriority>());
        var priorities = plan.Forms[form];
        while (priorities.Count < champion.Forms[form].Skills.Count) priorities.Add(SkillPriority.AiDecides);
        priorities[slot] = value;
        if (value == SkillPriority.DontUse && form == 0 && plan.Opener == slot) plan.Opener = null; // a skill not to use can't open
    }

    /// <summary>Applies a change to the selected champion's plan, then refreshes what depends on it.</summary>
    void Edit(Champion champion, Action<SkillPlan> change)
    {
        if (filling) return;
        if (!plans.TryGetValue(champion.Name, out var plan)) plans[champion.Name] = plan = new SkillPlan();
        change(plan);
        plan.Normalize(); // e.g. picking a "Don't use" skill as the opener makes it usable again
        if (plan.IsEmpty) plans.Remove(champion.Name);
        FillChampionList();
        ShowPlan(champion); // shows any such follow-on change
    }

    static void AddHeading(TableLayoutPanel table, string text)
    {
        var label = new Label { Text = text, AutoSize = true, Font = new Font(table.Font, FontStyle.Bold), Margin = new Padding(3, 10, 3, 3) };
        AddFullRow(table, label);
    }

    static void AddNote(TableLayoutPanel table, string text) =>
        AddFullRow(table, new Label { Text = text, AutoSize = true, ForeColor = Color.DimGray, MaximumSize = new Size(table.LogicalToDeviceUnits(420), 0), Margin = new Padding(3, 10, 3, 3) });

    static void AddFullRow(TableLayoutPanel table, Control control)
    {
        int row = table.RowCount++;
        table.Controls.Add(control, 0, row);
        table.SetColumnSpan(control, 2);
    }
}
