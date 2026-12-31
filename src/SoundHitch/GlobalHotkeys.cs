using System.Runtime.InteropServices;

namespace SoundHitch;

internal sealed class GlobalHotkeys : NativeWindow, IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000;
    private static readonly nint MessageOnly = -3; // HWND_MESSAGE
    private readonly record struct Binding(Keys Chord, ShortcutAction Action);
    private Dictionary<int, Binding> active = new();
    private int lastId;
    private bool applying;
    private bool disposed;

    internal GlobalHotkeys() => CreateHandle(new CreateParams { Parent = MessageOnly });

    internal event Action<ShortcutAction>? Pressed;

    internal bool TryApply(IReadOnlyDictionary<ShortcutAction, Keys> bindings, Action commit, out Keys unavailable)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (applying) throw new InvalidOperationException("A shortcut change is already in progress.");

        unavailable = Keys.None;
        var pending = new Dictionary<int, Binding>(bindings.Count);
        bool remapped = false;
        applying = true;
        try
        {
            foreach (var (action, chord) in bindings)
            {
                var existing = active.FirstOrDefault(pair => pair.Value.Chord == chord);
                int id = existing.Key;
                if (id == 0)
                {
                    id = NextId();
                    if (!RegisterHotKey(Handle, id, Modifiers(chord) | ModNoRepeat, (uint)(chord & Keys.KeyCode)))
                    {
                        unavailable = chord;
                        return false;
                    }
                }
                else if (existing.Value.Action != action)
                {
                    remapped = true;
                }
                pending.Add(id, new Binding(chord, action));
            }

            commit();
            ObjectDisposedException.ThrowIf(disposed, this);
            // An already queued press of a reused chord must not fire its new action.
            if (remapped)
            {
                const uint remove = 1; // PM_REMOVE
                while (PeekMessageW(out _, Handle, WmHotkey, WmHotkey, remove)) { }
            }
            (active, pending) = (pending, active);
            return true;
        }
        finally
        {
            // On success release retired IDs. On failure release only the staged additions.
            foreach (int id in pending.Keys)
                if (!active.ContainsKey(id)) UnregisterHotKey(Handle, id);
            applying = false;
            if (disposed) ReleaseRegistrations();
        }
    }

    private int NextId()
    {
        // Application IDs end at 0xBFFF. Avoid immediately recycling a retired ID.
        do { lastId = lastId % 0xBFFF + 1; } while (active.ContainsKey(lastId));
        return lastId;
    }

    private static uint Modifiers(Keys chord) =>
        ((chord & Keys.Alt) != 0 ? 1u : 0u) |
        ((chord & Keys.Control) != 0 ? 2u : 0u) |
        ((chord & Keys.Shift) != 0 ? 4u : 0u);

    protected override void WndProc(ref Message message)
    {
        if (message.Msg != WmHotkey)
        {
            base.WndProc(ref message);
            return;
        }
        if (disposed || applying || !active.TryGetValue((int)message.WParam, out var binding)) return;

        uint data = (uint)message.LParam;
        if (data >> 16 == (uint)(binding.Chord & Keys.KeyCode) &&
            (data & 0xFFFF & ~ModNoRepeat) == Modifiers(binding.Chord))
            Pressed?.Invoke(binding.Action);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Pressed = null;
        if (!applying) ReleaseRegistrations();
    }

    private void ReleaseRegistrations()
    {
        foreach (int id in active.Keys) UnregisterHotKey(Handle, id);
        active.Clear();
        DestroyHandle();
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool UnregisterHotKey(nint window, int id);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool PeekMessageW(out NativeMessage message, nint window, uint first, uint last, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public nint Window;
        public uint Message;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int X, Y;
        public uint Private;
    }
}
