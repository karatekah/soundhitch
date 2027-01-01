// Built only by Measure-Routing.ps1 -VerifyOutput. Never starts the tray app.
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SoundHitch;

internal static class LiveRouting
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        if (args is ["player"])
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            using var form = new PlayerWindow();
            using var stream = new CoreAudio.SilentStream();
            using var timer = new System.Windows.Forms.Timer { Interval = 80 };
            timer.Tick += (_, _) => stream.Fill();
            form.Shown += (_, _) =>
            {
                stream.Fill();
                Console.WriteLine((long)form.Handle);
                timer.Start();
            };
            try { Application.Run(form); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
        }
        if (args is not ["--verify-output", var name]) return 2;
        var displays = DisplayCatalog.GetDisplays();
        var outputs = CoreAudio.ListOutputs();
        var source = outputs.SingleOrDefault(output => output.IsDefault);
        var matches = outputs.Where(output => string.Equals(output.Name, name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (displays.Length < 2 || source == null || matches.Length != 1 || matches[0].IsDefault)
        {
            Console.Error.WriteLine("Select one non-default output by name and connect two displays.");
            return 2;
        }

        string path = Path.Combine(AppContext.BaseDirectory, $"SilentPlayer-{Guid.NewGuid():N}.exe");
        File.Copy(Environment.ProcessPath!, path);
        using var player = Process.Start(new ProcessStartInfo(path, "player")
            { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true })!;
        try
        {
            nint window = (nint)long.Parse(player.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)).Result!);
            Verify(player, path, window, displays, source, matches[0]);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
        finally
        {
            if (!player.HasExited)
            {
                player.CloseMainWindow();
                if (!player.WaitForExit(2000)) player.Kill();
            }
        }
    }

    private static void Verify(Process player, string path, nint window, DesktopDisplay[] displays,
        AudioEndpoint source, AudioEndpoint target)
    {
        var rules = new Dictionary<string, string?> { [displays[0].Key] = null, [displays[1].Key] = target.Id };
        var exceptions = new Dictionary<string, string?>();
        uint pid = (uint)player.Id;
        using var policy = new AudioPolicy();
        string?[] Preferences() => [policy.GetPreference(pid, 0), policy.GetPreference(pid, 1)];
        using var router = new DesktopRouter();
        void WaitFor(AudioEndpoint endpoint, bool route)
        {
            var timer = Stopwatch.StartNew();
            bool requested = false;
            while (!player.HasExited && timer.Elapsed < TimeSpan.FromSeconds(10))
            {
                var snapshot = router.ReadSessions(rules, exceptions);
                // Limit all policy writes to the child process at the unique test path.
                var app = snapshot.Apps.SingleOrDefault(a => string.Equals(a.Path, path, StringComparison.OrdinalIgnoreCase)
                    && a.Sessions.All(session => session.ProcessId == pid));
                if (app != null)
                {
                    if ((!route || requested) && app.Sessions.All(session => session.EndpointId == endpoint.Id))
                    {
                        Console.WriteLine($"Silent player on {endpoint.Name} after {timer.ElapsedMilliseconds} ms.");
                        return;
                    }
                    if (route && !requested && app.Target?.EndpointId == target.Id)
                    {
                        var childOnly = new SessionSnapshot([app], new Dictionary<string, DesktopDisplay>(), [source, target]);
                        if (!router.Update(childOnly).Complete) throw new IOException("Player routing failed.");
                        if (!router.NeedsConfirmation)
                        {
                            if (!Preferences().All(id => string.Equals(id, AudioPolicy.DevicePath(target.Id), StringComparison.OrdinalIgnoreCase)))
                                throw new IOException("Windows did not persist the player preferences.");
                            requested = true;
                            Console.WriteLine("Both Windows roles select the target device.");
                        }
                    }
                }
                Thread.Sleep(80);
            }
            throw new TimeoutException($"Player did not reach {endpoint.Name}.");
        }

        WaitFor(source, false);
        var before = Preferences();
        if (before.Any(value => value != null)) throw new InvalidOperationException("Unexpected existing player preferences.");
        try
        {
            var bounds = displays[1].Bounds;
            if (!SetWindowPos(window, 0, bounds.X + 60, bounds.Y + 60, 0, 0, 0x15))
                throw new IOException("Could not move the silent player.");
            WaitFor(target, true);
        }
        finally
        {
            if (router.Restore() != 0 || !Preferences().SequenceEqual(before))
                throw new IOException("Could not restore both test player preferences.");
            Console.WriteLine("Original console and multimedia preferences verified.");
        }
        WaitFor(source, false);
    }

    private sealed class PlayerWindow : Form
    {
        protected override bool ShowWithoutActivation => true;

        internal PlayerWindow()
        {
            Text = "Silent output check";
            Opacity = 0;
            Size = new(200, 100);
            StartPosition = FormStartPosition.Manual;
            Location = DisplayCatalog.GetDisplays()[0].Bounds.Location;
        }
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}

internal static partial class CoreAudio
{
    // This process only knows the default endpoint reported by Windows. It never
    // receives a device ID from the parent and never changes its own preferences.
    internal sealed class SilentStream : IDisposable
    {
        private readonly IDeviceEnumerator devices = (IDeviceEnumerator)new DeviceEnumerator();
        private string? current;
        private IAudioClient? client;
        private IAudioRenderClient? render;
        private uint capacity;

        internal void Fill()
        {
            Marshal.ThrowExceptionForHR(devices.GetDefaultAudioEndpoint(Render, ConsoleRole, out var device));
            try
            {
                device.GetId(out string id);
                if (id != current)
                {
                    Close();
                    Guid iid = typeof(IAudioClient).GUID;
                    device.Activate(in iid, 1, 0, out var audio);
                    client = (IAudioClient)audio;
                    client.GetMixFormat(out var format);
                    try { client.Initialize(0, 0, 5_000_000, 0, format, 0); }
                    finally { Marshal.FreeCoTaskMem(format); }
                    client.GetBufferSize(out capacity);
                    iid = typeof(IAudioRenderClient).GUID;
                    client.GetService(in iid, out var service);
                    render = (IAudioRenderClient)service;
                    current = id;
                    client.Start();
                }
                client!.GetCurrentPadding(out uint pending);
                if (pending >= capacity) return;
                render!.GetBuffer(capacity - pending, out _);
                render.ReleaseBuffer(capacity - pending, 2); // AUDCLNT_BUFFERFLAGS_SILENT
            }
            finally { Marshal.ReleaseComObject(device); }
        }

        private void Close()
        {
            if (render != null) Marshal.ReleaseComObject(render);
            if (client != null) Marshal.ReleaseComObject(client);
            render = null;
            client = null;
            current = null;
        }

        public void Dispose()
        {
            Close();
            Marshal.ReleaseComObject(devices);
        }
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        void Initialize(int mode, uint flags, long duration, long period, nint format, nint session);
        void GetBufferSize(out uint frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out uint frames);
        void IsFormatSupported(int mode, nint format, out nint closest);
        void GetMixFormat(out nint format);
        void GetDevicePeriod(out long normal, out long minimum);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(nint handle);
        void GetService(in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioRenderClient
    {
        void GetBuffer(uint frames, out nint data);
        void ReleaseBuffer(uint frames, uint flags);
    }
}
