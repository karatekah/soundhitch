using System.Windows.Forms.Automation;

namespace SoundHitch;

internal sealed class UpdatesForm : Form
{
    private readonly UpdateManager updates;
    private readonly CheckBox automatic = new() { Text = "&Automatically check for updates at startup", AutoSize = true };
    private readonly Label status = new() { AutoSize = true, UseMnemonic = false, LiveSetting = AutomationLiveSetting.Polite };
    private readonly Label last = new() { AutoSize = true };
    private readonly Label warning = new() { AutoSize = true, UseMnemonic = false, LiveSetting = AutomationLiveSetting.Polite };
    private readonly TextBox notes = new()
    {
        ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, Height = 138,
        Dock = DockStyle.Top, AccessibleName = "Release notes"
    };
    private readonly ProgressBar progress = new() { Dock = DockStyle.Top, Height = 12, AccessibleName = "Download progress" };
    private readonly Button check = new() { Text = "&Check for updates", AutoSize = true };
    private readonly Button install = new() { Text = "&Update and restart", AutoSize = true };
    private readonly Button close = new() { Text = "Close", AutoSize = true };
    private CancellationTokenSource? download;
    private readonly Font titleFont;
    private bool preparing;

    internal UpdatesForm(UpdateManager updates, Func<bool> confirmChanges)
    {
        this.updates = updates;
        Text = "SoundHitch updates";
        Icon = AppIcons.Application;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(18) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 462));
        titleFont = new Font(Font.FontFamily, 13, FontStyle.Bold);
        layout.Controls.Add(new Label { Text = $"SoundHitch {UpdateRestart.Installed}", Font = titleFont, AutoSize = true });
        status.MaximumSize = warning.MaximumSize = new Size(456, 0);
        status.Margin = new Padding(3, 6, 3, 4);
        last.Margin = new Padding(3, 0, 3, 14);
        layout.Controls.Add(status);
        layout.Controls.Add(last);
        layout.Controls.Add(notes);
        layout.Controls.Add(progress);
        automatic.Margin = new Padding(3, 12, 3, 4);
        layout.Controls.Add(automatic);
        layout.Controls.Add(warning);
        var actions = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(0, 14, 0, 0) };
        foreach (var button in new[] { check, install, close })
        {
            button.Padding = new Padding(6, 3, 6, 3);
            actions.Controls.Add(button);
        }
        layout.Controls.Add(actions);
        Controls.Add(layout);
        CancelButton = close;
        close.Click += (_, _) => Close();
        check.Click += async (_, _) => await updates.CheckAsync();
        automatic.CheckedChanged += (_, _) =>
        {
            if (updates.Settings.Automatic == automatic.Checked) return;
            updates.Settings.SetAutomatic(automatic.Checked);
            RefreshDetails();
        };
        install.Click += async (_, _) =>
        {
            if (updates.Available is not { } release || download != null || !confirmChanges()) return;
            if (MessageBox.Show(this, $"Download version {release.Version} and restart SoundHitch? Audio routing will pause briefly.",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                await DownloadAsync(release);
        };
        updates.Changed += RefreshDetails;
        RefreshDetails();
        ActiveControl = check.Enabled ? check : automatic;
    }

    private void RefreshDetails()
    {
        var settings = updates.Settings;
        var release = updates.Available;
        bool busy = download != null;
        status.Text = busy ? "Downloading… 0%" : updates.Status;
        last.Text = settings.LastChecked is { } when ? $"Last checked on {when.ToLocalTime():g}" : "No previous check";
        automatic.Checked = settings.Automatic;
        automatic.Enabled = !busy && settings.CanEdit;
        warning.Text = settings.Warning ?? "";
        warning.Visible = warning.Text.Length > 0;
        notes.Visible = release != null;
        notes.Text = release == null ? "" : string.IsNullOrWhiteSpace(release.Notes)
            ? "No release notes provided." : release.Notes.ReplaceLineEndings();
        check.Enabled = !busy && !updates.Checking;
        install.Visible = release != null;
        install.Enabled = !busy && UpdateRestart.Supported;
        if (release != null && !UpdateRestart.Supported)
            status.Text += " Installation requires the portable desktop build.";
        progress.Visible = busy;
        close.Enabled = !preparing;
        close.Text = busy ? "Cancel" : "Close";
    }

    private async Task DownloadAsync(UpdateRelease release)
    {
        using var pending = new CancellationTokenSource();
        download = pending;
        progress.Value = 0;
        RefreshDetails();
        var report = new Progress<int>(percent =>
        {
            if (IsDisposed || download != pending) return;
            progress.Value = percent;
            if (percent == 100)
            {
                preparing = true;
                close.Enabled = false;
                status.Text = "Download verified. Preparing to restart…";
            }
            else status.Text = $"Downloading… {percent}%";
        });
        string? failure = null;
        try
        {
            await UpdateRestart.PrepareAsync(updates.Releases, release, report, pending.Token);
        }
        catch (Exception error) when (UpdateManager.IsUpdateError(error))
        {
            failure = pending.IsCancellationRequested ? "Download canceled. Your current version is unchanged."
                : UpdateManager.Explain(error);
        }
        finally
        {
            download = null;
            preparing = false;
        }
        if (IsDisposed) return;
        if (failure == null) DialogResult = DialogResult.OK;
        else
        {
            RefreshDetails();
            status.Text = failure;
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (download != null && e.CloseReason == CloseReason.UserClosing)
        {
            if (!preparing) download.Cancel();
            e.Cancel = true;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            updates.Changed -= RefreshDetails;
            download?.Cancel();
            titleFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
