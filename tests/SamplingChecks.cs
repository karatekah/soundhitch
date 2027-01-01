using SoundHitch;
using Microsoft.Win32;
using System.Diagnostics;
using System.Windows.Forms;

internal static class SamplingChecks
{
    internal static void Run()
    {
        Check(string.Equals(DesktopRouter.ReadImagePath(Environment.ProcessId), Environment.ProcessPath,
            StringComparison.OrdinalIgnoreCase), "Fast executable discovery must identify the running process.");
        Check(DesktopRouter.ReadImagePath(int.MaxValue) == null, "An exited process should be skipped.");

        var schedule = new SampleSchedule();
        int background = SampleSchedule.NextDelay(confirm: false, liveView: false, subscribed: true);
        int visible = SampleSchedule.NextDelay(false, true, true);
        int fallback = SampleSchedule.NextDelay(false, false, false);
        int confirm = SampleSchedule.NextDelay(true, false, true);
        Check(background >= 2000 && visible < background, "Idle routing should back off.");
        Check(fallback < visible && fallback <= 500, "Missing Windows notifications require a faster fallback.");
        Check(confirm <= 100 && SampleSchedule.NextDelay(true, false, false) == confirm,
            "A changed display requires prompt confirmation even if hooks are unavailable.");
        Check(schedule.Request(0, background) == background, "Schedule the initial safety check.");
        Check(schedule.Request(500, 30) == 30, "An event should advance a pending safety check.");
        Check(schedule.Request(501, 30) == 0 && schedule.Request(510, visible) == 0,
            "A burst must not postpone the first event.");
        schedule.Started(530);
        int wait = schedule.Request(531, 1);
        Check(wait > 1 && wait <= 100, "Bound the scan rate during a burst.");
        Check(schedule.Request(539, background) == 0, "A safety check must preserve the queued event.");
        schedule.Started(530 + 1 + wait);
        Check(schedule.Request(700, background) == background, "Return to idle after an event.");

        // A fictitious process cannot change the real Windows mixer.
        using var router = new DesktopRouter();
        SessionSnapshot On(string? display) => new(
            [new AppSessions("unused.exe", [new AudioSession(int.MaxValue, "speakers", 0)], [display],
                new DesktopRouter.OutputTarget("speakers", display), false, false)],
            new Dictionary<string, DesktopDisplay>(), [new AudioEndpoint("speakers", "Speakers", true)]);
        router.Update(On("A"));
        Check(router.NeedsConfirmation, "Confirm the first display sample.");
        router.Update(On("B"));
        Check(router.NeedsConfirmation, "Crossing a display restarts confirmation.");
        router.Update(On("B"));
        Check(!router.NeedsConfirmation, "Stable routing must not keep sampling at high frequency.");
        router.ResetSamples();
        router.Update(On("B"));
        Check(router.NeedsConfirmation, "Rule changes invalidate the previous sample.");
        router.Update(SessionSnapshot.Empty);
        Check(!router.NeedsConfirmation, "Ended playback cancels confirmation.");
        router.Update(On(null));
        Check(!router.NeedsConfirmation, "A fixed output does not depend on display stability.");
        CheckSamplerLifecycle();
        CheckResume(On("B"));
        Console.WriteLine("Event scheduling and display confirmation checks passed.");
    }

    private static void CheckSamplerLifecycle()
    {
        int reads = 0;
        using var sampler = new RoutingSampler(() => ++reads == 1, () => { });
        sampler.Configure(active: true, visible: false);
        PumpUntil(() => reads >= 2);
        Check(reads >= 2, "Routing in the tray should read and confirm.");
        sampler.Refresh();
        sampler.Configure(active: false, visible: false);
        int paused = reads;
        sampler.Refresh();
        PumpUntil(() => reads > paused, 350);
        Check(reads == paused, "Pausing in the tray must cancel both queued and new reads.");
        sampler.Configure(active: false, visible: true);
        PumpUntil(() => reads > paused);
        Check(reads > paused, "Opening a live view while paused should restart read-only monitoring.");
        sampler.Configure(active: false, visible: false);
        sampler.Configure(active: true, visible: false);
        sampler.Dispose();
        int stopped = reads;
        PumpUntil(() => reads > stopped, 150);
        Check(reads == stopped, "Closing the app must cancel queued reads.");
    }

    private static void CheckResume(SessionSnapshot screen)
    {
        using var router = new DesktopRouter();
        router.Update(screen);
        var confirmations = new List<bool>();
        using var sampler = new RoutingSampler(() =>
        {
            router.Update(screen);
            confirmations.Add(router.NeedsConfirmation);
            return router.NeedsConfirmation;
        }, router.ResetSamples);
        sampler.Configure(active: true, visible: false);
        sampler.PowerChanged(sampler, new PowerModeChangedEventArgs(PowerModes.Suspend));
        sampler.Refresh();
        PumpUntil(() => confirmations.Count > 0, 200);
        Check(confirmations.Count == 0, "Suspend must cancel a pending read.");
        sampler.PowerChanged(sampler, new PowerModeChangedEventArgs(PowerModes.Resume));
        PumpUntil(() => confirmations.Count >= 2);
        Check(confirmations is [true, false, ..], "Resume must require two fresh display samples.");
        sampler.Configure(active: false, visible: false);
        confirmations.Clear();
        sampler.PowerChanged(sampler, new PowerModeChangedEventArgs(PowerModes.Resume));
        PumpUntil(() => confirmations.Count > 0, 200);
        Check(confirmations.Count == 0, "A delayed resume signal must not start paused background routing.");
    }

    private static void PumpUntil(Func<bool> done, int timeout = 3000)
    {
        var clock = Stopwatch.StartNew();
        while (!done() && clock.ElapsedMilliseconds < timeout)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
