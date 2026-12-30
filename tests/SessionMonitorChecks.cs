using SoundHitch;

internal static class SessionMonitorChecks
{
    internal static void Run()
    {
        DesktopDisplay[] displays =
        [
            new("laptop", @"\\.\DISPLAY1", true, new(0, 0, 1920, 1080)),
            new("monitor", @"\\.\DISPLAY2", false, new(1920, 0, 1920, 1080))
        ];
        CheckDeviceStartup(displays[0]);
        AudioEndpoint[] outputs = [new("speakers", "Speakers", true), new("hdmi", "Monitor audio", false)];
        var assignments = new Dictionary<string, string?> { ["laptop"] = "speakers", ["monitor"] = "hdmi" };
        var exceptions = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var references = new Dictionary<string, WindowIdentity>(StringComparer.OrdinalIgnoreCase);
        var original = new Dictionary<string, string?> { ["Other.exe"] = "speakers" };
        int saves = 0;
        void Save(Dictionary<string, string?> rules) => saves++;
        var pinned = TrayApplication.UpdateFixedOutput(original, "Browser.exe", new("Monitor", true, "hdmi"), Save);
        var standard = TrayApplication.UpdateFixedOutput(pinned, "browser.exe", new("Default", true, null), Save);
        var automatic = TrayApplication.UpdateFixedOutput(standard, "browser.exe", null, Save);
        TrayApplication.UpdateFixedOutput(automatic, "browser.exe", null, Save);
        if (saves != 3 || original.Count != 1 || pinned["browser.exe"] != "hdmi" ||
            standard["Browser.exe"] != null || automatic.Count != 1 || automatic["other.exe"] != "speakers")
            throw new InvalidOperationException("Quick routing must preserve other apps and distinguish default from automatic.");
        try
        {
            TrayApplication.UpdateFixedOutput(pinned, "browser.exe", null, _ => throw new IOException());
            throw new InvalidOperationException("Save failure was ignored.");
        }
        catch (IOException) when (pinned["browser.exe"] == "hdmi") { }
        var video = new DesktopWindow(new(101, 1, 10), displays[1].DeviceName, "Video");
        var browserAudio = new AudioSession(20, "speakers", 0);

        SessionSnapshot Read(AudioSession[] sessions, params DesktopWindow[] windows) =>
            SessionSnapshot.Analyze(sessions, windows, displays, outputs,
                pid => pid switch { 10 => @"C:\Browser.exe", 20 => @"C:\browser.exe", _ => null },
                assignments, exceptions, references);

        // A browser can own a window and an active (even silent) stream in different processes.
        var row = Read([browserAudio], video).Rows().Single();
        if (row.ProcessId != 20 || row.Application != "browser.exe" || row.Display != "2" ||
            row.ConfiguredOutput != "Monitor audio" || row.ActualOutput != "Speakers" || row.Status != "Different output")
        {
            throw new InvalidOperationException("Report the observed device even before a display switch takes effect.");
        }

        var switched = browserAudio with { EndpointId = "HDMI" };
        var browser = Read([switched, switched with { ProcessId = 10 }], video).OverviewRows().Single();
        if (browser.Display != "2" || browser.Output != "Monitor audio" || browser.Status != "Display rule" ||
            browser.SessionCount != 2 || browser.Path != @"C:\browser.exe")
        {
            throw new InvalidOperationException("Show a single app with its observed output across audio processes.");
        }

        var other = new DesktopWindow(new(102, 1, 10), displays[0].DeviceName, "Other");
        var split = Read([browserAudio], video, other);
        var conflict = split.Rows().Single();
        if (!split.Apps.Single().Conflict || conflict.Display != "1, 2" || conflict.Status != "Display conflict" ||
            conflict.ConfiguredOutput != "—" || conflict.ActualOutput != "Speakers")
        {
            throw new InvalidOperationException("Identify the app and both displays without inventing a single target.");
        }

        var mixed = Read([browserAudio, switched, browserAudio], video).OverviewRows().Single();
        var splitOutputs = Read([browserAudio, switched], video, other).OverviewRows().Single();
        if (mixed.Output != "Monitor audio\nSpeakers" || mixed.Status != "Multiple outputs" ||
            mixed.Indicator != RouteIndicator.Attention || splitOutputs.Status != "Display conflict" ||
            splitOutputs.Display != "1, 2" || splitOutputs.Output != mixed.Output)
        {
            throw new InvalidOperationException("Show all distinct outputs and prioritize unresolved display conflicts.");
        }

        references[@"C:\browser.exe"] = video.Identity;
        var followed = Read([browserAudio with { EndpointId = "HDMI" }], video, other).Rows().Single();
        if (followed.Display != "2" || followed.Status != "Matches" || followed.ConfiguredOutput != "Monitor audio" ||
            followed.Rule != "Followed window")
        {
            throw new InvalidOperationException("Compare endpoint IDs for the selected window, ignoring case.");
        }
        if (Read([switched], video, other).OverviewRows().Single().Indicator != RouteIndicator.Followed)
        {
            throw new InvalidOperationException("Identify routing by the selected window in the overview.");
        }

        exceptions[@"C:\Browser.exe"] = null;
        var fixedDefault = Read([browserAudio], video, other).Rows().Single();
        if (fixedDefault.Rule != "Fixed" || fixedDefault.Display != "1, 2" ||
            fixedDefault.ConfiguredOutput != "Windows default" || fixedDefault.Status != "Matches")
        {
            throw new InvalidOperationException("An explicit default overrides the chosen window and matches the default device.");
        }
        if (Read([browserAudio], video, other).OverviewRows().Single().Indicator != RouteIndicator.Fixed ||
            Read([switched], video, other).OverviewRows().Single().Status != "Different output")
        {
            throw new InvalidOperationException("A fixed rule must not mask an unexpected device.");
        }

        exceptions[@"C:\Browser.exe"] = "headphones";
        var offline = Read([browserAudio, browserAudio with { EndpointId = "hdmi" }]).Rows().ToArray();
        if (offline.Length != 2 || offline.Any(row => row.ConfiguredOutput != "Unavailable device" || row.Rule != "Fixed") ||
            offline.Single(row => row.ActualOutput == "Speakers").Status != "Using default" ||
            offline.Single(row => row.ActualOutput == "Monitor audio").Status != "Different output")
        {
            throw new InvalidOperationException("Keep both active streams and only confirm fallback on the observed default.");
        }
        if (Read([browserAudio]).OverviewRows().Single().Status != "Using default")
        {
            throw new InvalidOperationException("Flag a disconnected fixed device in the overview.");
        }

        exceptions.Clear();
        if (Read([browserAudio], other).Rows().Single().Status != "Waiting for window")
        {
            throw new InvalidOperationException("A temporarily hidden followed window must not select a different display.");
        }

        references.Clear();
        assignments.Clear();
        var unassigned = Read([browserAudio], video, other).Rows().Single();
        if (unassigned.Status != "No assignment" || unassigned.ConfiguredOutput != "—" ||
            Read([browserAudio]).Rows().Single().Status != "No window")
        {
            throw new InvalidOperationException("Distinguish a background session from windows with no assignment.");
        }

        var unknown = Read([new(42, "missing-output", 0)]).Rows().Single();
        if (unknown.ProcessId != 42 || unknown.Status != "App unavailable" || unknown.ActualOutput != "missing-output")
        {
            throw new InvalidOperationException("An unreadable process must keep its PID and observed endpoint without routing.");
        }
        var unreadable = Read([new(42, "hdmi", 0), new(43, "speakers", 0)]).OverviewRows();
        if (unreadable.Select(app => app.Application).Distinct().Count() != 2 || SessionSnapshot.Empty.OverviewRows().Any())
        {
            throw new InvalidOperationException("Never merge unknown apps or keep a stale entry in an empty overview.");
        }

        outputs = [new("hdmi-b", "HDMI", true), new("hdmi-a", "HDMI", false)];
        assignments["monitor"] = "hdmi-a";
        var secondDevice = browserAudio with { EndpointId = "hdmi-b" };
        var duplicate = Read([secondDevice], video).Rows().Single();
        if (duplicate.ConfiguredOutput != "HDMI #1" || duplicate.ActualOutput != "HDMI #2" ||
            duplicate.Status != "Different output")
        {
            throw new InvalidOperationException("Identical device names must not hide a difference in endpoint IDs.");
        }
    }

    private static void CheckDeviceStartup(DesktopDisplay screen)
    {
        if (!SessionSnapshot.NoOutputs.WaitingForDevices || SessionSnapshot.Empty.WaitingForDevices)
            throw new InvalidOperationException("Idle playback and unavailable audio hardware are different states.");

        var assignments = new Dictionary<string, string?> { [screen.Key] = "hdmi" };
        var exceptions = new Dictionary<string, string?> { ["player.exe"] = "headphones" };
        var speakers = new AudioEndpoint("speakers", "Speakers", true);
        var hdmi = new AudioEndpoint("hdmi", "HDMI", false);
        SessionSnapshot Sample(params AudioEndpoint[] devices) => SessionSnapshot.Analyze(
            [new(1, "speakers", 0), new(2, "speakers", 0)],
            [new(new(100, 1, 1), screen.DeviceName, "Browser")], [screen], devices,
            pid => pid == 1 ? "browser.exe" : "player.exe", assignments, exceptions,
            new Dictionary<string, WindowIdentity>());

        var starting = Sample(hdmi);
        if (!starting.WaitingForDevices || starting.Apps[0].Target is not { } display ||
            !starting.CanApply(display) || starting.Apps[1].Target is not { } fixedOutput ||
            starting.CanApply(fixedOutput))
            throw new InvalidOperationException("Route to available outputs while waiting for a usable default.");

        var fallback = Sample(speakers);
        if (fallback.WaitingForDevices || fallback.Rows().Any(row => row.Status != "Using default") ||
            fallback.Apps.Any(app => app.Target is not { } target || !fallback.CanApply(target)))
            throw new InvalidOperationException("Both missing devices should fall back once Windows has a default.");

        var connected = Sample(hdmi, new("headphones", "Headphones", false));
        if (connected.WaitingForDevices || connected.Apps[0].Target?.EndpointId != "hdmi" ||
            connected.Apps[1].Target?.EndpointId != "headphones")
            throw new InvalidOperationException("Reconnect must recover display and fixed routes without a default.");

        exceptions["player.exe"] = null;
        if (!Sample(hdmi).WaitingForDevices || Sample(speakers).WaitingForDevices)
            throw new InvalidOperationException("An explicit default also waits for a usable device.");
    }
}
