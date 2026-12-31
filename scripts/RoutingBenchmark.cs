// Compiled only in the isolated build made by Measure-Routing.ps1.
using System.Diagnostics;
using System.Media;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace SoundHitch;

internal sealed partial class TrayApplication
{
    internal static TrayApplication ForMeasurement() => new TrayApplication(true);
    internal void ToggleForMeasurement() => ToggleRouting();
}

internal static class RoutingBenchmark
{
    private static int samples, helperPid;
    private static string? expectedDisplay;
    private static bool? expectedAudio;
    private static TaskCompletionSource? observed;
    private const int Play = 0x8001, Stop = 0x8002;

    internal static void Decision(string path, string? display)
    {
        if (expectedDisplay != null && expectedDisplay == display &&
            StringComparer.OrdinalIgnoreCase.Equals(path, Environment.ProcessPath))
            observed?.TrySetResult();
    }

    internal static void Sample(IEnumerable<AudioSession> sessions)
    {
        samples++;
        if (expectedAudio is bool expected && sessions.Any(s => s.ProcessId == helperPid) == expected)
            observed?.TrySetResult();
    }

    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        if (args is ["player"])
        {
            using var player = new Player();
            Application.Run(player);
            return 0;
        }

        var displays = DisplayCatalog.GetDisplays().Take(2).ToArray();
        var directory = Path.Combine(AppContext.BaseDirectory, "SoundHitch");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "outputs.json"),
            JsonSerializer.Serialize(displays.ToDictionary(d => d.Key, d => (string?)null)));
        using var app = TrayApplication.ForMeasurement();
        using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "player")
            { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true })!;
        helperPid = child.Id;
        int result = 1;
        try
        {
            nint hwnd = (nint)long.Parse(child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)).Result!);
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            async void Measure(object? sender, EventArgs e)
            {
                Application.Idle -= Measure;
                try
                {
                    app.ToggleForMeasurement();
                    await Run(args[0], int.Parse(args[1]), hwnd, displays);
                    app.ToggleForMeasurement();
                    samples = 0;
                    await Task.Delay(200);
                    PostMessageW(hwnd, Stop, 0, 0);
                    await Task.Delay(3000);
                    if (samples != 0) throw new InvalidOperationException("Routing still polling when paused.");
                    Console.WriteLine("Paused in tray with playback ending: 0 samples.");
                    expectedAudio = false;
                    observed = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    app.ToggleForMeasurement();
                    await observed.Task.WaitAsync(TimeSpan.FromSeconds(3));
                    Console.WriteLine("Routing resumed on demand.");
                    result = 0;
                }
                catch (Exception error) { Console.Error.WriteLine(error); }
                finally { app.ExitThread(); }
            }
            Application.Idle += Measure;
            Application.Run(app);
        }
        finally
        {
            if (!child.HasExited)
            {
                child.CloseMainWindow();
                if (!child.WaitForExit(1500)) child.Kill();
            }
        }
        return result;
    }

    private static async Task Run(string revision, int seconds, nint hwnd, DesktopDisplay[] displays)
    {
        async Task<double> Observe(Action trigger)
        {
            observed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var start = Stopwatch.GetTimestamp();
            trigger();
            await observed.Task.WaitAsync(TimeSpan.FromSeconds(8));
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        expectedAudio = true;
        await Observe(() => PostMessageW(hwnd, Play, 0, 0));
        expectedAudio = null;
        await Task.Delay(3000);
        using var process = Process.GetCurrentProcess();
        samples = 0;
        var cpu = process.TotalProcessorTime;
        long allocated = GC.GetTotalAllocatedBytes(true);
        var start = Stopwatch.GetTimestamp();
        await Task.Delay(seconds * 1000);
        double elapsed = Stopwatch.GetElapsedTime(start).TotalSeconds;
        double cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
        long bytes = GC.GetTotalAllocatedBytes(true) - allocated;
        Console.WriteLine($"{revision} stable: {elapsed:F2}s, {samples} scans, {cpuMs:F1} CPU ms, {cpuMs / elapsed / 10:F3}% of one core, {bytes / elapsed:F0} managed bytes/s");

        if (displays.Length == 2)
        {
            var moves = new List<double>();
            for (int i = 1; i <= 10; i++)
            {
                await Task.Delay(220 + i * 19);
                var target = displays[i % 2];
                expectedDisplay = target.Key;
                moves.Add(await Observe(() =>
                {
                    if (!SetWindowPos(hwnd, 0, target.Bounds.X + 60, target.Bounds.Y + 60, 0, 0, 0x15))
                        throw new InvalidOperationException("Cannot move test window.");
                }));
                expectedDisplay = null;
            }
            Report("move to route decision", moves);
        }

        var audio = new List<double>();
        for (int i = 0; i < 10; i++)
        {
            await Task.Delay(260 + i * 17);
            bool playing = i % 2 == 1;
            expectedAudio = playing;
            audio.Add(await Observe(() => PostMessageW(hwnd, playing ? Play : Stop, 0, 0)));
            expectedAudio = null;
        }
        Report("play/stop to session detection", audio);
    }

    private static void Report(string label, List<double> values)
    {
        Console.WriteLine($"{label} ms: {string.Join(", ", values.Select(t => t.ToString("F1")))}");
        values.Sort();
        Console.WriteLine($"median {(values[4] + values[5]) / 2:F1} ms, max {values[^1]:F1} ms");
    }

    private sealed class Player : Form
    {
        private readonly SoundPlayer sound;
        protected override bool ShowWithoutActivation => true;
        internal Player()
        {
            Text = "SoundHitch silent routing benchmark";
            Opacity = 0;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(200, 100);
            Location = DisplayCatalog.GetDisplays()[0].Bounds.Location;
            using var data = new MemoryStream();
            using var writer = new BinaryWriter(data);
            writer.Write("RIFF"u8); writer.Write(96036); writer.Write("WAVEfmt "u8);
            writer.Write(16); writer.Write((short)1); writer.Write((short)1);
            writer.Write(48000); writer.Write(96000); writer.Write((short)2); writer.Write((short)16);
            writer.Write("data"u8); writer.Write(96000); writer.Write(new byte[96000]);
            sound = new SoundPlayer(new MemoryStream(data.ToArray()));
            sound.Load();
            Shown += (_, _) => Console.WriteLine((long)Handle);
            FormClosed += (_, _) => { sound.Stop(); sound.Dispose(); };
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Play) sound.PlayLooping();
            else if (m.Msg == Stop) sound.Stop();
            else base.WndProc(ref m);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")]
    private static extern bool PostMessageW(nint window, int message, nint wParam, nint lParam);
}
