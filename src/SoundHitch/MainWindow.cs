namespace SoundHitch;

internal sealed class MainWindow : Form
{
    private readonly TabControl tabs = new() { AccessibleName = "SoundHitch sections", Dock = DockStyle.Fill };
    private readonly DisplayOutputsPage displays;
    private readonly Font headingFont;
    private readonly OverviewPage overview;

    internal MainWindow(DisplayOutputsPage displays, Action toggleRouting, Action openFollowWindow, Action openFixedOutputs)
    {
        this.displays = displays;
        Text = "SoundHitch";
        Icon = AppIcons.Application;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(860, 492);
        MinimumSize = new Size(428, 310);
        headingFont = new Font(Font.FontFamily, 14, FontStyle.Bold);

        overview = new OverviewPage(headingFont, toggleRouting, ShowDisplays, openFollowWindow);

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

        Sessions = new SessionsPage(headingFont);
        tabs.TabPages.AddRange([overview, displays, apps, Sessions]);
        tabs.Selected += (_, args) =>
        {
            MonitoringChanged?.Invoke();
            if (args.TabPage == displays)
            {
                displays.RefreshDisplays();
            }
        };
        Controls.Add(tabs);
        Shown += (_, _) =>
        {
            tabs.Select();
            MonitoringChanged?.Invoke();
        };
    }

    internal SessionsPage Sessions { get; }
    internal OverviewGrid Routes => overview.Routes;
    internal event Action? MonitoringChanged;
    internal bool Monitoring => Visible && WindowState != FormWindowState.Minimized &&
        (tabs.SelectedTab == overview || tabs.SelectedTab == Sessions);

    internal void ShowSnapshot(SessionSnapshot? snapshot, bool active)
    {
        if (tabs.SelectedTab == overview)
        {
            overview.ShowSnapshot(snapshot);
        }
        else if (tabs.SelectedTab == Sessions)
        {
            Sessions.ShowSnapshot(snapshot, active);
        }
    }

    internal void ShowDisplays()
    {
        tabs.SelectedTab = displays;
        displays.SelectNextControl(null, forward: true, tabStopOnly: true, nested: true, wrap: false);
    }

    internal void UpdateRoutingStatus(bool active, bool hasRules, string? notice, bool sharedAudio) =>
        overview.UpdateRoutingStatus(active, hasRules, notice, sharedAudio);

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
