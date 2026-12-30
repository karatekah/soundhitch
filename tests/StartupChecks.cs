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
            var check = settings.Controls[0].Controls.OfType<CheckBox>().Single();
            if (check.Checked || form.Monitoring) throw new Exception("Unexpected initial settings.");
            check.AccessibilityObject.DoDefaultAction();
            if (!check.Checked || (string?)key.GetValue("SoundHitch") != $"\"{exe}\" --startup")
                throw new Exception("Expected quoted startup command.");
            tabs.SelectedIndex = 0;
            check.Checked = false;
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
