using System.Windows.Forms.Automation;

namespace SoundHitch;

internal sealed class MainWindow : Form
{
    private readonly TabControl tabs = new() { AccessibleName = "SoundHitch sections", Dock = DockStyle.Fill };
    private readonly DisplayOutputsPage displays;
    private readonly Font headingFont;
    private readonly Label status;
    private readonly Label explanation;
    private readonly Label routingNotice;
    private readonly Label sharedAudioNotice;
    private readonly Button routingAction = new() { AutoSize = true };
    private readonly Button chooseWindow = new() { Text = "&Choose a window to follow…", AutoSize = true };
    private bool canStart;

    internal MainWindow(DisplayOutputsPage displays, Action toggleRouting, Action openFollowWindow, Action openFixedOutputs)
    {
        this.displays = displays;
        Text = "SoundHitch";
        Icon = AppIcons.Application;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(588, 385);
        MinimumSize = new Size(428, 310);
        headingFont = new Font(Font.FontFamily, 14, FontStyle.Bold);

        TabPage overview = new("Overview") { AutoScroll = true, UseVisualStyleBackColor = true };
        var overviewLayout = CreateLayout(overview);
        status = AddText(overviewLayout, "", 8, headingFont);
        status.LiveSetting = AutomationLiveSetting.Polite;
        explanation = AddText(overviewLayout, "", 14);
        AddButton(overviewLayout, routingAction);
        routingNotice = AddText(overviewLayout, "", 14);
        routingNotice.LiveSetting = AutomationLiveSetting.Polite;
        sharedAudioNotice = AddText(overviewLayout, "", 8);
        sharedAudioNotice.LiveSetting = AutomationLiveSetting.Polite;
        AddButton(overviewLayout, chooseWindow);
        routingAction.Click += (_, _) =>
        {
            if (canStart)
            {
                toggleRouting();
            }
            else
            {
                ShowDisplays();
            }
        };
        chooseWindow.Click += (_, _) => openFollowWindow();

        TabPage apps = new("Apps") { AutoScroll = true, UseVisualStyleBackColor = true };
        var appsLayout = CreateLayout(apps);
        AddText(appsLayout, "App routing", 8, headingFont);
        AddText(appsLayout, "By default, apps use the audio output assigned to their display.", 18);
        AddText(appsLayout, "Choose which window guides all audio from an app with multiple windows.", 8);
        var follow = new Button { Text = "&Choose a window to follow…", AutoSize = true };
        AddButton(appsLayout, follow);
        follow.Click += (_, _) => openFollowWindow();
        AddText(appsLayout, "Keep an app on a specific audio device, such as your headphones.", 8);
        var fixedOutput = new Button { Text = "&Set a fixed output…", AutoSize = true };
        AddButton(appsLayout, fixedOutput);
        fixedOutput.Click += (_, _) => openFixedOutputs();

        tabs.TabPages.AddRange([overview, displays, apps]);
        tabs.Selected += (_, args) =>
        {
            if (args.TabPage == displays)
            {
                displays.RefreshDisplays();
            }
        };
        Controls.Add(tabs);
        Shown += (_, _) => tabs.Select();
    }

    internal void ShowDisplays()
    {
        tabs.SelectedTab = displays;
        displays.SelectNextControl(null, forward: true, tabStopOnly: true, nested: true, wrap: false);
    }

    internal void UpdateRoutingStatus(bool active, bool hasRules, string? notice, bool sharedAudio)
    {
        canStart = hasRules;
        status.Text = active ? "Routing active" : hasRules ? "Routing paused" : "Set up your displays";
        explanation.Text = active
            ? "Audio follows eligible apps when you move their windows between configured displays."
            : hasRules
                ? "Start routing to let each app’s audio follow its window."
                : "Choose an audio output for each display you want to use, then start routing.";
        routingAction.Text = active ? "&Pause routing" : hasRules ? "&Start routing" : "&Set up displays";
        routingNotice.Visible = notice is not null;
        routingNotice.Text = notice ?? "";
        sharedAudioNotice.Visible = sharedAudio;
        sharedAudioNotice.Text = sharedAudio ? "Some apps have windows on multiple displays. Their audio stays on its current output." : "";
        if (!sharedAudio && chooseWindow.Focused)
        {
            routingAction.Select();
        }
        chooseWindow.Visible = sharedAudio;
    }

    private static TableLayoutPanel CreateLayout(TabPage page)
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Padding = new Padding(20)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        page.Controls.Add(layout);
        return layout;
    }

    private static Label AddText(TableLayoutPanel layout, string text, int spacing, Font? font = null)
    {
        var label = new Label
        {
            Text = text,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(3, 0, 3, spacing)
        };
        if (font is not null)
        {
            label.Font = font;
        }
        void Fit() => label.MaximumSize = new Size(Math.Max(1, layout.ClientSize.Width - layout.Padding.Horizontal - 6), 0);
        layout.ClientSizeChanged += (_, _) => Fit();
        layout.Controls.Add(label);
        Fit();
        return label;
    }

    private static void AddButton(TableLayoutPanel layout, Button button)
    {
        button.Anchor = AnchorStyles.Left;
        button.Margin = new Padding(3, 0, 3, 18);
        button.Padding = new Padding(8, 3, 8, 3);
        button.TabIndex = layout.Controls.Count;
        layout.Controls.Add(button);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            headingFont.Dispose();
        }
    }
}
