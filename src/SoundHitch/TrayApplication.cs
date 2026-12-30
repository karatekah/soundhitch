using System.Runtime.InteropServices;
using System.Text.Json;

namespace SoundHitch;

internal sealed class TrayApplication : ApplicationContext
{
    private const string AppName = "SoundHitch";
    private readonly DesktopRouter router = new();
    private readonly System.Windows.Forms.Timer timer = new();
    private readonly ContextMenuStrip menu = new();
    private readonly ToolStripMenuItem toggleItem = new();
    private readonly NotifyIcon icon;
    private Dictionary<string, string?> assignments;
    private Dictionary<string, string?> exceptions;
    private MainWindow? window;
    private Form? openDialog;
    private (RoutingProblem Problem, bool SharedAudio) routingNotice;
    private bool routingActive;
    private bool disposed;

    private enum RoutingProblem { None, Apps, Devices }

    private TrayApplication(bool startup)
    {
        assignments = LoadRules(OutputSettings.Load, "Could not read the saved display outputs. Open SoundHitch and select Displays to configure them.");
        exceptions = LoadRules(OutputSettings.LoadExceptions, "Could not read the saved fixed outputs. Open SoundHitch and select Apps to configure them.");

        menu.Items.Add("&Open SoundHitch", null, (_, _) => OpenWindow());
        menu.Items.Add(toggleItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("E&xit", null, (_, _) => ExitThread());
        toggleItem.Click += (_, _) => ToggleRouting();
        icon = new NotifyIcon { ContextMenuStrip = menu };
        icon.MouseClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left)
            {
                OpenWindow();
            }
        };
        timer.Tick += (_, _) => SampleSessions();
        RefreshStatus();
        icon.Visible = true;
        if (!startup && !HasRules)
        {
            Application.Idle += OpenFirstTimeWindow;
        }
    }

    private bool HasRules => assignments.Count != 0 || exceptions.Count != 0;
    private bool Monitoring => window?.Monitoring == true;

    private static Dictionary<string, string?> LoadRules(Func<Dictionary<string, string?>> load, string warning)
    {
        try
        {
            return load();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            ShowWarning(warning);
            return new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        }
    }

    internal static int Run(bool startup)
    {
        // Share the lock with installations made before the rename.
        using var singleInstance = new Mutex(true, @"Local\DinamicScreenSound.Tray", out bool first);
        if (!first)
        {
            if (startup) return 0;
            MessageBox.Show("Another instance is running in the notification area. Exit it before opening SoundHitch.", AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        using var application = new TrayApplication(startup);
        Application.Run(application);
        return 0;
    }

    private void OpenFirstTimeWindow(object? sender, EventArgs args)
    {
        Application.Idle -= OpenFirstTimeWindow;
        OpenWindow();
    }

    private void OpenWindow()
    {
        if (openDialog is not null)
        {
            openDialog.Activate();
            return;
        }

        if (window is null)
        {
            var displays = new DisplayOutputsPage(assignments, ApplyDisplayOutputs);
            window = new MainWindow(displays, ToggleRouting, OpenFollowWindow, OpenFixedOutputs);
            window.Routes.RouteRequested += ShowRouteMenu;
            window.MonitoringChanged += ScheduleSamples;
            window.VisibleChanged += (_, _) => ScheduleSamples();
            window.Resize += (_, _) => ScheduleSamples();
            window.FormClosed += (_, _) =>
            {
                window = null;
                ScheduleSamples();
            };
            RefreshStatus();
            window.Show();
        }

        if (window.WindowState == FormWindowState.Minimized)
        {
            window.WindowState = FormWindowState.Normal;
        }
        window.Activate();
    }

    private void ApplyDisplayOutputs(Dictionary<string, string?> outputs)
    {
        assignments = outputs;
        RulesChanged();
    }

    private void ShowRouteMenu(string path, Point location)
    {
        if (window is not { } owner || openDialog is not null) return;
        var popup = new ContextMenuStrip();
        popup.Closed += (_, _) => owner.BeginInvoke(new Action(popup.Dispose));
        bool fixedOutput = exceptions.TryGetValue(path, out string? endpoint);
        bool following = !fixedOutput && router.References.ContainsKey(path);
        popup.Items.Add(new ToolStripLabel(Path.GetFileName(path)) { ToolTipText = path });
        popup.Items.Add(new ToolStripSeparator());
        popup.Items.Add(new ToolStripMenuItem("&Automatic by display", null,
            (_, _) => ApplyRoute(path, null, null)) { Checked = !fixedOutput && !following });
        popup.Items.Add(new ToolStripMenuItem("&Follow a window…", null, (_, _) =>
            OpenConfiguration(() => new FollowWindowForm(router.References, exceptions, path),
                form => ApplyRoute(path, null, form.Reference, refresh: false))) { Checked = following });
        popup.Items.Add(new ToolStripSeparator());
        popup.Items.Add(new ToolStripLabel("Fixed output"));
        void AddOutput(string label, string? id)
        {
            var choice = new OutputChoice(label, true, id);
            popup.Items.Add(new ToolStripMenuItem(label.Replace("&", "&&"), null,
                (_, _) => ApplyRoute(path, choice, null))
            {
                Checked = fixedOutput && StringComparer.OrdinalIgnoreCase.Equals(endpoint, id)
            });
        }
        AddOutput("Windows default output", null);
        try
        {
            var labels = AudioEndpoint.Labels(CoreAudio.ListOutputs());
            foreach (var (id, label) in labels.OrderBy(pair => pair.Value, StringComparer.CurrentCultureIgnoreCase))
                AddOutput(label, id);
            if (fixedOutput && endpoint is not null && !labels.ContainsKey(endpoint))
                popup.Items.Add(new ToolStripMenuItem("Unavailable saved output") { Checked = true, Enabled = false });
        }
        catch (COMException)
        {
            popup.Items.Add(new ToolStripMenuItem("Devices unavailable") { Enabled = false });
        }
        popup.Show(location, ToolStripDropDownDirection.BelowLeft);
    }

    internal static Dictionary<string, string?> UpdateFixedOutput(Dictionary<string, string?> current,
        string path, OutputChoice? choice, Action<Dictionary<string, string?>> save)
    {
        var next = new Dictionary<string, string?>(current, StringComparer.OrdinalIgnoreCase);
        if (choice is { Assigned: true })
            next[path] = choice.EndpointId;
        else if (!next.Remove(path))
            return current;
        save(next);
        return next;
    }

    private void ApplyRoute(string path, OutputChoice? choice, WindowIdentity? reference, bool refresh = true)
    {
        try
        {
            exceptions = UpdateFixedOutput(exceptions, path, choice, OutputSettings.SaveExceptions);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ShowWarning($"Could not save the routing rule. {error.Message}");
            return;
        }
        router.SetReference(path, reference);
        if (refresh) RulesChanged();
    }

    private void OpenFixedOutputs() => OpenConfiguration(() => new AppExceptionsForm(exceptions), form => exceptions = form.Exceptions);

    private void OpenFollowWindow() => OpenConfiguration(() => new FollowWindowForm(router.References, exceptions),
        form => router.SetReference(form.AppPath, form.Reference));

    private void OpenConfiguration<T>(Func<T> create, Action<T> accept) where T : Form
    {
        if (openDialog is not null)
        {
            openDialog.Activate();
            return;
        }

        try
        {
            using T form = create();
            openDialog = form;
            if (form.ShowDialog(window) == DialogResult.OK)
            {
                accept(form);
                RulesChanged();
            }
        }
        catch (COMException)
        {
            ShowWarning("Could not list audio devices. Try again after Windows reconnects the devices.");
        }
        finally
        {
            openDialog = null;
        }
    }

    private void RulesChanged()
    {
        if (!HasRules)
        {
            routingActive = false;
        }
        router.ResetSamples();
        routingNotice = default;
        RefreshStatus();
    }

    private void ToggleRouting()
    {
        if (routingActive)
        {
            routingActive = false;
        }
        else if (HasRules)
        {
            router.ResetSamples();
            routingActive = true;
        }
        else
        {
            OpenWindow();
            if (openDialog is null)
            {
                window?.ShowDisplays();
            }
        }

        routingNotice = default;
        RefreshStatus();
    }

    private void ScheduleSamples()
    {
        timer.Interval = routingActive ? 160 : 500;
        timer.Enabled = routingActive || Monitoring;
    }

    private void SampleSessions()
    {
        if (!routingActive && !Monitoring)
        {
            return;
        }

        SessionSnapshot? snapshot = null;
        try
        {
            snapshot = router.ReadSessions(assignments, exceptions);
            if (routingActive)
            {
                var (complete, sharedAcrossDisplays) = router.Update(snapshot);
                SetRoutingNotice(complete ? RoutingProblem.None : RoutingProblem.Apps, sharedAcrossDisplays);
            }
        }
        catch (COMException)
        {
            if (routingActive)
            {
                SetRoutingNotice(RoutingProblem.Devices, false);
            }
        }

        if (Monitoring)
        {
            window!.ShowSnapshot(snapshot, routingActive);
        }
    }

    private void SetRoutingNotice(RoutingProblem problem, bool sharedAudio)
    {
        if (routingNotice != (problem, sharedAudio))
        {
            routingNotice = (problem, sharedAudio);
            RefreshStatus();
        }
    }

    private void RefreshStatus()
    {
        ScheduleSamples();
        Icon statusIcon = routingActive ? AppIcons.Application : AppIcons.Paused;
        if (icon.Icon != statusIcon)
        {
            icon.Icon = statusIcon;
        }

        string label = routingActive ? "Pause &routing" : "Start &routing";
        if (toggleItem.Text != label)
        {
            toggleItem.Text = label;
        }

        string status = !routingActive ? "Routing paused" : routingNotice switch
        {
            (RoutingProblem.Apps, _) => "Some apps could not be routed",
            (RoutingProblem.Devices, _) => "Waiting for audio devices",
            (_, true) => "Shared app audio spans displays",
            _ => "Routing active"
        };
        string text = $"{AppName} · {status}";
        if (icon.Text != text)
        {
            icon.Text = text;
        }

        string? message = routingNotice.Problem switch
        {
            RoutingProblem.Apps => "Some apps could not be routed. Check their outputs in the Windows volume mixer.",
            RoutingProblem.Devices => "Waiting for Windows to reconnect audio devices.",
            _ => null
        };
        window?.UpdateRoutingStatus(routingActive, HasRules, message, routingNotice.SharedAudio);
    }

    protected override void ExitThreadCore()
    {
        routingActive = false;
        timer.Stop();
        openDialog?.Close();
        window?.Close();
        if (router.Restore() > 0)
        {
            ShowWarning("Some audio outputs could not be restored. Review the affected apps in the Windows volume mixer.");
        }

        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            Application.Idle -= OpenFirstTimeWindow;
            window?.Dispose();
            timer.Dispose();
            icon.Dispose();
            menu.Dispose();
            router.Dispose();
        }

        base.Dispose(disposing);
    }

    private static void ShowWarning(string message) => MessageBox.Show(message, AppName,
        MessageBoxButtons.OK, MessageBoxIcon.Warning);
}
