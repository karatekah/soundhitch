namespace SoundHitch;

internal sealed class MainWindow : Form
{
    private readonly TabControl tabs = new() { AccessibleName = "SoundHitch sections", Dock = DockStyle.Fill };
    private readonly DisplayOutputsPage displays;
    private readonly Font headingFont;
    private readonly OverviewPage overview;
    private readonly CheckBox remember = new()
    {
        Text = "&Remember routing state", AutoSize = true, Margin = new Padding(3, 0, 3, 8)
    };
    private readonly Label nextLaunch;
    private readonly Label updateSummary = new()
    {
        Text = $"Version {UpdateRestart.Installed}", AutoSize = true, UseMnemonic = false,
        Anchor = AnchorStyles.Left, Margin = new Padding(10, 3, 3, 3)
    };
    private readonly Label shortcutSummary = new()
    {
        Text = "Off", AutoSize = true, UseMnemonic = false, Anchor = AnchorStyles.Left,
        Margin = new Padding(10, 3, 3, 3), LiveSetting = System.Windows.Forms.Automation.AutomationLiveSetting.Polite
    };
    private bool updatingRemember;

    internal MainWindow(DisplayOutputsPage displays, Action toggleRouting, Action openFollowWindow, Action openFixedOutputs,
        WindowsStartup? startup = null)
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
        var settings = CreateSettings(startup ?? new WindowsStartup(Application.ExecutablePath), out nextLaunch);
        Profiles = new ProfilesPage(headingFont);
        tabs.TabPages.AddRange([overview, displays, apps, Sessions, Profiles, settings]);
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
    internal ProfilesPage Profiles { get; }
    internal void ShowProfiles() => tabs.SelectedTab = Profiles;
    internal bool ConfirmProfileChange(RoutingProfile current, bool deleting) => displays.ConfirmProfileChange(current, deleting);

    internal void DisableProfileEditing()
    {
        displays.Enabled = Profiles.Enabled = false;
        tabs.TabPages[2].Enabled = false;
        overview.Routes.Enabled = false;
    }

    internal void UpdateProfiles(ProfileStore store, bool reloadDisplays = false, string? select = null)
    {
        Text = $"SoundHitch · {store.Active.Name}";
        Profiles.ShowProfiles(store, select);
        if (reloadDisplays) displays.LoadProfile(store.Active);
    }
    internal OverviewGrid Routes => overview.Routes;
    internal event Action? MonitoringChanged;
    internal event Action<bool>? RememberRoutingChanged;
    internal event Action? ShortcutsRequested;
    internal event Action? UpdatesRequested;
    internal void ShowUpdateSummary(string text) => updateSummary.Text = text;
    internal bool ConfirmUpdate(RoutingProfile current) => displays.ConfirmProfileChange(current, false, restarting: true);
    internal void ShowShortcutSummary(string text) => shortcutSummary.Text = text;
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

    internal void UpdateRoutingStatus(bool active, bool hasRules, string? notice, bool sharedAudio,
        bool rememberState = true, string? stateWarning = null)
    {
        overview.UpdateRoutingStatus(active, hasRules, stateWarning ?? notice, sharedAudio);
        updatingRemember = true;
        remember.Checked = rememberState;
        updatingRemember = false;
        nextLaunch.Text = stateWarning ?? (!rememberState ? "SoundHitch will always start with routing paused."
            : active ? "Routing will resume the next time SoundHitch opens."
            : "Routing will stay paused the next time SoundHitch opens.");
    }

    private TabPage CreateSettings(WindowsStartup startup, out Label routingSummary)
    {
        TabPage page = new("Settings") { AutoScroll = true, UseVisualStyleBackColor = true };
        var layout = CreateLayout(page);
        var startupTitle = AddText(layout, "Windows startup", 12, headingFont);
        var check = new CheckBox
        {
            Text = "&Start SoundHitch with Windows",
            AutoSize = true,
            Margin = new Padding(3, 0, 3, 8)
        };
        layout.Controls.Add(check);
        var startupHint = AddText(layout, "Open in the notification area at sign-in.", 0);
        var message = AddText(layout, "", 0);
        message.UseMnemonic = false;
        var routingTitle = AddText(layout, "Audio routing", 12, headingFont);
        layout.Controls.Add(remember);
        remember.CheckedChanged += (_, _) =>
        {
            if (!updatingRemember) RememberRoutingChanged?.Invoke(remember.Checked);
        };
        routingSummary = AddText(layout, "", 0);
        var shortcutTitle = AddText(layout, "Global shortcuts", 12, headingFont);
        var shortcutRow = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Top, Margin = Padding.Empty };
        shortcutRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        shortcutRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var configure = new Button { Text = "&Configure shortcuts…", AutoSize = true, Padding = new Padding(6, 3, 6, 3) };
        configure.Click += (_, _) => ShortcutsRequested?.Invoke();
        shortcutRow.Controls.Add(configure);
        shortcutRow.Controls.Add(shortcutSummary);
        layout.Controls.Add(shortcutRow);
        var updateTitle = AddText(layout, "Software updates", 12, headingFont);
        var updateRow = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Top, Margin = Padding.Empty };
        updateRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        updateRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var updates = new Button { Text = "&Updates…", AutoSize = true, Padding = new Padding(6, 3, 6, 3) };
        updates.Click += (_, _) => UpdatesRequested?.Invoke();
        updateRow.Controls.Add(updates);
        updateRow.Controls.Add(updateSummary);
        layout.Controls.Add(updateRow);
        void FitSettings()
        {
            bool compact = page.ClientSize.Height < page.LogicalToDeviceUnits(320);
            bool tight = page.ClientSize.Height < page.LogicalToDeviceUnits(260);
            startupTitle.Visible = routingTitle.Visible = !tight;
            startupHint.Visible = !tight;
            layout.Padding = new Padding(compact ? 8 : 16);
            startupTitle.Margin = new Padding(3, 0, 3, compact ? 4 : 8);
            updateTitle.Visible = shortcutTitle.Visible = !tight;
            updateTitle.Margin = shortcutTitle.Margin = routingTitle.Margin = new Padding(3, compact ? 8 : 14, 3, compact ? 4 : 6);
            check.Margin = new Padding(3, 0, 3, tight ? 8 : compact ? 2 : 8);
            remember.Margin = new Padding(3, 0, 3, compact ? 2 : 8);
        }
        page.SizeChanged += (_, _) => FitSettings();
        FitSettings();

        bool updatingStartup = false;
        void RefreshStartup(bool save)
        {
            if (updatingStartup) return;
            updatingStartup = true;
            try
            {
                if (save) startup.SetEnabled(check.Checked);
                var state = startup.Read();
                check.Enabled = true;
                check.Checked = state != WindowsStartup.Registration.Off;
                message.Text = state == WindowsStartup.Registration.OtherCopy
                    ? "Windows is set to start another copy. Clear the checkbox and select it again to use this copy."
                    : "";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException
                or System.Security.SecurityException or InvalidOperationException)
            {
                if (save) check.Checked = !check.Checked;
                else check.Enabled = false;
                message.Text = $"Could not {(save ? "save" : "read")} the startup setting. {error.Message}";
            }
            finally
            {
                updatingStartup = false;
            }
            message.Visible = message.Text.Length > 0;
        }
        page.VisibleChanged += (_, _) => { if (page.Visible) RefreshStartup(false); };
        check.CheckedChanged += (_, _) => RefreshStartup(true);
        return page;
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
