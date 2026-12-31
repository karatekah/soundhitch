namespace SoundHitch;

internal sealed class ProfileNameForm : Form
{
    private readonly ComboBox name = new()
    {
        AccessibleName = "Profile name", MaxLength = ProfileStore.MaxNameLength,
        Dock = DockStyle.Top, TabIndex = 0
    };

    internal string ProfileName => name.Text.Trim();

    internal ProfileNameForm(ProfileStore store, ProfileAction action, string source)
    {
        Text = action switch
        {
            ProfileAction.Create => "New profile",
            ProfileAction.Duplicate => "Duplicate profile",
            _ => "Rename profile"
        };
        Icon = AppIcons.Application;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(16) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 380));
        layout.Controls.Add(new Label { Text = "Profile &name", AutoSize = true });
        layout.Controls.Add(name);
        var help = new Label { AutoSize = true, MaximumSize = new Size(370, 0), UseMnemonic = false };
        layout.Controls.Add(help);
        var accept = new Button { Text = action == ProfileAction.Rename ? "&Rename" : "&Create and use", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(0, 14, 0, 0) };
        buttons.Controls.AddRange([accept, cancel]);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        AcceptButton = accept;
        CancelButton = cancel;
        bool Taken(string value) => store.Profiles.Any(profile =>
            (action != ProfileAction.Rename || profile.Name != source) &&
            string.Equals(profile.Name, value, StringComparison.OrdinalIgnoreCase));
        foreach (string suggestion in new[] { "Work", "Gaming", "Multimedia" })
            if (!Taken(suggestion)) name.Items.Add(suggestion);

        string hint = action switch
        {
            ProfileAction.Create => "Start with no rules. Routing pauses until you set up the new profile and start routing.",
            ProfileAction.Duplicate => $"Copy display and app rules from “{source}”.",
            _ => "Renaming a profile keeps its rules."
        };
        void ValidateName()
        {
            bool duplicate = Taken(ProfileName);
            help.Text = duplicate ? "A profile with this name already exists." : hint;
            accept.Enabled = !duplicate && ProfileName.Length > 0 && !ProfileName.Any(char.IsControl)
                && (action != ProfileAction.Rename || ProfileName != source);
        }
        name.TextChanged += (_, _) => ValidateName();
        if (action == ProfileAction.Rename) name.Text = source;
        accept.Click += (_, _) => DialogResult = DialogResult.OK;
        Shown += (_, _) => { name.Select(); name.SelectAll(); };
        ValidateName();
    }
}
