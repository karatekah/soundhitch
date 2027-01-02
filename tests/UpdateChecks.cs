using SoundHitch;
using System.Security.Cryptography;
using System.Windows.Forms;

internal static class UpdateChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("SoundHitch-Updates-");
        try
        {
            var settings = new UpdateSettings(folder.FullName);
            if (!settings.Automatic || settings.LastChecked != null)
                throw new Exception("First launch must check for updates without reporting a previous check.");
            settings.SetAutomatic(false);
            var next = new UpdateSettings(folder.FullName);
            if (next.Automatic) throw new Exception("Disabling startup checks must survive restart.");
            var time = DateTimeOffset.UtcNow;
            next.RecordCheck(time);
            var saved = new UpdateSettings(folder.FullName);
            if (saved.Automatic || saved.LastChecked != time)
                throw new Exception("Manual checks must not re-enable automatic checks.");
            using (var client = new HttpClient(new ReleaseFixture()))
            using (var manager = new UpdateManager(client, saved))
            using (var form = new UpdatesForm(manager, () => true) { Opacity = 0, ShowInTaskbar = false })
            {
                form.Show();
                var controls = form.Controls[0].Controls;
                var automatic = controls.OfType<CheckBox>().Single();
                if (automatic.Checked) throw new Exception("The checkbox must reflect the user's preference.");
                automatic.Checked = true;
                if (!new UpdateSettings(folder.FullName).Automatic) throw new Exception("Startup checks were not saved.");
                controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>()
                    .Single(b => b.Text.Contains("Check")).PerformClick();
                for (int i = 0; manager.Checking && i < 200; i++)
                {
                    Application.DoEvents();
                    Thread.Sleep(10);
                }
                if (manager.Available?.Version != new Version(9, 0, 0) ||
                    !controls.OfType<TextBox>().Any(t => t.Visible && t.Text == "Release notes"))
                    throw new Exception("A manual check must display the newer stable version and release notes.");
            }
            string path = Path.Combine(folder.FullName, "updates.json");
            File.WriteAllText(path, "{broken");
            var broken = new UpdateSettings(folder.FullName);
            broken.RecordCheck(time);
            if (broken.Automatic || broken.CanEdit || broken.Warning == null || File.ReadAllText(path) != "{broken")
                throw new Exception("An unreadable preference must not trigger a request or be replaced.");
            Console.WriteLine("Update preferences passed.");
            Install(folder.FullName, healthy: true);
            Install(folder.FullName, healthy: false);
            Install(folder.FullName, healthy: true, corrupt: true);
            Console.WriteLine("Portable update, rollback and pre-install integrity checks passed.");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private sealed class ReleaseFixture : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"draft":false,"prerelease":false,"tag_name":"v9.0.0","body":"Release notes",
                    "assets":[{"name":"SoundHitch-win-x64.exe","state":"uploaded","size":123,
                    "browser_download_url":"https://github.com/karatekah/soundhitch/releases/download/v9.0.0/SoundHitch-win-x64.exe",
                    "digest":"sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"}]}
                    """)
            });
    }

    private static void Install(string directory, bool healthy, bool corrupt = false)
    {
        var target = Path.Combine(directory, "My portable.exe");
        var staging = new UpdateInstallation(target, Guid.NewGuid());
        Directory.CreateDirectory(staging.Folder);
        File.WriteAllText(target, "previous");
        File.WriteAllText(staging.Candidate, corrupt ? "tampered" : "next");
        var launches = new List<string>();
        bool installed = staging.Apply(Convert.ToHexString(SHA256.HashData("previous"u8)),
            Convert.ToHexString(SHA256.HashData("next"u8)), restored =>
            {
                launches.Add(File.ReadAllText(target));
                return restored || healthy;
            });
        string[] expected = corrupt ? ["previous"] : healthy ? ["next"] : ["next", "previous"];
        if (installed != (healthy && !corrupt) || !launches.SequenceEqual(expected) ||
            File.ReadAllText(target) != expected.Last() || File.Exists(staging.Backup))
            throw new Exception("Unexpected launch or file left after a portable update.");
    }
}
