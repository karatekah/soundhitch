using Microsoft.Win32;

namespace SoundHitch;

// Keep the earliest deadline. Repeated notifications must neither starve the
// first read nor cause a full scan for every event in a burst.
internal sealed class SampleSchedule
{
    private long due = long.MaxValue;
    private long earliest;

    internal int Request(long now, int delay)
    {
        long next = Math.Max(now + delay, earliest);
        if (due <= next) return 0;
        due = next;
        return (int)(next - now);
    }

    internal void Started(long now)
    {
        due = long.MaxValue;
        earliest = now + 80;
    }

    internal static int NextDelay(bool confirm, bool liveView, bool subscribed)
    {
        if (confirm) return 40; // At least 80 ms between starts, even after a fast first read.
        if (!subscribed) return 250;
        return liveView ? 1000 : 2500;
    }
}

internal sealed class RoutingSampler : IDisposable
{
    private readonly Control dispatcher = new();
    private readonly System.Windows.Forms.Timer timer = new();
    private readonly Func<bool> sample;
    private readonly Action resetSamples;
    private WindowChangeMonitor? windows;
    private CoreAudio.AudioNotifications? audio;
    private SampleSchedule? schedule;
    private bool routing;
    private bool liveView;
    private bool sampling;
    private volatile bool disposed;
    private int posted;

    internal RoutingSampler(Func<bool> sample, Action resetSamples)
    {
        this.sample = sample;
        this.resetSamples = resetSamples;
        dispatcher.CreateControl();
        timer.Tick += OnTick;
    }

    internal void Configure(bool active, bool visible)
    {
        if (disposed || (routing == active && liveView == visible)) return;
        bool listening = routing || liveView;
        routing = active;
        liveView = visible;
        if (!active && !visible)
        {
            Stop();
            return;
        }
        if (!listening)
        {
            SystemEvents.DisplaySettingsChanged += DisplayChanged;
            SystemEvents.PowerModeChanged += PowerChanged;
            StartMonitoring();
        }
        Refresh();
    }

    private void StartMonitoring()
    {
        schedule = new SampleSchedule();
        windows = new WindowChangeMonitor(Changed);
        audio = new CoreAudio.AudioNotifications(Changed);
    }

    internal void Refresh() => Arm(1);

    private void DisplayChanged(object? sender, EventArgs e) => Dispatch(() =>
    {
        if (schedule == null) return;
        resetSamples();
        Refresh();
    });

    internal void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode is not (PowerModes.Suspend or PowerModes.Resume)) return;
        Dispatch(() =>
        {
            if (disposed || (!routing && !liveView)) return;
            // Session subscriptions, monitor handles and pending timers can all
            // be stale on wake. Also handle a resume with no preceding suspend.
            StopMonitoring();
            resetSamples();
            if (e.Mode == PowerModes.Resume)
            {
                StartMonitoring();
                Refresh();
            }
        });
    }

    // Core Audio can signal on a worker thread. Only the UI thread touches the
    // timer, the router and the session views, including during shutdown.
    private void Changed()
    {
        if (disposed || Interlocked.Exchange(ref posted, 1) != 0) return;
        Post(() =>
        {
            Interlocked.Exchange(ref posted, 0);
            Arm(20);
        });
    }

    private void Dispatch(Action action)
    {
        if (disposed) return;
        if (dispatcher.InvokeRequired) Post(action);
        else action();
    }

    private void Post(Action action)
    {
        try
        {
            dispatcher.BeginInvoke(action);
        }
        catch (InvalidOperationException) when (disposed) { }
    }

    private void Arm(int delay)
    {
        if (schedule == null) return;
        int interval = schedule.Request(Environment.TickCount64, delay);
        if (interval == 0) return;
        timer.Stop();
        timer.Interval = interval;
        if (!sampling) timer.Start();
    }

    private void OnTick(object? sender, EventArgs args)
    {
        timer.Stop();
        if (schedule == null || sampling) return;
        schedule.Started(Environment.TickCount64);
        sampling = true;
        try
        {
            bool confirm = sample();
            bool subscribed = audio?.Available == true && windows?.Available == true;
            Arm(SampleSchedule.NextDelay(confirm, liveView, subscribed));
        }
        finally { sampling = false; }
        // COM may have pumped messages and queued an earlier read during sample().
        if (schedule != null) timer.Start();
    }

    private void Stop()
    {
        SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        SystemEvents.PowerModeChanged -= PowerChanged;
        StopMonitoring();
    }

    private void StopMonitoring()
    {
        if (schedule == null) return;
        schedule = null;
        timer.Stop();
        windows?.Dispose();
        windows = null;
        audio?.Dispose();
        audio = null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Stop();
        dispatcher.Dispose();
        timer.Dispose();
    }
}
