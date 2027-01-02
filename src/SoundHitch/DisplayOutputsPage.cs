using System.Windows.Forms.Automation;

namespace SoundHitch;

internal sealed class DisplayOutputsPage : TabPage
{
    private const string RefreshError = "Could not list audio outputs. Select Identify displays to try again.";
    private readonly Dictionary<string, string?> saved;
    private readonly Action<Dictionary<string, string?>> applyAssignments;
    private readonly List<(DesktopDisplay Display, ComboBox Control)> choices = [];
    private readonly TableLayoutPanel fields = new() { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1 };
    private readonly Label feedback = new() { AutoSize = true, LiveSetting = AutomationLiveSetting.Polite };
    private readonly Button save = new() { Text = "&Save display outputs", AutoSize = true, Enabled = false, TabIndex = 1 };
    private readonly List<DisplayIdentifier> identifiers = [];
    private readonly System.Windows.Forms.Timer hideTimer = new() { Interval = 4000 };
    private IReadOnlyList<AudioEndpoint> displayedOutputs = [];

    internal DisplayOutputsPage(Dictionary<string, string?> assignments, Action<Dictionary<string, string?>> applyAssignments)
        : base("Displays")
    {
        saved = new Dictionary<string, string?>(assignments, StringComparer.OrdinalIgnoreCase);
        this.applyAssignments = applyAssignments;
        UseVisualStyleBackColor = true;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(20)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);

        var instructions = new Label
        {
            Text = "Select an audio output for each display you want to control.",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(3, 0, 3, 14)
        };
        layout.Controls.Add(instructions, 0, 0);
        layout.SizeChanged += (_, _) =>
        {
            var maxSize = new Size(Math.Max(1, layout.ClientSize.Width - layout.Padding.Horizontal - 6), 0);
            instructions.MaximumSize = feedback.MaximumSize = maxSize;
        };

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, TabIndex = 0 };
        layout.Controls.Add(scroll, 0, 1);
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        scroll.Controls.Add(fields);

        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            WrapContents = false,
            Margin = new Padding(0, 8, 0, 0),
            TabIndex = 1
        };
        var identify = new Button
        {
            Text = "&Identify displays",
            AutoSize = true,
            TabIndex = 0,
            AccessibleDescription = "Show each display's number on its screen for four seconds."
        };
        identify.Click += (_, _) =>
        {
            identify.Select();
            IdentifyDisplays();
        };
        hideTimer.Tick += (_, _) => HideIdentifiers();
        save.Click += (_, _) => Save();
        buttons.Controls.AddRange([identify, save]);
        layout.Controls.Add(buttons, 0, 2);
        layout.Controls.Add(feedback, 0, 3);
    }

    internal bool ConfirmProfileChange(RoutingProfile current, bool deleting, bool restarting = false)
    {
        RememberChoices();
        if (saved.Count == current.Assignments.Count && saved.All(pair =>
            current.Assignments.TryGetValue(pair.Key, out var id) && id == pair.Value))
            return true;

        if (deleting)
            return MessageBox.Show(FindForm(), $"Discard unsaved display changes and delete “{current.Name}”?",
                "Unsaved display outputs", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        var action = restarting ? "restarting SoundHitch" : "switching profiles";
        var choice = MessageBox.Show(FindForm(),
            $"Save your display changes to “{current.Name}” before {action}? Choose No to discard them.",
            "Unsaved display outputs", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
        return choice == DialogResult.No || (choice == DialogResult.Yes && Save());
    }

    internal void LoadProfile(RoutingProfile profile)
    {
        HideIdentifiers();
        saved.Clear();
        foreach (var pair in profile.Assignments) saved.Add(pair.Key, pair.Value);
        ClearChoices();
        save.Enabled = false;
        feedback.Text = "";
        if (Visible) RefreshDisplays();
    }

    private void ClearChoices()
    {
        foreach (Control control in fields.Controls.Cast<Control>().ToArray())
            control.Dispose();
        choices.Clear();
        displayedOutputs = [];
    }

    internal bool RefreshDisplays()
    {
        var displays = DisplayCatalog.GetDisplays();
        IReadOnlyList<AudioEndpoint> outputs;
        try
        {
            outputs = CoreAudio.ListOutputs();
        }
        catch (Exception error) when (CoreAudio.IsDeviceError(error))
        {
            feedback.Text = RefreshError;
            return false;
        }

        if (feedback.Text == RefreshError)
        {
            feedback.Text = "";
        }
        if (!displays.SequenceEqual(choices.Select(choice => choice.Display)) || !outputs.SequenceEqual(displayedOutputs))
        {
            RememberChoices();
            fields.SuspendLayout();
            ClearChoices();
            foreach (var display in displays)
            {
                AddDisplay(display, outputs);
            }
            fields.ResumeLayout(true);
            displayedOutputs = outputs;
        }

        save.Enabled = choices.Count > 0;
        return true;
    }

    private void IdentifyDisplays()
    {
        HideIdentifiers();
        if (!RefreshDisplays() || FindForm() is not { } owner)
        {
            return;
        }

        foreach (var (display, _) in choices)
        {
            var identifier = new DisplayIdentifier(display);
            identifiers.Add(identifier);
            identifier.ShowOnDisplay(owner);
        }
        hideTimer.Start();
    }

    private void HideIdentifiers()
    {
        hideTimer.Stop();
        foreach (var identifier in identifiers)
        {
            identifier.Dispose();
        }
        identifiers.Clear();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            HideIdentifiers();
            hideTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    private void AddDisplay(DesktopDisplay display, IReadOnlyList<AudioEndpoint> outputs)
    {
        int index = choices.Count;
        var label = new Label
        {
            Text = display.Primary ? $"Display {display.Number} (primary)" : $"Display {display.Number}",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            TabIndex = index * 2
        };
        var selection = new ComboBox
        {
            AccessibleName = $"Audio output for {label.Text}",
            DropDownStyle = ComboBoxStyle.DropDownList,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(3, 3, 3, 14),
            TabIndex = index * 2 + 1
        };
        bool hasAssignment = saved.TryGetValue(display.Key, out string? endpointId);
        selection.SelectionChangeCommitted += (_, _) => feedback.Text = "Save to apply your display outputs.";
        OutputChoice.Populate(selection, outputs, "No assignment", hasAssignment, endpointId);

        fields.Controls.Add(label, 0, index * 2);
        fields.Controls.Add(selection, 0, index * 2 + 1);
        choices.Add((display, selection));
    }

    private void RememberChoices()
    {
        foreach (var (display, control) in choices)
        {
            var choice = (OutputChoice)control.SelectedItem!;
            if (choice.Assigned)
            {
                saved[display.Key] = choice.EndpointId;
            }
            else
            {
                saved.Remove(display.Key);
            }
        }
    }

    private bool Save()
    {
        RememberChoices();
        try
        {
            applyAssignments(new Dictionary<string, string?>(saved, saved.Comparer));
            feedback.Text = "Display outputs saved.";
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(FindForm(), $"Could not save the display outputs. {error.Message} Select Save display outputs to retry.", "SoundHitch",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

}
