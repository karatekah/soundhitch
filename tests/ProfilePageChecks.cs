using SoundHitch;
using System.Windows.Forms;

internal static class ProfilePageChecks
{
    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("SoundHitch-ProfilePage-");
        try
        {
            var store = ProfileStore.Load(directory.FullName,
                () => new RoutingProfile("Default", new() { ["screen"] = "speaker" }, new()));
            var displays = new DisplayOutputsPage(store.Active.Assignments, store.SaveAssignments);
            using var form = new MainWindow(displays, () => { }, () => { }, () => { })
            {
                ShowInTaskbar = false, Opacity = 0, StartPosition = FormStartPosition.Manual, Location = new(-5000, -5000)
            };
            form.UpdateProfiles(store);
            form.Show();
            form.ShowProfiles();
            var controls = form.Profiles.Controls[0].Controls;
            var list = controls.OfType<ListView>().Single();
            var buttons = controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>();
            var use = buttons.Single(button => button.Text.Contains("Use profile"));
            var delete = buttons.Single(button => button.Text.Contains("Delete"));
            if (use.Enabled || delete.Enabled || form.Monitoring)
                throw new Exception("The active, only profile must not be switched or deleted.");

            store.Duplicate("Default", "Work");
            store.SaveExceptions(new() { ["Calls.exe"] = "headphones" });
            form.UpdateProfiles(store, reloadDisplays: true);
            if (!delete.Enabled || list.SelectedItems.Count != 1 || list.SelectedItems[0].Text != "Work" ||
                list.SelectedItems[0].SubItems[2].Text != "1" || list.Items[0].SubItems[2].Text != "0")
                throw new Exception("Profile selection and rule counts must reflect the active profile.");

            form.Profiles.Requested += (action, name) =>
            {
                if (action != ProfileAction.Switch) throw new Exception("Unexpected profile command.");
                store.Switch(name);
                form.UpdateProfiles(store, reloadDisplays: true);
            };
            list.Items[0].Selected = true;
            use.PerformClick();
            if (store.Active.Name != "Default" || !form.Text.Contains("Default") || use.Enabled)
                throw new Exception("The selected profile must become active and update the window title.");

            using var editor = new ProfileNameForm(store, ProfileAction.Create, "Default");
            var name = editor.Controls[0].Controls.OfType<ComboBox>().Single();
            var accept = (Button)editor.AcceptButton!;
            name.Text = " work ";
            if (accept.Enabled) throw new Exception("Duplicate name should be rejected before closing the dialog.");
            name.Text = " Gaming ";
            if (!accept.Enabled || editor.ProfileName != "Gaming")
                throw new Exception("A valid profile name must be accepted.");
            Console.WriteLine("Profile page checks passed.");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
