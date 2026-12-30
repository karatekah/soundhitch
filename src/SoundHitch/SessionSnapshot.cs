namespace SoundHitch;

internal sealed record SessionRow(uint ProcessId, string Application, string Display,
    string Rule, string ConfiguredOutput, string ActualOutput, string Status);

internal enum RouteIndicator { Neutral, Match, Fixed, Followed, Attention }

internal sealed record OverviewRow(string? Path, string Application, string Display, string Output,
    string Status, RouteIndicator Indicator, int SessionCount);

internal sealed record AppSessions(string? Path, IEnumerable<AudioSession> Sessions,
    string?[] DisplayNames, DesktopRouter.OutputTarget? Target, bool Conflict, bool Following);

internal sealed class SessionSnapshot(IReadOnlyList<AppSessions> apps,
    IReadOnlyDictionary<string, DesktopDisplay> displays, IReadOnlyList<AudioEndpoint> outputs)
{
    // With idle playback we skip querying device names but still know if Windows has any outputs.
    internal static readonly SessionSnapshot Empty = new([], new Dictionary<string, DesktopDisplay>(), [])
        { HasOutputs = true };
    internal static readonly SessionSnapshot NoOutputs = new([], new Dictionary<string, DesktopDisplay>(), []);
    internal IReadOnlyList<AppSessions> Apps => apps;
    private readonly string? defaultId = outputs.FirstOrDefault(output => output.IsDefault)?.Id;
    private bool HasOutputs { get; init; } = outputs.Count != 0;
    internal bool WaitingForDevices => !HasOutputs ||
        (defaultId is null && Apps.Any(app => app.Target is { EndpointId: null }));

    internal bool CanApply(DesktopRouter.OutputTarget target) => target.EndpointId is not null || defaultId is not null;

    internal static SessionSnapshot Analyze(IReadOnlyList<AudioSession> sessions, IReadOnlyList<DesktopWindow> windows,
        IReadOnlyList<DesktopDisplay> screens, IReadOnlyList<AudioEndpoint> outputs, Func<int, string?> getPath,
        IReadOnlyDictionary<string, string?> assignments, IReadOnlyDictionary<string, string?> exceptions,
        IReadOnlyDictionary<string, WindowIdentity> references)
    {
        var displays = screens.ToDictionary(screen => screen.DeviceName, StringComparer.OrdinalIgnoreCase);
        var available = outputs.Select(output => output.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var byApp = sessions.ToLookup(session => getPath((int)session.ProcessId), StringComparer.OrdinalIgnoreCase);
        var appWindows = windows.ToLookup(window => getPath(window.ProcessId), StringComparer.OrdinalIgnoreCase);
        var apps = new List<AppSessions>();
        foreach (var group in byApp)
        {
            string? path = group.Key;
            if (path is null)
            {
                // Unreadable processes have no shared executable identity.
                foreach (var process in group.GroupBy(session => session.ProcessId))
                {
                    apps.Add(new AppSessions(null, process, [], null, false, false));
                }
                continue;
            }

            WindowIdentity? reference = references.TryGetValue(path, out var window) && !exceptions.ContainsKey(path)
                ? window : null;
            string?[] names = DesktopRouter.GetRoutingDisplays(appWindows[path], reference).ToArray();
            var target = DesktopRouter.ResolveOutput(path, names, displays, assignments, exceptions, available);
            bool conflict = target is null && DesktopRouter.HasConflictingDisplays(names, displays, assignments);
            apps.Add(new AppSessions(path, group, names, target, conflict, reference is not null));
        }

        return new SessionSnapshot(apps, displays, outputs);
    }

    private string DisplayNumbers(AppSessions app)
    {
        var numbers = app.DisplayNames.OfType<string>().Select(name => displays.GetValueOrDefault(name)?.Number);
        string display = string.Join(", ", numbers.OfType<string>().Distinct().Order());
        return display.Length == 0 ? "—" : display;
    }

    internal IEnumerable<OverviewRow> OverviewRows()
    {
        var labels = AudioEndpoint.Labels(outputs);
        foreach (var app in Apps)
        {
            var first = app.Sessions.First();
            string[] devices = app.Sessions.Select(session => session.EndpointId)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(id => labels.GetValueOrDefault(id) ?? id)
                .Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
            var (status, indicator) = Compare(app, first, defaultId);
            if (devices.Length > 1 && !app.Conflict)
            {
                (status, indicator) = ("Multiple outputs", RouteIndicator.Attention);
            }
            else if (indicator == RouteIndicator.Match)
            {
                (status, indicator) = app.Target is { DisplayKey: null } ? ("Fixed output", RouteIndicator.Fixed)
                    : app.Following ? ("Followed window", RouteIndicator.Followed)
                    : ("Display rule", RouteIndicator.Match);
            }

            string name = Path.GetFileNameWithoutExtension(app.Path) ?? $"Unknown app (PID {first.ProcessId})";
            yield return new OverviewRow(app.Path, name, DisplayNumbers(app), string.Join("\n", devices),
                status, indicator, app.Sessions.Count());
        }
    }

    internal IEnumerable<SessionRow> Rows()
    {
        var labels = AudioEndpoint.Labels(outputs);
        foreach (var app in Apps)
        {
            string display = DisplayNumbers(app);
            string rule = app.Target is { DisplayKey: null } ? "Fixed" : app.Following ? "Followed window" :
                app.Target is not null ? "Display" : "—";
            string configured = app.Target switch
            {
                null => "—",
                { UnavailableId: not null } => "Unavailable device",
                { EndpointId: null } => "Windows default",
                { } target => labels[target.EndpointId]
            };
            foreach (var session in app.Sessions)
            {
                yield return new SessionRow(session.ProcessId, Path.GetFileName(app.Path) ?? "Unknown app", display, rule,
                    configured, labels.GetValueOrDefault(session.EndpointId) ?? session.EndpointId,
                    Compare(app, session, defaultId).Status);
            }
        }
    }

    private static (string Status, RouteIndicator Indicator) Compare(AppSessions app, AudioSession session, string? defaultId)
    {
        if (app.Path is null)
        {
            return ("App unavailable", RouteIndicator.Neutral);
        }
        if (app.Conflict)
        {
            return ("Display conflict", RouteIndicator.Attention);
        }
        if (app.Target is not { } target)
        {
            if (app.DisplayNames.Length == 0)
            {
                return ("No window", RouteIndicator.Neutral);
            }
            return (app.DisplayNames.Contains(null) ? "Waiting for window" : "No assignment", RouteIndicator.Neutral);
        }

        string? expected = target.EndpointId ?? defaultId;
        if (expected is null)
        {
            return ("Default unknown", RouteIndicator.Attention);
        }
        if (!string.Equals(session.EndpointId, expected, StringComparison.OrdinalIgnoreCase))
        {
            return ("Different output", RouteIndicator.Attention);
        }
        return target.UnavailableId is not null
            ? ("Using default", RouteIndicator.Attention) : ("Matches", RouteIndicator.Match);
    }
}
