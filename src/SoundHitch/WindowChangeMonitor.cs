using System.Runtime.InteropServices;

namespace SoundHitch;

// Out-of-context callbacks run on the installing message loop. Dispose on that same thread.
internal sealed class WindowChangeMonitor : IDisposable
{
    private const uint Foreground = 0x0003;
    private const uint MoveSizeStart = 0x000A;
    private const uint MoveSizeEnd = 0x000B;
    private const uint MinimizeStart = 0x0016;
    private const uint MinimizeEnd = 0x0017;
    private const uint Destroy = 0x8001;
    private const uint Hide = 0x8003;
    private const uint LocationChange = 0x800B;
    private const uint NearestMonitor = 2;

    private readonly Action changed;
    private readonly WinEventProc callback;
    private readonly nint[] hooks;
    private readonly Dictionary<nint, nint> monitors = new();
    private readonly HashSet<nint> moving = new();
    private bool disposed;

    internal WindowChangeMonitor(Action changed)
    {
        this.changed = changed;
        // A destroy notification can arrive after the HWND is gone. Remember existing app windows too.
        foreach (var window in DesktopWindows.List())
        {
            nint handle = window.Identity.Handle;
            monitors[handle] = MonitorFromWindow(handle, NearestMonitor);
        }

        callback = OnWindowEvent;
        hooks =
        [
            Hook(Foreground, Foreground),
            Hook(MoveSizeStart, MoveSizeEnd),
            Hook(MinimizeStart, MinimizeEnd),
            Hook(Destroy, Hide), // DESTROY, SHOW, HIDE
            Hook(LocationChange, LocationChange)
        ];
        if (hooks.Contains(nint.Zero)) Dispose();
    }

    internal bool Available => !disposed;

    private nint Hook(uint first, uint last)
    {
        const uint outOfContext = 0;
        const uint skipOwnProcess = 2;
        return SetWinEventHook(first, last, 0, callback, 0, 0, outOfContext | skipOwnProcess);
    }

    private void OnWindowEvent(nint hook, uint type, nint window, int objectId, int childId, uint thread, uint time)
    {
        // OBJID_WINDOW / CHILDID_SELF only. Ignore caret, scrollbar and accessibility child activity.
        if (disposed || window == 0 || objectId != 0 || childId != 0) return;

        if (type is Hide or Destroy)
        {
            moving.Remove(window);
            if (!monitors.Remove(window)) return;
        }
        else
        {
            if (type == LocationChange && moving.Contains(window)) return;
            if (type == MoveSizeEnd) moving.Remove(window);
            if (!monitors.TryGetValue(window, out nint previous) && !IsAppWindow(window)) return;
            if (type == MoveSizeStart)
            {
                moving.Add(window);
                return;
            }

            // Keyboard shortcuts and programmatic moves can change screens without a move/size loop.
            nint current = MonitorFromWindow(window, NearestMonitor);
            if (current == 0 || (type == LocationChange && previous == current)) return;
            monitors[window] = current;
        }

        changed();
    }

    private static bool IsAppWindow(nint window)
    {
        const uint root = 2;
        const uint owner = 4;
        return GetAncestor(window, root) == window && GetWindow(window, owner) == 0 &&
            IsWindowVisible(window) && GetWindowTextLengthW(window) > 0;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (nint hook in hooks)
        {
            if (hook != 0) UnhookWinEvent(hook);
        }
        GC.KeepAlive(callback);
    }

    private delegate void WinEventProc(nint hook, uint type, nint window, int objectId, int childId, uint thread, uint time);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEventProc callback,
        uint processId, uint threadId, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(nint hook);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetAncestor(nint window, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetWindow(nint window, uint command);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetWindowTextLengthW(nint window);
}
