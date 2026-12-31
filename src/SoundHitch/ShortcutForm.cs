using System.Windows.Forms.Automation;

namespace SoundHitch;

internal sealed class ShortcutForm : Form
{
    private readonly CheckBox enabled = new() { Text = "&Enable global shortcuts", AutoSize = true };
    private readonly Dictionary<ShortcutAction, (ComboBox Modifiers, ComboBox Key)> rows = new();
    private readonly Label message = new()
    {
        AutoSize = true, UseMnemonic = false, LiveSetting = AutomationLiveSetting.Polite,
        Margin = new Padding(3, 10, 3, 12), MaximumSize = new Size(490, 0)
    };

    internal ShortcutForm(ShortcutManager manager)
    {
        Text = "Global shortcuts";
        Icon = AppIcons.Application;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, Padding = new Padding(16) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 194));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 184));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
        layout.Controls.Add(enabled, 0, 0);
        layout.SetColumnSpan(enabled, 3);
        var hint = new Label
        {
            Text = "Shortcuts work in other apps while SoundHitch is running.",
            AutoSize = true, Margin = new Padding(3, 3, 3, 16)
        };
        layout.Controls.Add(hint, 0, 1);
        layout.SetColumnSpan(hint, 3);
        layout.Controls.Add(new Label { Text = "Action", AutoSize = true }, 0, 2);
        layout.Controls.Add(new Label { Text = "Modifiers", AutoSize = true }, 1, 2);
        layout.Controls.Add(new Label { Text = "Key", AutoSize = true }, 2, 2);
        int index = 3;
        foreach (var action in Enum.GetValues<ShortcutAction>())
        {
            string label = ShortcutSettings.Label(action);
            var modifiers = Picker($"{label} modifiers", ShortcutSettings.Modifiers.Select(ShortcutSettings.Format));
            var key = Picker($"{label} key", ShortcutSettings.MainKeys.Select(ShortcutSettings.Format).Prepend("Off"));
            rows.Add(action, (modifiers, key));
            layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, index);
            layout.Controls.Add(modifiers, 1, index);
            layout.Controls.Add(key, 2, index++);
            key.SelectedIndexChanged += (_, _) => modifiers.Enabled = enabled.Checked && key.SelectedIndex > 0;
            key.SelectionChangeCommitted += (_, _) => Feedback(null);
            modifiers.SelectionChangeCommitted += (_, _) => Feedback(null);
        }
        layout.Controls.Add(message, 0, index++);
        layout.SetColumnSpan(message, 3);
        var defaults = new Button { Text = "&Reset keys", AutoSize = true, Anchor = AnchorStyles.Left };
        var save = new Button { Text = "&Save", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
        buttons.Controls.AddRange([save, cancel]);
        layout.Controls.Add(defaults, 0, index);
        layout.Controls.Add(buttons, 1, index);
        layout.SetColumnSpan(buttons, 2);
        Controls.Add(layout);
        AcceptButton = save;
        CancelButton = cancel;

        defaults.Click += (_, _) => { LoadKeys(ShortcutSettings.Defaults); Feedback(null); };
        save.Click += (_, _) =>
        {
            if (manager.Save(ReadSettings()) is { } error) Feedback(error);
            else DialogResult = DialogResult.OK;
        };
        enabled.CheckedChanged += (_, _) => Feedback(enabled.Checked && rows.Values.All(row => row.Key.SelectedIndex >= 0)
            ? ReadSettings().Validate() : null);
        enabled.Checked = manager.Settings.Enabled;
        LoadKeys(manager.Settings);
        Feedback(manager.Warning);
    }

    private static ComboBox Picker(string name, IEnumerable<string> items)
    {
        var picker = new ComboBox
        {
            AccessibleName = name, DropDownStyle = ComboBoxStyle.DropDownList,
            Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(3, 5, 3, 5)
        };
        picker.Items.AddRange(items.ToArray());
        return picker;
    }

    private void LoadKeys(ShortcutSettings settings)
    {
        foreach (var (action, row) in rows)
        {
            Keys keys = settings.Bindings.GetValueOrDefault(action);
            row.Modifiers.SelectedIndex = Math.Max(0, Array.IndexOf(ShortcutSettings.Modifiers, keys & Keys.Modifiers));
            row.Key.SelectedIndex = Array.IndexOf(ShortcutSettings.MainKeys, keys & Keys.KeyCode) + 1;
        }
    }

    private ShortcutSettings ReadSettings()
    {
        var bindings = new Dictionary<ShortcutAction, Keys>();
        foreach (var (action, row) in rows)
        {
            if (row.Key.SelectedIndex > 0)
                bindings[action] = ShortcutSettings.Modifiers[row.Modifiers.SelectedIndex] |
                    ShortcutSettings.MainKeys[row.Key.SelectedIndex - 1];
        }
        return new ShortcutSettings(enabled.Checked, bindings);
    }

    private void Feedback(string? error)
    {
        foreach (var row in rows.Values)
        {
            row.Key.Enabled = enabled.Checked;
            row.Modifiers.Enabled = enabled.Checked && row.Key.SelectedIndex > 0;
        }
        message.ForeColor = error != null && !SystemInformation.HighContrast
            ? Color.FromArgb(160, 55, 18) : SystemColors.ControlText;
        message.Text = error ?? (enabled.Checked ? "Choose Off in the Key column to disable one action."
            : "Shortcuts are off. Your key choices will be kept.");
    }
}
