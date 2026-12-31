using System.Runtime.InteropServices;

namespace SoundHitch;

internal static partial class CoreAudio
{
    internal sealed class AudioNotifications : IDisposable
    {
        private readonly AutoResetEvent wake = new(false);
        private volatile Action? changed;
        private volatile bool available;
        private int rebuild;

        internal AudioNotifications(Action changed)
        {
            this.changed = changed;
            var worker = new Thread(Run) { IsBackground = true, Name = "SoundHitch audio events" };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
        }

        internal bool Available => available && changed != null;

        public void Dispose()
        {
            changed = null;
            Signal();
        }

        // Called on Core Audio threads. Never wait, enumerate or unregister inside a callback.
        private void Signal(bool reconnect = false)
        {
            if (reconnect) Interlocked.Exchange(ref rebuild, 1);
            try { wake.Set(); }
            catch (ObjectDisposedException) { } // Late callback during shutdown.
        }

        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(nint reserved, uint options);

        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();

        private void Run()
        {
            int result = CoInitializeEx(0, 0); // COINIT_MULTITHREADED
            try
            {
                if (result < 0) return;
                var listener = new Listener(this);
                while (changed != null)
                {
                    try
                    {
                        Interlocked.Exchange(ref rebuild, 0);
                        using var watch = new Subscriptions();
                        watch.Connect(listener);
                        Publish(true);
                        // Renew after long quiet periods in case the Windows audio service restarted.
                        while (changed != null && wake.WaitOne(TimeSpan.FromMinutes(1)))
                        {
                            if (changed == null) break;
                            // Wake the router immediately. Batch only the more expensive
                            // subscription rebuild when devices or sessions come and go.
                            Publish(true);
                            if (Volatile.Read(ref rebuild) != 0)
                            {
                                Thread.Sleep(20);
                                wake.WaitOne(0);
                                break;
                            }
                        }
                    }
                    catch (Exception error) when (IsAudioError(error))
                    {
                        if (available) Publish(false);
                        wake.Reset();
                        if (changed != null) wake.WaitOne(3000);
                    }
                }
            }
            finally
            {
                available = false;
                if (result >= 0) CoUninitialize();
                wake.Dispose();
            }
        }

        private void Publish(bool connected)
        {
            available = connected;
            try { changed?.Invoke(); }
            catch (InvalidOperationException) { } // UI handle was disposed during shutdown.
        }

        private static bool IsAudioError(Exception error) => error is COMException or InvalidComObjectException
            or InvalidCastException or ArgumentException or UnauthorizedAccessException or InvalidOperationException
            or IOException or NotSupportedException;

        private sealed class Subscriptions : IDisposable
        {
            // Track each successful step so partial registration also unwinds in reverse order.
            private readonly Stack<Action> cleanup = new();

            internal void Connect(Listener listener)
            {
                nint endpoints = Callback<IMMNotificationClient>(listener);
                nint created = Callback<IAudioSessionNotification>(listener);
                nint states = Callback<IAudioSessionEvents>(listener);
                var devices = (IDeviceEnumerator)new DeviceEnumerator();
                cleanup.Push(() => Marshal.ReleaseComObject(devices));
                devices.RegisterEndpointNotificationCallback(endpoints);
                cleanup.Push(() => devices.UnregisterEndpointNotificationCallback(endpoints));
                foreach (var device in EnumerateOutputs(devices))
                {
                    var id = typeof(ISessionManager).GUID;
                    device.Activate(in id, 1, 0, out object instance);
                    var manager = Retain<ISessionManager>(instance);
                    manager.RegisterSessionNotification(created);
                    cleanup.Push(() => manager.UnregisterSessionNotification(created));
                    manager.GetSessionEnumerator(out var sessions);
                    try
                    {
                        // GetCount arms new-session events, even when the endpoint is idle.
                        sessions.GetCount(out int count);
                        for (int i = 0; i < count; i++)
                        {
                            sessions.GetSession(i, out object entry);
                            var control = Retain<ISessionControl>(entry);
                            control.GetState(out int state);
                            if (state == 2) continue; // Expired. Inactive sessions can resume.
                            control.RegisterAudioSessionNotification(states);
                            cleanup.Push(() => control.UnregisterAudioSessionNotification(states));
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(sessions);
                    }
                }
            }

            private nint Callback<T>(Listener listener)
            {
                // IMMDeviceEnumerator borrows its callback pointer without adding a reference.
                nint pointer = Marshal.GetComInterfaceForObject<Listener, T>(listener);
                cleanup.Push(() => Marshal.Release(pointer));
                return pointer;
            }

            private T Retain<T>(object instance)
            {
                // Keep a private wrapper, independent of the sampler's short-lived RCWs.
                nint pointer = Marshal.GetIUnknownForObject(instance);
                try
                {
                    object owned = Marshal.GetUniqueObjectForIUnknown(pointer);
                    cleanup.Push(() => Marshal.ReleaseComObject(owned));
                    return (T)owned;
                }
                finally
                {
                    Marshal.Release(pointer);
                    Marshal.ReleaseComObject(instance);
                }
            }

            public void Dispose()
            {
                while (cleanup.TryPop(out var release))
                {
                    try { release(); }
                    catch (Exception error) when (IsAudioError(error)) { } // Endpoint already gone.
                }
            }
        }

        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        private sealed class Listener(AudioNotifications owner) : IMMNotificationClient, IAudioSessionNotification, IAudioSessionEvents
        {
            public void OnDeviceStateChanged(nint device, uint state) => owner.Signal(true);
            public void OnDeviceAdded(nint device) => owner.Signal(true);
            public void OnDeviceRemoved(nint device) => owner.Signal(true);
            public void OnDefaultDeviceChanged(int flow, int role, nint device)
            {
                if (flow == Render && role == ConsoleRole) owner.Signal();
            }

            public void OnPropertyValueChanged(nint device, AudioPropertyKey key)
            {
                if (key.Id == 14) owner.Signal(); // PKEY_Device_FriendlyName
            }

            public void OnSessionCreated(nint session) => owner.Signal(true);
            public void OnStateChanged(int state) => owner.Signal(state == 2);
            public void OnSessionDisconnected(int reason) => owner.Signal(true);
            public void OnDisplayNameChanged(nint name, nint context) { }
            public void OnIconPathChanged(nint path, nint context) { }
            public void OnSimpleVolumeChanged(float volume, int muted, nint context) { }
            public void OnChannelVolumeChanged(uint count, nint volumes, uint channel, nint context) { }
            public void OnGroupingParamChanged(nint grouping, nint context) { }
        }
    }
}

// Callback interfaces must be visible to COM. Unused pointer arguments are borrowed for the call only.
[StructLayout(LayoutKind.Sequential)]
public readonly record struct AudioPropertyKey(Guid FormatId, uint Id);

[ComVisible(true), Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMMNotificationClient
{
    void OnDeviceStateChanged(nint device, uint state);
    void OnDeviceAdded(nint device);
    void OnDeviceRemoved(nint device);
    void OnDefaultDeviceChanged(int flow, int role, nint device);
    void OnPropertyValueChanged(nint device, AudioPropertyKey key);
}

[ComVisible(true), Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAudioSessionNotification
{
    void OnSessionCreated(nint session);
}

[ComVisible(true), Guid("24918ACC-64B3-37C1-8CA9-74A66E9957A8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAudioSessionEvents
{
    void OnDisplayNameChanged(nint name, nint context);
    void OnIconPathChanged(nint path, nint context);
    void OnSimpleVolumeChanged(float volume, int muted, nint context);
    void OnChannelVolumeChanged(uint count, nint volumes, uint channel, nint context);
    void OnGroupingParamChanged(nint grouping, nint context);
    void OnStateChanged(int state);
    void OnSessionDisconnected(int reason);
}
