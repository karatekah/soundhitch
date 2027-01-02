using System.Text.Json;

namespace SoundHitch;

internal sealed class TrayApplication : ApplicationContext
{
    private const string AppName = "SoundHitch";
    private static readonly Dictionary<string, string?> EmptyRules = new();
    private readonly DesktopRouter router = new();
    private readonly RoutingSampler sampler;
    private readonly ContextMenuStrip menu = new();
    private readonly ToolStripMenuItem openItem = new("&Open SoundHitch");
    private readonly ToolStripMenuItem toggleItem = new();
    private readonly ToolStripMenuItem profileMenu = new("&Profiles");
    private readonly ToolStripMenuItem updateItem = new("&Updates…");
    private readonly UpdateManager updates = new(GitHubUpdates.CreateClient(), new UpdateSettings(OutputSettings.SettingsDirectory));
    private readonly NotifyIcon icon;
    private bool updateNotification;
    private readonly ProfileStore? profiles;
    private bool changingProfile;
    private MainWindow? window;
    private Form? openDialog;
    private (RoutingProblem Problem, bool SharedAudio) routingNotice;
    private readonly RoutingState routing;
    private readonly ShortcutManager shortcuts;
    private readonly string? ruleWarning;
    private bool exiting;
    private bool disposed;

    private enum RoutingProblem { None, Apps, Devices }

    private TrayApplication(bool startup)
    {
        try
        {
            profiles = OutputSettings.LoadProfiles();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            ruleWarning = "Could not read profiles. Check the settings files in %LOCALAPPDATA%\\SoundHitch and restart.";
        }
        routing = new RoutingState(OutputSettings.SettingsDirectory, HasRules, ruleWarning is null);

        openItem.Click += (_, _) => OpenWindow();
        menu.Items.Add(openItem);
        menu.Items.Add(toggleItem);
        menu.Items.Add(profileMenu);
        menu.Items.Add(updateItem);
        updateItem.Click += (_, _) => OpenUpdates();
        menu.Items.Add(new ToolStripSeparator());
        var exitItem = menu.Items.Add("E&xit", null, (_, _) => ExitThread());
        menu.Opening += (_, _) =>
        {
            updateItem.Enabled = openDialog is null && !changingProfile && window?.Enabled != false;
            exitItem.Enabled = openDialog is not UpdatesForm;
            profileMenu.Enabled = profiles != null && openDialog is null && !changingProfile && window?.Enabled != false;
            if (profileMenu.Enabled) BuildProfileMenu();
            toggleItem.Enabled = profileMenu.Enabled;
        };
        toggleItem.Click += (_, _) => ToggleRouting();
        icon = new NotifyIcon { ContextMenuStrip = menu };
        updates.Changed += RefreshUpdates;
        icon.BalloonTipClicked += (_, _) =>
        {
            if (updateNotification && updates.Available != null) OpenUpdates();
            else OpenWindow();
        };
        icon.MouseClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left)
            {
                OpenWindow();
            }
        };
        sampler = new RoutingSampler(SampleSessions, router.ResetSamples);
        shortcuts = new ShortcutManager(OutputSettings.SettingsDirectory, RunShortcut);
        RefreshShortcuts();
        RefreshStatus();
        icon.Visible = true;
        if ((ruleWarning ?? routing.Warning ?? shortcuts.Warning) is { } warning)
        {
            Notify(5000, AppName, warning, ToolTipIcon.Warning);
        }
        if (!startup && !HasRules)
        {
            Application.Idle += OpenFirstTimeWindow;
        }
    }

    private bool HasRules => profiles != null &&
        (profiles.Active.Assignments.Count != 0 || profiles.Active.Exceptions.Count != 0);
    private bool Monitoring => window?.Monitoring == true;

    private void Notify(int duration, string title, string message, ToolTipIcon type, bool update = false)
    {
        updateNotification = update;
        icon.ShowBalloonTip(duration, title, message, type);
    }

    private void RefreshUpdates()
    {
        updateItem.Text = updates.Available is { } release ? $"&Update to {release.Version}…" : "&Updates…";
        window?.ShowUpdateSummary(updates.Available is { } available ? $"Version {available.Version} available"
            : updates.Checking ? "Checking…" : $"Version {UpdateRestart.Installed}");
    }

    private async void CheckAtStartup(object? sender, EventArgs args)
    {
        Application.Idle -= CheckAtStartup;
        if (exiting || !updates.Settings.Automatic) return;
        await updates.CheckAsync();
        if (!exiting && !disposed && openDialog is not UpdatesForm && updates.Settings.Automatic &&
            updates.Available is { } release)
            Notify(6000, $"SoundHitch {release.Version} is available",
                "Select this notification to see what's new and update.", ToolTipIcon.Info, update: true);
    }

    private void OpenUpdates()
    {
        if (exiting || changingProfile || openDialog != null || window?.Enabled == false) return;
        OpenWindow();
        using var dialog = new UpdatesForm(updates, () => profiles == null || window!.ConfirmUpdate(profiles.Active));
        openDialog = dialog;
        try
        {
            if (dialog.ShowDialog(window) == DialogResult.OK)
            {
                openDialog = null;
                ExitThread();
            }
        }
        finally
        {
            openDialog = null;
        }
    }

    private void RefreshShortcuts()
    {
        openItem.ShortcutKeyDisplayString = shortcuts.Display(ShortcutAction.OpenWindow);
        toggleItem.ShortcutKeyDisplayString = shortcuts.Display(ShortcutAction.ToggleRouting);
        window?.ShowShortcutSummary(shortcuts.Summary);
    }

    private void ConfigureShortcuts()
    {
        if (openDialog != null || changingProfile) return;
        using var editor = new ShortcutForm(shortcuts);
        openDialog = editor;
        try
        {
            if (editor.ShowDialog(window) == DialogResult.OK) RefreshShortcuts();
        }
        finally
        {
            openDialog = null;
        }
    }

    private void RunShortcut(ShortcutAction action)
    {
        if (exiting || disposed || changingProfile || openDialog != null || window?.Enabled == false) return;
        if (menu.Visible) menu.Close();
        if (action == ShortcutAction.OpenWindow)
        {
            OpenWindow();
            return;
        }
        if (profiles is null) return;
        if (action == ShortcutAction.ToggleRouting)
        {
            ToggleRouting();
            return;
        }
        if (profiles.Profiles.Count == 1)
        {
            Notify(3000, AppName, "Create another profile in Profiles to switch between them.", ToolTipIcon.Info);
            return;
        }
        string name = profiles.AdjacentName(action == ShortcutAction.PreviousProfile);
        ChangeProfile(ProfileAction.Switch, name);
        if (profiles.Active.Name == name && (window == null || window.WindowState == FormWindowState.Minimized))
            Notify(2500, AppName, $"Profile: {name} · {(routing.Active ? "Routing active" : "Routing paused")}", ToolTipIcon.Info);
    }

    private void BuildProfileMenu()
    {
        if (profiles is null) return;
        var previous = profileMenu.DropDownItems.Cast<ToolStripItem>().ToArray();
        profileMenu.DropDownItems.Clear();
        foreach (var item in previous) item.Dispose();
        foreach (var profile in profiles.Profiles)
        {
            profileMenu.DropDownItems.Add(new ToolStripMenuItem(profile.Name.Replace("&", "&&"), null,
                (_, _) => ChangeProfile(ProfileAction.Switch, profile.Name)) { Checked = profile == profiles.Active });
        }
        profileMenu.DropDownItems.Add(new ToolStripSeparator());
        profileMenu.DropDownItems.Add("&Manage profiles…", null, (_, _) =>
        {
            OpenWindow();
            window?.ShowProfiles();
        });
    }

    internal static int Run(bool startup, Guid? update = null, bool restored = false)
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
        void ConfirmStart(object? sender, EventArgs args)
        {
            Application.Idle -= ConfirmStart;
            if (update is { } id && UpdateRestart.ConfirmReady(id))
                application.Notify(5000, AppName, restored
                    ? "The update failed. Your previous version has been restored."
                    : $"Updated to version {UpdateRestart.Installed}.", restored ? ToolTipIcon.Warning : ToolTipIcon.Info);
        }
        if (update.HasValue) Application.Idle += ConfirmStart;
        else if (UpdateRestart.Supported) Application.Idle += application.CheckAtStartup;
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
            var displays = new DisplayOutputsPage(profiles?.Active.Assignments ?? new(), ApplyDisplayOutputs);
            window = new MainWindow(displays, ToggleRouting, OpenFollowWindow, OpenFixedOutputs);
            window.ShortcutsRequested += ConfigureShortcuts;
            window.UpdatesRequested += OpenUpdates;
            RefreshUpdates();
            RefreshShortcuts();
            if (profiles != null)
            {
                window.Profiles.Requested += ChangeProfile;
                window.UpdateProfiles(profiles);
            }
            else window.DisableProfileEditing();
            window.RememberRoutingChanged += remember =>
            {
                routing.SetRemember(remember);
                RefreshStatus();
            };
            window.Routes.RouteRequested += ShowRouteMenu;
            window.MonitoringChanged += () =>
            {
                ScheduleSamples();
                sampler.Refresh();
            };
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

    private void ChangeProfile(ProfileAction action, string source)
    {
        if (profiles is null || changingProfile || openDialog != null || window?.Enabled == false) return;
        bool active = source == profiles.Active.Name;
        if (active && action == ProfileAction.Switch) return;
        bool switchProfile = action is ProfileAction.Switch or ProfileAction.Create or ProfileAction.Duplicate ||
            (action == ProfileAction.Delete && active);
        changingProfile = true;
        try
        {
            string name = source;
            if (action is ProfileAction.Create or ProfileAction.Rename or ProfileAction.Duplicate)
            {
                using var editor = new ProfileNameForm(profiles, action, source);
                if (editor.ShowDialog(window) != DialogResult.OK) return;
                name = editor.ProfileName;
            }
            if (action == ProfileAction.Delete)
            {
                if (profiles.Profiles.Count == 1) return;
                string next = active ? $" “{profiles.Profiles.First(p => p != profiles.Active).Name}” will become active." : "";
                if (MessageBox.Show(window, $"Delete “{source}” and its rules?{next}", AppName,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
            }
            if (switchProfile && window?.ConfirmProfileChange(profiles.Active, action == ProfileAction.Delete) == false)
                return;
            switch (action)
            {
                case ProfileAction.Create: profiles.Create(name); break;
                case ProfileAction.Duplicate: profiles.Duplicate(source, name); break;
                case ProfileAction.Rename: profiles.Rename(source, name); break;
                case ProfileAction.Delete: profiles.Delete(source); break;
                case ProfileAction.Switch: profiles.Switch(source); break;
            }
            if (switchProfile)
            {
                router.ChangeProfile();
                if (routing.Active && !HasRules && !router.Update(SessionSnapshot.Empty).Complete)
                    ShowWarning("Some apps could not return to their previous outputs. Check the Windows volume mixer.");
                window?.UpdateProfiles(profiles, reloadDisplays: true);
                RulesChanged(refreshProfiles: false);
            }
            else
            {
                window?.UpdateProfiles(profiles, select: action == ProfileAction.Rename ? name : null);
                RefreshStatus();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            MessageBox.Show(window, $"Could not save the profile. {error.Message}", AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            changingProfile = false;
        }
    }

    private void ApplyDisplayOutputs(Dictionary<string, string?> outputs)
    {
        profiles!.SaveAssignments(outputs);
        RulesChanged();
    }

    private void ShowRouteMenu(string path, Point location)
    {
        if (window is not { } owner || openDialog is not null || profiles is null) return;
        var exceptions = profiles.Active.Exceptions;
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
        catch (Exception error) when (CoreAudio.IsDeviceError(error))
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
        if (profiles is null) return;
        try
        {
            UpdateFixedOutput(profiles.Active.Exceptions, path, choice, profiles.SaveExceptions);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ShowWarning($"Could not save the routing rule. {error.Message}");
            return;
        }
        router.SetReference(path, reference);
        if (refresh) RulesChanged();
    }

    private void OpenFixedOutputs()
    {
        if (profiles != null)
            OpenConfiguration(() => new AppExceptionsForm(profiles.Active, profiles.SaveExceptions));
    }

    private void OpenFollowWindow()
    {
        if (profiles != null)
            OpenConfiguration(() => new FollowWindowForm(router.References, profiles.Active.Exceptions),
                form => router.SetReference(form.AppPath, form.Reference));
    }

    private void OpenConfiguration<T>(Func<T> create, Action<T>? accept = null) where T : Form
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
                accept?.Invoke(form);
                RulesChanged();
            }
        }
        catch (Exception error) when (CoreAudio.IsDeviceError(error))
        {
            ShowWarning("Could not list audio devices. Try again after Windows reconnects the devices.");
        }
        finally
        {
            openDialog = null;
        }
    }

    private void RulesChanged(bool refreshProfiles = true)
    {
        if (refreshProfiles && profiles != null) window?.UpdateProfiles(profiles);
        if (!HasRules && routing.Active)
        {
            routing.SetActive(false);
        }
        router.ResetSamples();
        routingNotice = default;
        RefreshStatus();
        sampler.Refresh();
    }

    private void ToggleRouting()
    {
        if (HasRules)
        {
            router.ResetSamples();
            routing.SetActive(!routing.Active);
            if (routing.Warning is { } warning)
                Notify(5000, AppName, warning, ToolTipIcon.Warning);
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
        if (!exiting && !disposed) sampler.Configure(routing.Active, Monitoring);
    }

    private bool SampleSessions()
    {
        if (exiting || (!routing.Active && !Monitoring))
        {
            return false;
        }

        SessionSnapshot? snapshot = null;
        try
        {
            snapshot = router.ReadSessions(profiles?.Active.Assignments ?? EmptyRules,
                profiles?.Active.Exceptions ?? EmptyRules, includeDeviceNames: Monitoring);
            if (routing.Active)
            {
                var (complete, sharedAcrossDisplays) = router.Update(snapshot);
                var problem = snapshot.WaitingForDevices ? RoutingProblem.Devices
                    : complete ? RoutingProblem.None : RoutingProblem.Apps;
                SetRoutingNotice(problem, sharedAcrossDisplays);
            }
        }
        catch (Exception error) when (CoreAudio.IsDeviceError(error))
        {
            router.ResetSamples();
            if (routing.Active)
            {
                SetRoutingNotice(RoutingProblem.Devices, false);
            }
        }

        if (Monitoring)
        {
            window!.ShowSnapshot(snapshot, routing.Active);
        }
        return routing.Active && router.NeedsConfirmation;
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
        Icon statusIcon = routing.Active ? AppIcons.Application : AppIcons.Paused;
        if (icon.Icon != statusIcon)
        {
            icon.Icon = statusIcon;
        }

        string label = routing.Active ? "Pause &routing" : "Start &routing";
        if (toggleItem.Text != label)
        {
            toggleItem.Text = label;
        }

        string status = !routing.Active ? "Routing paused" : routingNotice switch
        {
            (RoutingProblem.Apps, _) => "Some apps could not be routed",
            (RoutingProblem.Devices, _) => "Waiting for audio devices",
            (_, true) => "Shared app audio spans displays",
            _ => "Routing active"
        };
        string text = profiles is null ? $"{AppName} · Profiles unavailable" : $"{AppName} · {profiles.Active.Name} · {status}";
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
        window?.UpdateRoutingStatus(routing.Active, HasRules, ruleWarning ?? message, routingNotice.SharedAudio,
            routing.Remember, routing.Warning);
    }

    protected override void ExitThreadCore()
    {
        exiting = true;
        sampler.Configure(false, false);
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
            Application.Idle -= CheckAtStartup;
            updates.Dispose();
            shortcuts.Dispose();
            Application.Idle -= OpenFirstTimeWindow;
            window?.Dispose();
            sampler.Dispose();
            icon.Dispose();
            menu.Dispose();
            router.Dispose();
        }

        base.Dispose(disposing);
    }

    private static void ShowWarning(string message) => MessageBox.Show(message, AppName,
        MessageBoxButtons.OK, MessageBoxIcon.Warning);
}
