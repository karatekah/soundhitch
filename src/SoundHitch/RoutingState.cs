using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundHitch;

internal sealed class RoutingState
{
    private sealed record Saved([property: JsonRequired] bool Remember, [property: JsonRequired] bool Active);
    private readonly string path;

    internal bool Active { get; private set; }
    internal bool Remember { get; private set; } = true;
    internal string? Warning { get; private set; }

    internal RoutingState(string directory, bool hasRules, bool rulesLoaded = true)
    {
        path = Path.Combine(directory, "routing.json");
        try
        {
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(path)) ?? throw new JsonException();
            Remember = saved.Remember;
            Active = Remember && saved.Active && hasRules && rulesLoaded;
            if (rulesLoaded && !hasRules && saved.Active)
            {
                // A later, unrelated rule must not reactivate an abandoned configuration.
                Save(Remember);
            }
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            // First run, including upgrades from versions without routing.json.
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Warning = "Could not read the last routing state. Routing started paused.";
        }
    }

    internal void SetActive(bool active)
    {
        Active = active;
        if (Remember) Save(true);
    }

    internal void SetRemember(bool remember)
    {
        if (Save(remember)) Remember = remember;
    }

    private bool Save(bool remember)
    {
        try
        {
            OutputSettings.WriteJson(path, new Saved(remember, remember && Active));
            Warning = null;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Warning = "Could not save the routing state. The previous setting may apply next time.";
            return false;
        }
    }
}
