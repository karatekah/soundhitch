using Microsoft.Win32.SafeHandles;
using System.Buffers;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SoundHitch;

internal sealed class DesktopRouter(IAudioPreferences? preferences = null) : IDisposable
{
    private readonly Dictionary<string, AppRoute> routes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, WindowIdentity> references = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> previousDisplays = new(StringComparer.OrdinalIgnoreCase);
    private IAudioPreferences? policy = preferences;
    private bool profileChanged;

    internal bool NeedsConfirmation { get; private set; }

    internal void ResetSamples()
    {
        previousDisplays.Clear();
        NeedsConfirmation = false;
    }

    internal void ChangeProfile()
    {
        references.Clear();
        ResetSamples();
        profileChanged = true;
    }

    internal IReadOnlyDictionary<string, WindowIdentity> References => references;

    internal void SetReference(string path, WindowIdentity? window)
    {
        if (window is { } identity)
        {
            if (DesktopWindows.Exists(identity))
            {
                references[path] = identity;
            }
        }
        else
        {
            references.Remove(path);
        }

        previousDisplays.Remove(path);
    }

    internal SessionSnapshot ReadSessions(IReadOnlyDictionary<string, string?> assignments,
        IReadOnlyDictionary<string, string?> exceptions, bool includeDeviceNames = true)
    {
        var paths = new Dictionary<int, string?>();
        string? GetPath(int pid)
        {
            if (!paths.TryGetValue(pid, out string? path))
            {
                path = ReadImagePath(pid);
                paths.Add(pid, path);
            }

            return path;
        }

        foreach (var (path, window) in references)
        {
            if (!DesktopWindows.Exists(window))
            {
                references.Remove(path);
                previousDisplays.Remove(path);
            }
        }

        var outputs = new List<AudioEndpoint>();
        var sessions = CoreAudio.ReadRoutingSessions(outputs, includeDeviceNames);
        if (sessions.Count == 0)
        {
            return outputs.Count != 0 ? SessionSnapshot.Empty : SessionSnapshot.NoOutputs;
        }
        return SessionSnapshot.Analyze(sessions, DesktopWindows.List(), DisplayCatalog.GetDisplays(), outputs,
            GetPath, assignments, exceptions, references);
    }

    // During discovery we only need an executable name. Avoid enumerating modules
    // for every window. Apply still verifies the process before changing a route.
    internal static string? ReadImagePath(int pid)
    {
        const uint queryLimitedInformation = 0x1000;
        using var process = OpenProcess(queryLimitedInformation, false, pid);
        if (process.IsInvalid) return null;
        char[] buffer = ArrayPool<char>.Shared.Rent(32768);
        try
        {
            int length = buffer.Length;
            return QueryFullProcessImageNameW(process, 0, buffer, ref length) ? new string(buffer, 0, length) : null;
        }
        finally { ArrayPool<char>.Shared.Return(buffer); }
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags,
        [Out] char[] path, ref int length);

    internal (bool Complete, bool SharedAcrossDisplays) Update(SessionSnapshot snapshot)
    {
        NeedsConfirmation = false;
        var samples = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool complete = true;
        if (snapshot != SessionSnapshot.NoOutputs && (profileChanged || routes.Values.Any(route => route.RestorePending)))
        {
            // Leave managed apps in place. Apply their new targets directly, without a detour
            // through the old Windows output. Release only apps omitted by the new rules.
            var managed = snapshot.Apps.Where(app => app.Target != null && app.Path != null)
                .Select(app => app.Path!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            complete = Restore(managed, retryOnly: !profileChanged) == 0;
            profileChanged = false;
        }
        bool sharedAcrossDisplays = false;
        foreach (var app in snapshot.Apps)
        {
            sharedAcrossDisplays |= app.Conflict;
            if (app.Path is not { } path || app.Target is not { } target || !snapshot.CanApply(target))
            {
                continue;
            }

            if (target.DisplayKey is { } key)
            {
                samples[path] = key;
                if (!previousDisplays.TryGetValue(path, out string? previous) || previous != key)
                {
                    NeedsConfirmation = true;
                    continue;
                }
            }

            try
            {
                Apply(path, (int)app.Sessions.First().ProcessId, target.EndpointId);
            }
            catch (Exception error) when (AudioPolicy.IsPreferenceError(error) || error is Win32Exception)
            {
                complete = false;
            }
        }

        previousDisplays = samples;
        return (complete, sharedAcrossDisplays);
    }

    internal static IEnumerable<string?> GetRoutingDisplays(IEnumerable<DesktopWindow> windows, WindowIdentity? reference)
    {
        if (reference is { } identity)
        {
            // Preserve the output while the selected window has no stable display.
            return [windows.FirstOrDefault(window => window.Identity == identity)?.DisplayName];
        }

        return windows.Select(window => window.DisplayName);
    }

    internal static bool HasConflictingDisplays(IEnumerable<string?> windows,
        IReadOnlyDictionary<string, DesktopDisplay> displays, IReadOnlyDictionary<string, string?> assignments)
    {
        string[] names = windows.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return names.Length > 1 && names.Any(name =>
            displays.TryGetValue(name, out DesktopDisplay? display) && assignments.ContainsKey(display.Key));
    }

    internal static OutputTarget? ResolveOutput(string path, IEnumerable<string?> windows,
        IReadOnlyDictionary<string, DesktopDisplay> displays, IReadOnlyDictionary<string, string?> assignments,
        IReadOnlyDictionary<string, string?> exceptions, IReadOnlySet<string> available)
    {
        string? displayKey = null;
        if (!exceptions.TryGetValue(path, out string? output))
        {
            string? displayName = GetSharedDisplay(windows);
            if (displayName is null || !displays.TryGetValue(displayName, out DesktopDisplay? display) ||
                !assignments.TryGetValue(display.Key, out output))
            {
                return null;
            }

            displayKey = display.Key;
        }

        return output is not null && !available.Contains(output)
            ? new OutputTarget(null, displayKey, output)
            : new OutputTarget(output, displayKey);
    }

    internal static string? GetSharedDisplay(IEnumerable<string?> windows)
    {
        string? display = null;
        foreach (string? window in windows)
        {
            if (window is null || (display is not null && !string.Equals(display, window, StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            display = window;
        }

        return display;
    }

    private void Apply(string path, int pid, string? target)
    {
        routes.TryGetValue(path, out AppRoute? route);
        if (route is not null)
        {
            route.AudioPid = pid;
            if (route.ManuallyChanged || (route.Applied && route.EndpointId == target))
            {
                return;
            }
        }

        using Process? process = OpenProcess(pid);
        if (process is null || !string.Equals(ReadPath(process), path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        policy ??= new AudioPolicy();
        if (route is null)
        {
            route = new AppRoute(new TemporaryOutput(policy, process), pid);
            routes.Add(path, route);
        }

        try
        {
            // A device can vanish between the console and multimedia writes.
            // The old target is no longer reliable until both writes succeed.
            route.Applied = false;
            route.Output.Apply(process, target);
            route.EndpointId = target;
            route.Applied = true;
        }
        catch (OutputChangedException)
        {
            route.ManuallyChanged = true;
        }
        catch (InvalidOperationException) when (process.HasExited)
        {
            // The session ended between enumeration and applying its output.
        }
    }

    internal int Restore() => Restore(null, retryOnly: false);

    private int Restore(IReadOnlySet<string>? managed, bool retryOnly)
    {
        int failures = 0;
        foreach ((string path, AppRoute route) in routes)
        {
            if (retryOnly && !route.RestorePending) continue;
            route.RestorePending = false;
            if (managed?.Contains(path) == true) continue;
            route.Applied = false;
            if (!route.Output.HasChanges)
            {
                continue;
            }

            using Process? process = FindProcess(path, route.AudioPid);
            if (process is null)
            {
                failures++;
                continue;
            }

            try
            {
                route.Output.Restore(process);
                if (route.Output.HasChanges)
                {
                    failures++;
                }
            }
            catch (Exception error) when (AudioPolicy.IsPreferenceError(error) || error is Win32Exception or InvalidOperationException)
            {
                failures++;
                // Retry only this app, and only while it is still outside the active profile.
                route.RestorePending = route.Output.HasChanges;
            }
        }

        // Retain the original preferences and manual overrides across profile switches.
        if (managed is null) routes.Clear();
        return failures;
    }

    private static Process? FindProcess(string path, int pid)
    {
        Process? process = OpenProcess(pid);
        if (process is not null && string.Equals(ReadPath(process), path, StringComparison.OrdinalIgnoreCase))
        {
            return process;
        }

        process?.Dispose();
        Process[] candidates = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path));
        Process? match = candidates.FirstOrDefault(candidate => string.Equals(ReadPath(candidate), path, StringComparison.OrdinalIgnoreCase));
        foreach (Process candidate in candidates)
        {
            if (candidate != match)
            {
                candidate.Dispose();
            }
        }

        return match;
    }

    internal static Process? OpenProcess(int pid)
    {
        try
        {
            return Process.GetProcessById(pid);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    internal static string? ReadPath(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    public void Dispose() => policy?.Dispose();

    internal readonly record struct OutputTarget(string? EndpointId, string? DisplayKey, string? UnavailableId = null);

    private sealed class AppRoute(TemporaryOutput output, int pid)
    {
        internal TemporaryOutput Output { get; } = output;
        internal int AudioPid { get; set; } = pid;
        internal string? EndpointId { get; set; }
        internal bool Applied { get; set; }
        internal bool ManuallyChanged { get; set; }
        internal bool RestorePending { get; set; }
    }
}
