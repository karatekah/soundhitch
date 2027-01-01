using System.Runtime.InteropServices;
using SoundHitch;

internal static class RoutingRecoveryChecks
{
    private static readonly string App = Environment.ProcessPath!;
    private static readonly AudioEndpoint Speakers = new("speakers", "Speakers", true);
    private static readonly AudioEndpoint Headset = new("usb", "Headset", false);

    internal static void Run()
    {
        MoveAndReconnect();
        InterruptedSwitch(new COMException("Device disconnected."));
        InterruptedSwitch(new UnauthorizedAccessException("The Windows mixer is unavailable."));
        InterruptedSwitch(new InvalidComObjectException("The audio service restarted."));
        SessionNotReady();
        ManualSelection();
        InterruptedProfileChange();
        Console.WriteLine("Multi-display, audio device and profile recovery checks passed.");
    }

    private static void MoveAndReconnect()
    {
        var mixer = new TestMixer();
        using var router = new DesktopRouter(mixer);
        var laptop = new DesktopDisplay("panel", @"\\.\DISPLAY1", true, new(0, 0, 1920, 1080));
        var dock = new DesktopDisplay("dock", @"\\.\DISPLAY2", false, new(1920, 0, 1920, 1080));
        var left = new DesktopWindow(new(101, 1, 10), laptop.DeviceName, "Left");
        var right = new DesktopWindow(new(102, 1, 10), dock.DeviceName, "Right");
        var assignments = new Dictionary<string, string?> { ["panel"] = "speakers", ["dock"] = "usb" };
        var exceptions = new Dictionary<string, string?>();
        var references = new Dictionary<string, WindowIdentity>();
        AudioEndpoint[] outputs = [Speakers, Headset];
        SessionSnapshot Read(params DesktopWindow[] windows) => SessionSnapshot.Analyze(
            [new((uint)Environment.ProcessId, "speakers", 0)], windows, [laptop, dock], outputs,
            _ => App, assignments, exceptions, references);

        router.Update(Read(left));
        router.Update(Read(left));
        Check(mixer.BothOn("speakers"), "A stable window should follow its display.");
        router.Update(Read(right));
        Check(mixer.BothOn("speakers"), "One sample while moving must not change outputs.");
        Check(router.Update(Read(left, right)).SharedAcrossDisplays && mixer.BothOn("speakers"),
            "Ambiguous windows must keep the previous output.");
        references[App] = right.Identity;
        router.Update(Read(left, right));
        router.Update(Read(left, right));
        Check(mixer.BothOn("usb"), "Following one window should resolve the conflict.");

        outputs = [Speakers with { IsDefault = false }];
        var noDefault = Read(right);
        router.Update(noDefault);
        Check(noDefault.WaitingForDevices && mixer.BothOn("usb"), "Wait for a usable default on disconnect.");
        outputs = [Speakers];
        router.Update(Read(right));
        router.Update(Read(right));
        Check(mixer.BothOn(null) && Read(right).Rows().Single().Status == "Using default",
            "An unavailable headset should temporarily follow the Windows default.");
        router.Update(SessionSnapshot.NoOutputs);
        outputs = [Speakers, Headset];
        router.Update(Read(right));
        Check(mixer.BothOn(null), "A disconnected display must be confirmed again.");
        router.Update(Read(right));
        Check(mixer.BothOn("usb") && assignments["dock"] == "usb", "Reconnecting must recover the saved output.");
        router.ChangeProfile();
        references.Clear();
        exceptions[App] = "speakers";
        router.Update(Read(left, right));
        Check(mixer.BothOn("speakers"), "A fixed output in another profile must take effect immediately.");
        Check(router.Restore() == 0 && mixer.BothOn(null), "Exit must restore the pre-profile output.");
    }

    private static SessionSnapshot Fixed(string? endpoint, params AudioEndpoint[] outputs) =>
        SessionSnapshot.Analyze([new((uint)Environment.ProcessId, "speakers", 0)], [], [], outputs, _ => App,
            new Dictionary<string, string?>(), new Dictionary<string, string?> { [App] = endpoint },
            new Dictionary<string, WindowIdentity>());

    private static void SessionNotReady()
    {
        var mixer = new TestMixer { NotReady = true };
        using var router = new DesktopRouter(mixer);
        var usb = Fixed("usb", Speakers, Headset);
        Check(!router.Update(usb).Complete && mixer.BothOn(null),
            "An audio PID not yet accepted by Windows must not interrupt other work.");
        mixer.NotReady = false;
        Check(router.Update(usb).Complete && mixer.BothOn("usb"),
            "Retry a new audio session once Windows accepts its PID.");
    }

    private static void InterruptedSwitch(Exception failure)
    {
        var mixer = new TestMixer();
        using var router = new DesktopRouter(mixer);
        var connected = Fixed("usb", Speakers, Headset);
        Check(router.Update(connected).Complete && mixer.BothOn("usb"), "Initial headset routing failed.");
        mixer.NextMultimediaFailure = failure;
        Check(!router.Update(Fixed("usb", Speakers)).Complete, "Report an interrupted fallback to default.");
        Check(router.Update(connected).Complete && mixer.BothOn("usb"),
            "Reconnecting after a partial switch must repair both Windows audio roles.");
        Check(router.Restore() == 0 && mixer.BothOn(null), "Exit must restore original preferences.");
    }

    private static void ManualSelection()
    {
        var mixer = new TestMixer();
        using var router = new DesktopRouter(mixer);
        router.Update(Fixed("usb", Speakers, Headset));
        uint pid = (uint)Environment.ProcessId;
        string manual = AudioPolicy.DevicePath("manual");
        mixer.SetPreference(pid, 1, manual);
        router.Update(Fixed("speakers", Speakers, Headset));
        Check(mixer.GetPreference(pid, 0) == AudioPolicy.DevicePath("usb") && mixer.GetPreference(pid, 1) == manual,
            "A manual multimedia change must stop routing before the console role is changed.");
        Check(router.Restore() == 0 && mixer.GetPreference(pid, 0) == null && mixer.GetPreference(pid, 1) == manual,
            "Exit must leave the user's manual selection intact.");
    }

    private static void InterruptedProfileChange()
    {
        var mixer = new TestMixer();
        using var router = new DesktopRouter(mixer);
        var usb = Fixed("usb", Speakers, Headset);
        router.Update(usb);
        router.ChangeProfile();
        router.Update(SessionSnapshot.NoOutputs);
        Check(mixer.BothOn("usb"), "Wait for devices before releasing the old profile.");
        mixer.NextMultimediaFailure = new COMException("Audio service unavailable.");
        Check(!router.Update(SessionSnapshot.Empty).Complete, "Report a failed profile restore.");
        Check(router.Update(SessionSnapshot.Empty).Complete && mixer.BothOn(null),
            "Retry interrupted restoration after Windows recovers, even if playback stopped.");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    // Exercise real process matching and routing without writing to the Windows mixer.
    private sealed class TestMixer : IAudioPreferences
    {
        private readonly string?[] roles = new string?[2];
        internal bool NotReady { get; set; }
        internal Exception? NextMultimediaFailure { get; set; }
        internal bool BothOn(string? id) => roles.All(value => value == (id == null ? null : AudioPolicy.DevicePath(id)));

        public string? GetPreference(uint processId, int role) =>
            NotReady ? throw new ArgumentException("Audio PID not yet available.") : roles[role];
        public void SetPreference(uint processId, int role, string? devicePath)
        {
            if (role == 1 && NextMultimediaFailure is { } error)
            {
                NextMultimediaFailure = null;
                throw error;
            }
            roles[role] = devicePath;
        }
        public void Dispose() { }
    }
}
