using SoundHitch;
using System.Windows.Forms;

internal static class ShortcutChecks
{
    internal static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("SoundHitch-Shortcuts-");
        string file = Path.Combine(dir.FullName, "shortcuts.json");
        ShortcutManager Open() => new(dir.FullName, _ => throw new Exception("Unexpected shortcut"));
        try
        {
            var profiles = ProfileStore.Load(dir.FullName, () => new RoutingProfile("Default", new(), new()));
            if (profiles.AdjacentName(false) != "Default" || profiles.AdjacentName(true) != "Default")
                throw new Exception("One profile should not cycle to another.");
            profiles.Create("Work");
            profiles.Create("Gaming");
            if (profiles.AdjacentName(false) != "Default" || profiles.AdjacentName(true) != "Work")
                throw new Exception("Wrong last profile neighbors.");
            profiles.Switch("Default");
            if (profiles.AdjacentName(true) != "Gaming" || profiles.AdjacentName(false) != "Work")
                throw new Exception("Wrong first profile neighbors.");

            const Keys chord = Keys.Control | Keys.Alt | Keys.Shift | Keys.F10;
            var bindings = new Dictionary<ShortcutAction, Keys> { [ShortcutAction.OpenWindow] = chord };
            var valid = new ShortcutSettings(true, bindings);
            if (valid.Validate() != null || ShortcutSettings.Format(Keys.Control | Keys.Shift | Keys.D3) != "Ctrl + Shift + 3")
                throw new Exception("Shortcut formatting or validation failed.");
            foreach (Keys invalid in new[] { Keys.A, Keys.Control, Keys.Shift | Keys.D1, Keys.Control | Keys.Alt | Keys.F12 })
            {
                if (new ShortcutSettings(true, new Dictionary<ShortcutAction, Keys>
                    { [ShortcutAction.OpenWindow] = invalid }).Validate() == null)
                    throw new Exception("Unsupported key accepted.");
            }

            using (var manager = Open())
            {
                if (manager.Settings.Enabled || File.Exists(file) || manager.Warning != null)
                    throw new Exception("First launch should not register or write shortcuts.");
                var duplicate = new ShortcutSettings(true, new Dictionary<ShortcutAction, Keys>(bindings)
                    { [ShortcutAction.NextProfile] = chord });
                if (manager.Save(duplicate) == null || File.Exists(file))
                    throw new Exception("Duplicate shortcuts should not be saved.");
                using var form = new ShortcutForm(manager)
                {
                    ShowInTaskbar = false, Opacity = 0, StartPosition = FormStartPosition.Manual, Location = new(-5000, -5000)
                };
                form.Show();
                var controls = form.Controls[0].Controls;
                var toggle = controls.OfType<CheckBox>().Single();
                var pickers = controls.OfType<ComboBox>().ToArray();
                if (toggle.Checked || pickers.Length != 8 || pickers.Any(box => box.Enabled))
                    throw new Exception("Shortcut editor should initially be off.");
                toggle.Checked = true;
                var key = pickers.Single(box => box.AccessibleName == "Next profile key");
                key.SelectedIndex = 0;
                if (pickers.Single(box => box.AccessibleName == "Next profile modifiers").Enabled)
                    throw new Exception("An unassigned shortcut must disable its modifiers.");
                toggle.Checked = false;
                ((Button)form.AcceptButton!).PerformClick();
                if (manager.Settings.Bindings.ContainsKey(ShortcutAction.NextProfile) || manager.Settings.Bindings.Count != 3)
                    throw new Exception("Per-action choice was lost.");
            }
            using (var reopened = Open())
            {
                if (reopened.Settings.Enabled || reopened.Settings.Bindings.Count != 3 || reopened.Warning != null)
                    throw new Exception("Failed to restore saved shortcut choices.");
            }
            File.WriteAllText(file, "{");
            using (var broken = Open())
            {
                if (broken.Settings.Enabled || broken.Warning == null || File.ReadAllText(file) != "{")
                    throw new Exception("Malformed settings must be left intact with shortcuts off.");
            }
            Console.WriteLine("Shortcut editor, persistence and profile cycling checks passed.");
        }
        finally { dir.Delete(recursive: true); }
    }
}
