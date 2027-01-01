using SoundHitch;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class GlobalHotkeyChecks
{
    internal static void Run()
    {
        var available = new List<Keys>();
        try
        {
            using var probe = new GlobalHotkeys();
            for (var key = Keys.F11; key >= Keys.F1 && available.Count < 3; key--)
            {
                var chord = Keys.Control | Keys.Alt | Keys.Shift | key;
                if (probe.TryApply(Bind(chord), () => { }, out _)) available.Add(chord);
            }
        }
        catch (Exception error) when (error is Win32Exception or PlatformNotSupportedException
            or DllNotFoundException or EntryPointNotFoundException)
        {
            Console.WriteLine($"Native hotkey checks skipped. {error.Message}");
            return;
        }
        if (available.Count < 3)
        {
            Console.WriteLine("Native hotkey checks skipped. Fewer than three test shortcuts available.");
            return;
        }

        var (first, second, spare) = (available[0], available[1], available[2]);
        CheckQueuedPress(first);
        CheckProfileRecovery(first, second);
        CheckStartupConflict(first, second);
        using var other = new GlobalHotkeys();
        using (var owner = new GlobalHotkeys())
        {
            Apply(owner, first, second);
            ExpectConflict(other, first, first);
            Apply(owner, second, first);
            ExpectConflict(other, second, second);
            ExpectConflict(other, first, first);
            Apply(owner, first);
            Apply(other, second);

            // Acquiring the spare before the conflict must not leak it or release the original.
            ExpectConflict(owner, second, spare, second);
            CheckRollback(first, spare);
            try
            {
                owner.TryApply(Bind(spare), () => throw new IOException("Simulated save failure."), out _);
                throw new Exception("The hotkey transaction swallowed a failed commit.");
            }
            catch (IOException) { }
            CheckRollback(first, spare);
            Apply(owner, spare);
            Apply(other, first, second);
        }
        Apply(other, spare);
        Console.WriteLine("Native hotkey checks passed.");
    }

    private static void CheckQueuedPress(Keys chord)
    {
        using var owner = new GlobalHotkeys();
        var received = new List<ShortcutAction>();
        owner.Pressed += received.Add;
        var bindings = new Dictionary<ShortcutAction, Keys> { [ShortcutAction.NextProfile] = chord };
        void QueuePress()
        {
            // Only the test window receives this synthetic WM_HOTKEY. Its first binding has ID 1.
            const int controlAltShift = 7;
            int data = ((int)(chord & Keys.KeyCode) << 16) | controlAltShift;
            if (!PostMessageW(owner.Handle, 0x0312, 1, data))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        if (!owner.TryApply(bindings, QueuePress, out _)) throw new Exception("Could not register profile shortcut.");
        Application.DoEvents();
        if (received.Count != 0) throw new Exception("A press during Save escaped the shortcut dialog.");
        QueuePress();
        Application.DoEvents();
        if (received is not [ShortcutAction.NextProfile]) throw new Exception("Fresh profile shortcut was lost.");
    }

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool PostMessageW(nint window, uint message, nint wParam, nint lParam);

    private static void CheckProfileRecovery(Keys next, Keys previous)
    {
        var dir = Directory.CreateTempSubdirectory("SoundHitch-ProfileKeys-");
        try
        {
            var settings = new ShortcutSettings(true, new Dictionary<ShortcutAction, Keys>
            {
                [ShortcutAction.NextProfile] = next,
                [ShortcutAction.PreviousProfile] = previous
            });
            var profiles = ProfileStore.Load(dir.FullName, () => new RoutingProfile("Default", new(), new()));
            profiles.Create("Work");
            using (var initial = new ShortcutManager(dir.FullName, _ => { }))
            {
                if (initial.Save(settings) != null) throw new Exception("Saving profile shortcuts failed.");
            }
            using (var blocker = new GlobalHotkeys())
            {
                Apply(blocker, next, previous);
                using var blocked = new ShortcutManager(dir.FullName, _ => { });
                if (blocked.Warning == null || blocked.Display(ShortcutAction.NextProfile) != "" ||
                    blocked.Display(ShortcutAction.PreviousProfile) != "")
                    throw new Exception("Unavailable profile shortcuts must not appear active.");
                profiles.Switch(profiles.AdjacentName(previous: false));
            }
            using var restored = new ShortcutManager(dir.FullName, _ => { });
            if (restored.Warning != null || restored.Display(ShortcutAction.NextProfile) != ShortcutSettings.Format(next) ||
                restored.Display(ShortcutAction.PreviousProfile) != ShortcutSettings.Format(previous))
                throw new Exception("A restart should retry all saved shortcuts across profile switches.");
        }
        finally { dir.Delete(recursive: true); }
    }

    private static void CheckStartupConflict(Keys first, Keys second)
    {
        var dir = Directory.CreateTempSubdirectory("SoundHitch-HotkeyConflict-");
        try
        {
            var settings = new ShortcutSettings(true, Bind(first, second));
            using (var initial = new ShortcutManager(dir.FullName, _ => { }))
            {
                if (initial.Save(settings) != null) throw new Exception("Shortcut setup failed.");
            }
            string file = Path.Combine(dir.FullName, "shortcuts.json");
            string original = File.ReadAllText(file);
            using var blocker = new GlobalHotkeys();
            Apply(blocker, second);
            using var resumed = new ShortcutManager(dir.FullName, _ => { });
            if (resumed.Warning == null || resumed.Display(ShortcutAction.OpenWindow) != ShortcutSettings.Format(first) ||
                resumed.Display(ShortcutAction.ToggleRouting) != "" || File.ReadAllText(file) != original)
                throw new Exception("Startup must preserve the saved map and register all available shortcuts.");
            if (resumed.Save(new ShortcutSettings(true, Bind(second))) == null || File.ReadAllText(file) != original)
                throw new Exception("Conflicting settings must not replace the saved map.");
            using var observer = new GlobalHotkeys();
            ExpectConflict(observer, first, first);
            blocker.Dispose();
            if (resumed.Save(settings) != null || resumed.Warning != null)
                throw new Exception("Saving should retry unavailable shortcuts.");
            ExpectConflict(observer, second, second);
            if (resumed.Save(settings with { Enabled = false }) != null)
                throw new Exception("Could not turn off shortcuts.");
            Apply(observer, first, second);
        }
        finally { dir.Delete(recursive: true); }
    }

    private static void CheckRollback(Keys original, Keys spare)
    {
        using var observer = new GlobalHotkeys();
        ExpectConflict(observer, original, original);
        Apply(observer, spare);
    }

    private static Dictionary<ShortcutAction, Keys> Bind(Keys open, Keys toggle = Keys.None)
    {
        var bindings = new Dictionary<ShortcutAction, Keys> { [ShortcutAction.OpenWindow] = open };
        if (toggle != Keys.None) bindings.Add(ShortcutAction.ToggleRouting, toggle);
        return bindings;
    }

    private static void Apply(GlobalHotkeys owner, Keys open, Keys toggle = Keys.None)
    {
        int commits = 0;
        if (!owner.TryApply(Bind(open, toggle), () => commits++, out var failed) || commits != 1)
            throw new Exception($"Expected one successful hotkey commit. Unavailable key was {failed}.");
    }

    private static void ExpectConflict(GlobalHotkeys owner, Keys expected, Keys open, Keys toggle = Keys.None)
    {
        if (owner.TryApply(Bind(open, toggle), () => throw new Exception("Committed conflicting shortcuts."), out var failed)
            || failed != expected)
            throw new Exception($"Expected a conflict for {expected}, got {failed}.");
    }
}
