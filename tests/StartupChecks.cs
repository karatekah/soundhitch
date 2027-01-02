using Microsoft.Win32;
using SoundHitch;
using System.Windows.Forms;

internal static class StartupChecks
{
    internal static void Run()
    {
        var path = @"Software\SoundHitchTest-" + Guid.NewGuid().ToString("N");
        const string exe = @"C:\My Apps\SoundHitch.exe";
        var startup = new WindowsStartup(exe, path);
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(path);
            key.SetValue("Unrelated", "keep");
            if (startup.Read() != WindowsStartup.Registration.Off)
                throw new Exception("Startup must be opt-in.");

            using var form = new MainWindow(new DisplayOutputsPage(new(), _ => { }), () => { }, () => { }, () => { }, startup)
            {
                ShowInTaskbar = false, Opacity = 0, StartPosition = FormStartPosition.Manual, Location = new(-5000, -5000)
            };
            form.Show();
            var tabs = (TabControl)form.Controls[0];
            var settings = tabs.TabPages.Cast<TabPage>().Single(p => p.Text == "Settings");
            tabs.SelectedTab = settings;
            bool opened = false;
            form.UpdatesRequested += () => opened = true;
            var updates = settings.Controls[0].Controls.OfType<TableLayoutPanel>()
                .SelectMany(row => row.Controls.OfType<Button>()).Single(c => c.Text.Contains("Updates"));
            updates.PerformClick();
            if (!opened) throw new Exception("Settings must offer the updates dialog.");
            var checks = settings.Controls[0].Controls.OfType<CheckBox>();
            var check = checks.Single(c => c.Text.Contains("Windows"));
            var remember = checks.Single(c => c.Text.Contains("Remember"));
            bool? requested = null;
            form.RememberRoutingChanged += value => requested = value;
            form.UpdateRoutingStatus(true, true, null, false, true);
            if (!remember.Checked || requested is not null)
                throw new Exception("Reading the routing preference should not modify it.");
            remember.AccessibilityObject.DoDefaultAction();
            if (requested != false || startup.Read() != WindowsStartup.Registration.Off)
                throw new Exception("Remembering routing should be independent of starting with Windows.");
            // UI Automation's TogglePattern changes Checked without firing a mouse click.
            remember.Checked = true;
            if (requested != true) throw new Exception("Checkbox changes without a click must also be saved.");
            requested = null;
            form.UpdateRoutingStatus(true, true, null, false, false);
            if (requested is not null) throw new Exception("Refreshing the checkbox triggered a save.");
            if (check.Checked || form.Monitoring) throw new Exception("Unexpected initial settings.");
            check.AccessibilityObject.DoDefaultAction();
            if (!check.Checked || remember.Checked || (string?)key.GetValue("SoundHitch") != $"\"{exe}\" --startup")
                throw new Exception("Expected quoted startup command.");
            tabs.SelectedIndex = 0;
            startup.SetEnabled(false);
            tabs.SelectedTab = settings;
            if (check.Checked) throw new Exception("The startup checkbox must reflect changes outside the window.");
            tabs.SelectedIndex = 0;
            startup.SetEnabled(true);
            tabs.SelectedTab = settings;
            if (!check.Checked || new WindowsStartup(@"D:\SoundHitch.exe", path).Read() != WindowsStartup.Registration.OtherCopy)
                throw new Exception("Startup registration not restored.");
            check.AccessibilityObject.DoDefaultAction();
            if (check.Checked || key.GetValue("SoundHitch") != null || (string?)key.GetValue("Unrelated") != "keep")
                throw new Exception("Startup removal failed.");
            Console.WriteLine("Startup checkbox checks passed.");
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKey(path, throwOnMissingSubKey: false);
        }
    }
}
