using System.Runtime.InteropServices;
using System.Text.Json;

namespace SoundHitch;

internal sealed class TrayApplication : ApplicationContext
{
    private const string AppName = "SoundHitch";
    private readonly DesktopRouter router = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 160 };
    private readonly ContextMenuStrip menu = new();
    private readonly ToolStripMenuItem toggleItem = new();
    private readonly NotifyIcon icon;
    private Dictionary<string, string?> assignments;
    private Dictionary<string, string?> exceptions;
    private MainWindow? window;
    private Form? openDialog;
    private (RoutingProblem Problem, bool SharedAudio) routingNotice;
    private bool disposed;

    private enum RoutingProblem { None, Apps, Devices }

    private TrayApplication()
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
        timer.Tick += (_, _) => UpdateRouting();
        RefreshStatus();
        icon.Visible = true;
        if (!HasRules)
        {
            Application.Idle += OpenFirstTimeWindow;
        }
    }

    private bool HasRules => assignments.Count != 0 || exceptions.Count != 0;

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

    internal static int Run()
    {
        // Share the lock with installations made before the rename.
        using var singleInstance = new Mutex(true, @"Local\DinamicScreenSound.Tray", out bool first);
        if (!first)
        {
            MessageBox.Show("Another instance is running in the notification area. Exit it before opening SoundHitch.", AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        using var application = new TrayApplication();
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
            window.FormClosed += (_, _) => window = null;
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
            timer.Stop();
        }
        router.ResetSamples();
        routingNotice = default;
        RefreshStatus();
    }

    private void ToggleRouting()
    {
        if (timer.Enabled)
        {
            timer.Stop();
        }
        else if (HasRules)
        {
            router.ResetSamples();
            timer.Start();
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

    private void UpdateRouting()
    {
        try
        {
            var (complete, sharedAcrossDisplays) = router.Update(assignments, exceptions);
            SetRoutingNotice(complete ? RoutingProblem.None : RoutingProblem.Apps, sharedAcrossDisplays);
        }
        catch (COMException)
        {
            SetRoutingNotice(RoutingProblem.Devices, false);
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
        Icon statusIcon = timer.Enabled ? AppIcons.Application : AppIcons.Paused;
        if (icon.Icon != statusIcon)
        {
            icon.Icon = statusIcon;
        }

        string label = timer.Enabled ? "Pause &routing" : "Start &routing";
        if (toggleItem.Text != label)
        {
            toggleItem.Text = label;
        }

        string status = !timer.Enabled ? "Routing paused" : routingNotice switch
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
        window?.UpdateRoutingStatus(timer.Enabled, HasRules, message, routingNotice.SharedAudio);
    }

    protected override void ExitThreadCore()
    {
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
