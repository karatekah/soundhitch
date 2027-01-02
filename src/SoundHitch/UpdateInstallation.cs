using System.ComponentModel;
using System.Security.Cryptography;

namespace SoundHitch;

internal sealed class UpdateInstallation(string target, Guid id)
{
    // Keep all files on the target volume for ReplaceFile, even for renamed portables.
    internal string Folder { get; } = Path.Combine(Path.GetDirectoryName(target)!, $".SoundHitch-{id:N}");
    internal string Candidate => Path.Combine(Folder, "download.tmp");
    internal string Helper => Path.Combine(Folder, "updater.exe");
    internal string Backup => Path.Combine(Folder, "previous.exe");

    internal static string Digest(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    internal static FileStream Verify(string path, string expected)
    {
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Updates require regular files.");
        var file = File.OpenRead(path);
        try
        {
            if (!Convert.ToHexString(SHA256.HashData(file)).Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("A file changed during the update.");
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    internal bool Apply(string previous, string next, Func<bool, bool> restart)
    {
        bool started = false;
        try
        {
            Verify(target, previous).Dispose();
            Verify(Candidate, next).Dispose();
            File.Replace(Candidate, target, Backup);
            using var verified = Verify(target, next);
            started = restart(false);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or Win32Exception or InvalidOperationException)
        {
            // Replacement can fail after Windows has already moved the original.
        }

        if (started)
        {
            TryDelete(Backup);
            return true;
        }

        if (File.Exists(Backup))
        {
            Verify(Backup, previous).Dispose();
            if (File.Exists(target))
            {
                // Never overwrite a third-party change made during the restart.
                Verify(target, next).Dispose();
                File.Replace(Backup, target, null);
            }
            else File.Move(Backup, target);
        }
        using var original = Verify(target, previous);
        if (!restart(true)) throw new IOException("Could not restart the previous version.");
        return false;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal void CleanUp()
    {
        try
        {
            if (!Directory.Exists(Folder) || File.GetAttributes(Folder).HasFlag(FileAttributes.ReparsePoint)) return;
            TryDelete(Candidate);
            TryDelete(Helper);
            // Never remove a recovery copy or recursively delete unrecognized files.
            Directory.Delete(Folder);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
