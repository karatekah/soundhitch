namespace SoundHitch;

internal enum ProfileAction { Switch, Create, Duplicate, Rename, Delete }

internal sealed class ProfilesPage : TabPage
{
    private readonly ListView list = new()
    {
        AccessibleName = "Routing profiles", View = View.Details, Dock = DockStyle.Fill,
        MultiSelect = false, FullRowSelect = true, HideSelection = false,
        HeaderStyle = ColumnHeaderStyle.Nonclickable, TabIndex = 0
    };
    private readonly Button use = new() { Text = "&Use profile" };
    private readonly Button create = new() { Text = "&New…" };
    private readonly Button duplicate = new() { Text = "D&uplicate…" };
    private readonly Button rename = new() { Text = "&Rename…" };
    private readonly Button delete = new() { Text = "&Delete…" };
    private string active = "";

    internal event Action<ProfileAction, string>? Requested;

    internal ProfilesPage(Font heading) : base("Profiles")
    {
        UseVisualStyleBackColor = true;
        AutoScroll = true;
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 4, Padding = new Padding(16)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var title = new Label { Text = "Routing profiles", Font = heading, AutoSize = true };
        var hint = new Label
        {
            Text = "Use a profile, then edit its rules in Displays, Apps or Overview.",
            AutoSize = true, Margin = new Padding(3, 3, 3, 12)
        };
        list.Columns.Add("Profile");
        list.Columns.Add("Displays", -2, HorizontalAlignment.Center);
        list.Columns.Add("Fixed apps", -2, HorizontalAlignment.Center);
        list.Columns.Add("Status");
        list.SelectedIndexChanged += (_, _) => UpdateButtons();
        VisibleChanged += (_, _) => UpdateButtons();
        list.ItemActivate += (_, _) => use.PerformClick();
        list.ClientSizeChanged += (_, _) => FitColumns();
        var buttons = new FlowLayoutPanel
        {
            AutoSize = true, Dock = DockStyle.Fill, TabIndex = 1, Margin = new Padding(0, 8, 0, 0)
        };
        void Add(Button button, ProfileAction action)
        {
            button.AutoSize = true;
            button.Padding = new Padding(6, 3, 6, 3);
            button.TabIndex = buttons.Controls.Count;
            button.Click += (_, _) => Requested?.Invoke(action, SelectedName ?? active);
            buttons.Controls.Add(button);
        }
        Add(use, ProfileAction.Switch);
        Add(create, ProfileAction.Create);
        Add(duplicate, ProfileAction.Duplicate);
        Add(rename, ProfileAction.Rename);
        Add(delete, ProfileAction.Delete);
        layout.Controls.Add(title, 0, 0);
        layout.Controls.Add(hint, 0, 1);
        layout.Controls.Add(list, 0, 2);
        layout.Controls.Add(buttons, 0, 3);
        Controls.Add(layout);
        void Fit()
        {
            bool compact = ClientSize.Height < LogicalToDeviceUnits(300);
            hint.Visible = !compact;
            layout.Padding = new Padding(compact ? 5 : ClientSize.Width < LogicalToDeviceUnits(600) ? 8 : 16);
            layout.MinimumSize = new Size(0, ClientSize.Height);
            list.MinimumSize = new Size(0, LogicalToDeviceUnits(compact ? 70 : 100));
            buttons.Margin = new Padding(0, compact ? 2 : 8, 0, 0);
            foreach (Control button in buttons.Controls)
                button.Padding = compact ? Padding.Empty : new Padding(6, 3, 6, 3);
            hint.MaximumSize = new Size(Math.Max(1, layout.ClientSize.Width - layout.Padding.Horizontal - 6), 0);
        }
        ClientSizeChanged += (_, _) => Fit();
        Fit();
        UpdateButtons();
    }

    private string? SelectedName => list.SelectedItems.Count == 1 ? list.SelectedItems[0].Text : null;

    private void FitColumns()
    {
        if (list.Columns.Count < 4) return;
        bool compact = list.ClientSize.Width < LogicalToDeviceUnits(510);
        int width = list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth;
        int displayWidth = LogicalToDeviceUnits(compact ? 62 : 110);
        int appsWidth = LogicalToDeviceUnits(compact ? 46 : 110);
        int statusWidth = LogicalToDeviceUnits(compact ? 55 : 70);
        list.Columns[0].Width = Math.Max(65, width - displayWidth - appsWidth - statusWidth);
        list.Columns[1].Width = displayWidth;
        list.Columns[2].Text = compact ? "Apps" : "Fixed apps";
        list.Columns[2].Width = appsWidth;
        list.Columns[3].Width = statusWidth;
    }

    private void UpdateButtons()
    {
        string? name = SelectedName;
        use.Enabled = name is not null && name != active;
        duplicate.Enabled = rename.Enabled = name is not null;
        delete.Enabled = name is not null && list.Items.Count > 1;
    }

    internal void ShowProfiles(ProfileStore store, string? select = null)
    {
        active = store.Active.Name;
        select ??= active;
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var profile in store.Profiles)
        {
            var row = new ListViewItem(new[] { profile.Name, profile.Assignments.Count.ToString(),
                profile.Exceptions.Count.ToString(), profile.Name == active ? "Active" : "" });
            list.Items.Add(row);
            if (profile.Name == select) row.Selected = row.Focused = true;
        }
        list.EndUpdate();
        if (list.SelectedItems.Count > 0) list.SelectedItems[0].EnsureVisible();
        FitColumns();
        UpdateButtons();
    }
}
