using System.Windows.Forms.Automation;

namespace SoundHitch;

internal sealed class OverviewPage : TabPage
{
    private readonly OverviewGrid grid = new() { Visible = false, TabIndex = 1 };
    internal OverviewGrid Routes => grid;
    private readonly Panel content = new() { Dock = DockStyle.Fill, Margin = Padding.Empty, TabIndex = 1 };
    private readonly Bitmap activeIcon = AppIcons.Application.ToBitmap();
    private readonly Bitmap pausedIcon = AppIcons.Paused.ToBitmap();
    private readonly PictureBox symbol = new()
    {
        SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(44, 44), Margin = new Padding(0, 0, 12, 0),
        Anchor = AnchorStyles.Left, AccessibleRole = AccessibleRole.Graphic
    };
    private readonly Label status = new() { AutoSize = true, LiveSetting = AutomationLiveSetting.Polite };
    private readonly Label summary = new()
    {
        AutoSize = true, Margin = new Padding(3, 2, 3, 0), LiveSetting = AutomationLiveSetting.Polite
    };
    private readonly Label notice = new()
    {
        AutoSize = true, LiveSetting = AutomationLiveSetting.Polite, Margin = new Padding(0, 0, 0, 10)
    };
    private readonly Label placeholder = new()
    {
        Text = "Reading audio sessions…", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
        LiveSetting = AutomationLiveSetting.Polite, UseMnemonic = false
    };
    private readonly Button routingAction = new() { AutoSize = true, Padding = new Padding(12, 5, 12, 5) };
    private readonly TableLayoutPanel conflict = new()
    {
        AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2, TabIndex = 2, Visible = false
    };
    private readonly Button chooseWindow = new()
    {
        AutoSize = true, Text = "&Choose a window to follow…",
        Padding = new Padding(6, 3, 6, 3), Margin = new Padding(0, 10, 0, 0), TabIndex = 2
    };
    private bool hasRules;
    private bool active;
    private int appCount = -1;
    private int sessionCount;

    internal OverviewPage(Font headingFont, Action toggleRouting, Action setup, Action openFollowWindow)
        : base("Overview")
    {
        BackColor = SystemColors.Window;
        ForeColor = SystemColors.WindowText;
        AutoScroll = true;
        status.Font = headingFont;
        if (!SystemInformation.HighContrast)
        {
            summary.ForeColor = placeholder.ForeColor = Color.FromArgb(77, 94, 115);
            notice.ForeColor = Color.FromArgb(151, 77, 0);
            routingAction.FlatStyle = FlatStyle.Flat;
            routingAction.FlatAppearance.BorderSize = 0;
            routingAction.BackColor = Color.FromArgb(24, 83, 178);
            routingAction.ForeColor = Color.White;
            routingAction.FlatAppearance.MouseOverBackColor = Color.FromArgb(15, 65, 148);
            routingAction.FlatAppearance.MouseDownBackColor = Color.FromArgb(11, 51, 119);
        }
        routingAction.Click += (_, _) => (hasRules ? toggleRouting : setup)();
        chooseWindow.Click += (_, _) => openFollowWindow();

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 2, Margin = new Padding(0, 0, 0, 18)
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.Controls.Add(symbol, 0, 0);
        header.SetRowSpan(symbol, 2);
        header.Controls.Add(status, 1, 0);
        header.Controls.Add(summary, 1, 1);
        header.Controls.Add(routingAction, 2, 0);
        header.SetRowSpan(routingAction, 2);
        routingAction.Anchor = AnchorStyles.Right;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(20), ColumnCount = 1, RowCount = 4
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(notice, 0, 1);
        content.Controls.AddRange([placeholder, grid]);
        layout.Controls.Add(content, 0, 2);
        conflict.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        conflict.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var hint = new Label
        {
            AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 10, 8, 0),
            Text = "Apps on multiple displays keep their current output."
        };
        conflict.Controls.Add(hint, 0, 0);
        conflict.Controls.Add(chooseWindow, 1, 0);
        chooseWindow.AccessibleDescription = hint.Text;
        layout.Controls.Add(conflict, 0, 3);
        Controls.Add(layout);
        void FitPage()
        {
            bool wide = Width >= LogicalToDeviceUnits(560);
            hint.Visible = wide;
            symbol.Visible = wide;
            layout.Padding = wide ? new Padding(20) : new Padding(10);
            header.Margin = new Padding(0, 0, 0, wide ? 18 : 8);
            layout.MinimumSize = new Size(0, ClientSize.Height);
        }
        SizeChanged += (_, _) => FitPage();
        FitPage();
    }

    internal void UpdateRoutingStatus(bool routing, bool configured, string? message, bool sharedAudio)
    {
        active = routing;
        hasRules = configured;
        symbol.Image = active ? activeIcon : pausedIcon;
        status.Text = active ? "Routing active" : hasRules ? "Routing paused" : "Set up your displays";
        routingAction.Text = active ? "&Pause routing" : hasRules ? "&Start routing" : "&Set up displays";
        RefreshSummary();
        notice.Text = message ?? "";
        notice.Visible = message is not null;
        ShowConflictAction(sharedAudio);
    }

    private void ShowConflictAction(bool visible)
    {
        if (!visible && chooseWindow.Focused)
        {
            routingAction.Select();
        }
        conflict.Visible = visible;
    }

    internal void ShowSnapshot(SessionSnapshot? snapshot)
    {
        var apps = snapshot?.OverviewRows().ToArray() ?? [];
        int sessions = apps.Sum(app => app.SessionCount);
        if (appCount < 0 || (appCount == 0) != (apps.Length == 0))
        {
            content.Height = LogicalToDeviceUnits(apps.Length == 0 ? 54 : 136);
        }
        if (appCount != apps.Length || sessionCount != sessions)
        {
            appCount = apps.Length;
            sessionCount = sessions;
            RefreshSummary();
        }
        if (apps.Length == 0)
        {
            placeholder.Text = snapshot is null
                ? "Could not read audio sessions. Retrying automatically…"
                : "No active audio sessions.\nPlay audio in an app to see its output here.";
            if (grid.ContainsFocus)
            {
                routingAction.Select();
            }
        }
        grid.ShowApps(apps);
        placeholder.Visible = apps.Length == 0;
        ShowConflictAction(snapshot?.Apps.Any(app => app.Conflict) == true);
    }

    private void RefreshSummary()
    {
        summary.Text = !hasRules ? "Choose an audio output for each display."
            : appCount <= 0 ? active ? "Audio follows your display and app rules." : "Apps keep their current outputs."
            : $"{appCount} active {(appCount == 1 ? "app" : "apps")} · {sessionCount} {(sessionCount == 1 ? "session" : "sessions")}";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            activeIcon.Dispose();
            pausedIcon.Dispose();
        }
        base.Dispose(disposing);
    }
}
