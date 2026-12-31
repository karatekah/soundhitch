using System.Text.Json;

namespace SoundHitch;

internal sealed record RoutingProfile(string Name, Dictionary<string, string?> Assignments,
    Dictionary<string, string?> Exceptions);

internal sealed class ProfileStore
{
    internal const int MaxNameLength = 50;
    private sealed record Saved(string Active, IReadOnlyList<RoutingProfile> Profiles);
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private readonly string path;

    internal IReadOnlyList<RoutingProfile> Profiles { get; private set; }
    internal RoutingProfile Active { get; private set; }

    private ProfileStore(string path, IReadOnlyList<RoutingProfile> profiles, RoutingProfile active)
    {
        this.path = path;
        Profiles = profiles;
        Active = active;
    }

    internal static ProfileStore Load(string directory, Func<RoutingProfile> legacy)
    {
        string path = Path.Combine(directory, "profiles.json");
        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            var first = Copy(legacy());
            return new ProfileStore(path, [first], first);
        }

        var saved = JsonSerializer.Deserialize<Saved>(json, new JsonSerializerOptions { AllowDuplicateProperties = false });
        if (saved?.Profiles is not { Count: > 0 })
            throw new JsonException("At least one profile is required.");

        try
        {
            var profiles = saved.Profiles.Select(Copy).ToArray();
            if (profiles.DistinctBy(profile => profile.Name, Names).Count() != profiles.Length)
                throw new JsonException("Profile names must be unique.");
            var active = profiles.FirstOrDefault(profile => Names.Equals(profile.Name, saved.Active))
                ?? throw new JsonException("The active profile is missing.");
            return new ProfileStore(path, profiles, active);
        }
        catch (ArgumentException error)
        {
            throw new JsonException("Invalid profile data.", error);
        }
    }

    internal void Create(string name)
    {
        var profile = new RoutingProfile(NewName(name), new(Names), new(Names));
        Commit([.. Profiles, profile], profile);
    }

    internal void Duplicate(string source, string name)
    {
        var profile = Copy(Find(source) with { Name = NewName(name) });
        Commit([.. Profiles, profile], profile);
    }

    internal void Rename(string source, string name)
    {
        var profile = Find(source);
        Replace(profile, profile with { Name = NewName(name, profile) });
    }

    internal void Delete(string name)
    {
        var profile = Find(name);
        if (Profiles.Count == 1)
            throw new InvalidOperationException("Keep at least one profile.");
        var remaining = Profiles.Where(item => item != profile).ToArray();
        Commit(remaining, Active == profile ? remaining[0] : Active);
    }

    internal void Switch(string name)
    {
        var profile = Find(name);
        if (profile != Active) Commit(Profiles, profile);
    }

    internal string AdjacentName(bool previous)
    {
        int index = 0;
        while (Profiles[index] != Active) index++;
        return Profiles[(index + (previous ? -1 : 1) + Profiles.Count) % Profiles.Count].Name;
    }

    internal void SaveAssignments(Dictionary<string, string?> assignments) =>
        Replace(Active, Active with { Assignments = new(assignments, Names) });

    internal void SaveExceptions(Dictionary<string, string?> exceptions) =>
        Replace(Active, Active with { Exceptions = new(exceptions, Names) });

    private RoutingProfile Find(string name) =>
        Profiles.FirstOrDefault(profile => Names.Equals(profile.Name, name))
        ?? throw new ArgumentException("That profile no longer exists.");

    private string NewName(string name, RoutingProfile? current = null)
    {
        string trimmed = ValidateName(name);
        if (Profiles.Any(profile => profile != current && Names.Equals(profile.Name, trimmed)))
            throw new ArgumentException("A profile with that name already exists.");
        return trimmed;
    }

    private static string ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Enter a profile name.");
        name = name.Trim();
        if (name.Length > MaxNameLength || name.Any(char.IsControl))
            throw new ArgumentException($"Use up to {MaxNameLength} characters on one line.");
        return name;
    }

    private static RoutingProfile Copy(RoutingProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return new RoutingProfile(ValidateName(profile.Name), new(profile.Assignments, Names), new(profile.Exceptions, Names));
    }

    private void Replace(RoutingProfile profile, RoutingProfile updated) =>
        Commit(Profiles.Select(item => item == profile ? updated : item).ToArray(), Active == profile ? updated : Active);

    private void Commit(IReadOnlyList<RoutingProfile> profiles, RoutingProfile active)
    {
        // Publish the new selection and rules in memory only after both reach disk together.
        OutputSettings.WriteJson(path, new Saved(active.Name, profiles));
        Profiles = profiles;
        Active = active;
    }
}
