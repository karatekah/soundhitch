using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundHitch;

internal enum ShortcutAction { OpenWindow, ToggleRouting, NextProfile, PreviousProfile }

internal sealed record ShortcutSettings([property: JsonRequired] bool Enabled,
    [property: JsonRequired] IReadOnlyDictionary<ShortcutAction, Keys> Bindings)
{
    private const Keys DefaultModifiers = Keys.Control | Keys.Alt;
    internal static ShortcutSettings Defaults => new(false, new Dictionary<ShortcutAction, Keys>
    {
        [ShortcutAction.OpenWindow] = DefaultModifiers | Keys.S,
        [ShortcutAction.ToggleRouting] = DefaultModifiers | Keys.R,
        [ShortcutAction.NextProfile] = DefaultModifiers | Keys.Right,
        [ShortcutAction.PreviousProfile] = DefaultModifiers | Keys.Left
    });

    internal static readonly Keys[] Modifiers =
        [DefaultModifiers, Keys.Control | Keys.Shift, Keys.Alt | Keys.Shift, DefaultModifiers | Keys.Shift];
    internal static readonly Keys[] MainKeys =
    [
        .. Enumerable.Range((int)Keys.A, 26).Cast<Keys>(),
        .. Enumerable.Range((int)Keys.D0, 10).Cast<Keys>(),
        .. Enumerable.Range((int)Keys.F1, 11).Cast<Keys>(),
        Keys.Left, Keys.Right, Keys.Up, Keys.Down
    ];

    internal static string Label(ShortcutAction action) => action switch
    {
        ShortcutAction.OpenWindow => "Open SoundHitch",
        ShortcutAction.ToggleRouting => "Start or pause routing",
        ShortcutAction.NextProfile => "Next profile",
        ShortcutAction.PreviousProfile => "Previous profile",
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    internal static string Format(Keys keys)
    {
        var parts = new List<string>();
        if (keys.HasFlag(Keys.Control)) parts.Add("Ctrl");
        if (keys.HasFlag(Keys.Alt)) parts.Add("Alt");
        if (keys.HasFlag(Keys.Shift)) parts.Add("Shift");
        var key = keys & Keys.KeyCode;
        if (key != Keys.None)
            parts.Add(key is >= Keys.D0 and <= Keys.D9 ? ((int)key - (int)Keys.D0).ToString() : key.ToString());
        return string.Join(" + ", parts);
    }

    internal string? Validate()
    {
        if (Bindings == null || Bindings.Any(pair => !Enum.IsDefined(pair.Key) ||
            !Modifiers.Contains(pair.Value & Keys.Modifiers) || !MainKeys.Contains(pair.Value & Keys.KeyCode)))
            return "Invalid shortcut. Choose two or more modifiers and a supported key.";
        if (!Enabled) return null;
        if (Bindings.Count == 0)
            return "Choose at least one shortcut or turn off global shortcuts.";
        foreach (var group in Bindings.GroupBy(pair => pair.Value))
        {
            if (group.Count() > 1)
                return $"{Format(group.Key)} is assigned to both “{Label(group.First().Key)}” and “{Label(group.Skip(1).First().Key)}”.";
        }
        return null;
    }
}

internal sealed class ShortcutManager : IDisposable
{
    private readonly string path;
    private readonly GlobalHotkeys hotkeys = new();
    private IReadOnlyDictionary<ShortcutAction, Keys> active = new Dictionary<ShortcutAction, Keys>();
    internal ShortcutSettings Settings { get; private set; } = ShortcutSettings.Defaults;
    internal string? Warning { get; private set; }
    internal string Summary => Warning ?? (!Settings.Enabled ? "Off" :
        active.Count == 1 ? "1 shortcut enabled" : $"{active.Count} shortcuts enabled");
    internal string Display(ShortcutAction action) =>
        active.TryGetValue(action, out var keys) ? ShortcutSettings.Format(keys) : "";

    internal ShortcutManager(string directory, Action<ShortcutAction> pressed)
    {
        path = Path.Combine(directory, "shortcuts.json");
        hotkeys.Pressed += pressed;
        try
        {
            var saved = JsonSerializer.Deserialize<ShortcutSettings>(File.ReadAllText(path),
                new JsonSerializerOptions { AllowDuplicateProperties = false });
            if (saved == null || saved.Validate() != null) throw new JsonException();
            Settings = saved;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Warning = "Could not read shortcuts.json. Shortcuts are off. Review them in Settings.";
            return;
        }

        if (!Settings.Enabled) return;
        // At sign-in another app may already own one combination. Keep the rest working
        // and leave the user's full selection on disk for the next launch.
        var pending = new Dictionary<ShortcutAction, Keys>(Settings.Bindings);
        var skipped = new List<string>();
        while (!hotkeys.TryApply(pending, () => { }, out var key))
        {
            var action = pending.Single(pair => pair.Value == key).Key;
            pending.Remove(action);
            skipped.Add(ShortcutSettings.Format(key));
        }
        active = pending;
        if (skipped.Count > 0)
            Warning = $"Unavailable: {string.Join(", ", skipped)}. Change the keys or save again to retry.";
    }

    internal string? Save(ShortcutSettings settings)
    {
        if (settings.Validate() is { } error) return error;
        var next = settings.Enabled ? settings.Bindings : new Dictionary<ShortcutAction, Keys>();
        try
        {
            if (!hotkeys.TryApply(next, () => OutputSettings.WriteJson(path, settings), out var key))
                return $"Windows could not register {ShortcutSettings.Format(key)}. It may already be in use. Choose another combination.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "Could not save shortcuts.json. Check folder permissions and try again.";
        }
        Settings = settings;
        active = next;
        Warning = null;
        return null;
    }

    public void Dispose() => hotkeys.Dispose();
}
