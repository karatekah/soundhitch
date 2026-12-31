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
    private WindowChangeMonitor? windows;
    private CoreAudio.AudioNotifications? audio;
    private SampleSchedule? schedule;
    private bool routing;
    private bool liveView;
    private bool sampling;
    private volatile bool disposed;
    private int posted;

    internal RoutingSampler(Func<bool> sample)
    {
        this.sample = sample;
        dispatcher.CreateControl();
        timer.Tick += OnTick;
    }

    internal void Configure(bool active, bool visible)
    {
        if (disposed || (routing == active && liveView == visible)) return;
        routing = active;
        liveView = visible;
        if (!active && !visible)
        {
            Stop();
            return;
        }
        if (schedule == null)
        {
            schedule = new SampleSchedule();
            windows = new WindowChangeMonitor(Changed);
            audio = new CoreAudio.AudioNotifications(Changed);
            SystemEvents.DisplaySettingsChanged += DisplayChanged;
            SystemEvents.PowerModeChanged += PowerChanged;
        }
        Refresh();
    }

    internal void Refresh() => Arm(1);

    private void DisplayChanged(object? sender, EventArgs e) => Changed();
    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) Changed();
    }

    // Core Audio can signal on a worker thread. Only the UI thread touches the
    // timer, the router and the session views, including during shutdown.
    private void Changed()
    {
        if (disposed || Interlocked.Exchange(ref posted, 1) != 0) return;
        try
        {
            dispatcher.BeginInvoke(() =>
            {
                Interlocked.Exchange(ref posted, 0);
                Arm(20);
            });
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
        if (schedule == null) return;
        schedule = null;
        timer.Stop();
        SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        SystemEvents.PowerModeChanged -= PowerChanged;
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
