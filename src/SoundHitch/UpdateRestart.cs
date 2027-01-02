using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;

namespace SoundHitch;

internal static class UpdateRestart
{
    internal static Version Installed { get; } = new(typeof(UpdateRestart).Assembly.GetName().Version!.ToString(3));
    internal static bool Supported
    {
        get
        {
#if PORTABLE_BUILD
            return Environment.ProcessPath != null && !File.Exists(Path.Combine(AppContext.BaseDirectory, "SoundHitch.dll"));
#else
            return false;
#endif
        }
    }

    private static string Channel(Guid id) => $"SoundHitch.Update.{id:N}";
    private static string Ready(Guid id) => $@"Local\SoundHitch.Ready.{id:N}";

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int pid);
    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int pid);

    private static Process Start(string path, string action, Guid id) =>
        Process.Start(new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(path)!,
            ArgumentList = { action, id.ToString("N") }
        }) ?? throw new IOException("Windows could not start SoundHitch.");

    internal static async Task PrepareAsync(GitHubUpdates updates, UpdateRelease release,
        IProgress<int> progress, CancellationToken token)
    {
        if (!Supported || release.Version <= Installed)
            throw new InvalidOperationException("Only newer portable versions can be installed.");
        var target = Environment.ProcessPath!;
        if ((File.GetAttributes(target) & (FileAttributes.ReparsePoint | FileAttributes.ReadOnly)) != 0)
            throw new UnauthorizedAccessException();
        Guid id = Guid.NewGuid();
        var files = new UpdateInstallation(target, id);
        Directory.CreateDirectory(files.Folder);
        try
        {
            await updates.DownloadAsync(release, files.Candidate, progress, token);
            token.ThrowIfCancellationRequested();
            // Launch a copy of this running build. Do not run the download to install itself.
            await Task.Run(async () =>
            {
                var info = FileVersionInfo.GetVersionInfo(files.Candidate);
                if (info.ProductName != "SoundHitch" || info.FileVersion != $"{release.Version}.0")
                    throw new InvalidDataException("The downloaded executable does not match the release version.");
                File.Copy(target, files.Helper);
                using var locked = UpdateInstallation.Verify(files.Helper, UpdateInstallation.Digest(target));
                using var pipe = new NamedPipeServerStream(Channel(id), PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                token.ThrowIfCancellationRequested();
                using var helper = Start(files.Helper, "--apply-update", id);
                await pipe.WaitForConnectionAsync(timeout.Token);
                if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out int pid) || pid != helper.Id)
                    throw new IOException("Unexpected update process.");
                pipe.Write(Convert.FromHexString(release.Sha256));
                byte[] status = new byte[1];
                await pipe.ReadExactlyAsync(status, timeout.Token);
                if (status[0] != 1) throw new IOException("The update could not be prepared.");
                token.ThrowIfCancellationRequested();
                await pipe.WriteAsync(status, timeout.Token);
                pipe.WaitForPipeDrain();
            }, token);
        }
        catch
        {
            files.CleanUp();
            throw;
        }
    }

    // The command line carries no file paths or commands. Only the matching live
    // parent can authorize a swap of its own executable over the private pipe.
    internal static int Apply(Guid id)
    {
        if (!Supported) return 1;
        UpdateInstallation? files = null;
        bool accepted = false;
        try
        {
            using var pipe = new NamedPipeClientStream(".", Channel(id), PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            pipe.Connect(5000);
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out int pid)) return 1;
            using var parent = Process.GetProcessById(pid);
            // Keep a real handle so Windows retains the exit status after shutdown.
            _ = parent.Handle;
            string target = parent.MainModule!.FileName;
            files = new UpdateInstallation(target, id);
            if (!string.Equals(files.Helper, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) ||
                File.GetAttributes(files.Folder).HasFlag(FileAttributes.ReparsePoint)) return 1;
            string previous = UpdateInstallation.Digest(files.Helper);
            UpdateInstallation.Verify(target, previous).Dispose();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            byte[] digest = new byte[32];
            pipe.ReadExactlyAsync(digest, timeout.Token).AsTask().GetAwaiter().GetResult();
            string next = Convert.ToHexString(digest);
            UpdateInstallation.Verify(files.Candidate, next).Dispose();
            pipe.WriteByte(1);
            // If the parent timed out or canceled, do not act on a later normal exit.
            byte[] confirmation = new byte[1];
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            pipe.ReadExactlyAsync(confirmation, timeout.Token).AsTask().GetAwaiter().GetResult();
            if (confirmation[0] != 1) return 1;
            accepted = true;
            // Normal shutdown may wait for the user to acknowledge an audio warning.
            parent.WaitForExit();
            if (parent.ExitCode != 0) return 1;
            return files.Apply(previous, next, restored => Restart(target, id, restored)) ? 0 : 1;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException
            or UnauthorizedAccessException or Win32Exception or ArgumentException or OperationCanceledException or TimeoutException)
        {
            if (accepted && files != null)
            {
                string recovery = File.Exists(files.Backup) ? $"\nYour previous version is in {files.Backup}." : "";
                MessageBox.Show($"Could not finish the update. {error.Message}{recovery}", "SoundHitch",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return 1;
        }
    }

    private static bool Restart(string path, Guid id, bool restored)
    {
        using var ready = new EventWaitHandle(false, EventResetMode.AutoReset, Ready(id));
        using var app = Start(path, restored ? "--update-restored" : "--update-complete", id);
        for (int i = 0; i < 180; i++)
        {
            if (ready.WaitOne(250)) return true;
            if (app.HasExited) return false;
        }
        if (!app.HasExited)
        {
            app.Kill();
            app.WaitForExit(5000);
        }
        return false;
    }

    internal static bool ConfirmReady(Guid id)
    {
        if (!EventWaitHandle.TryOpenExisting(Ready(id), out var ready)) return false;
        using (ready) ready.Set();
        var files = new UpdateInstallation(Environment.ProcessPath!, id);
        _ = Task.Run(async () =>
        {
            for (int i = 0; i < 40 && Directory.Exists(files.Folder); i++)
            {
                await Task.Delay(250);
                files.CleanUp();
            }
        });
        return true;
    }
}
