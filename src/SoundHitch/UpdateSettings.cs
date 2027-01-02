using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundHitch;

internal sealed class UpdateSettings
{
    private sealed record Saved([property: JsonRequired] bool Automatic, DateTimeOffset? LastChecked);
    private readonly string path;
    internal bool Automatic { get; private set; } = true;
    internal DateTimeOffset? LastChecked { get; private set; }
    internal string? Warning { get; private set; }
    internal bool CanEdit { get; } = true;

    internal UpdateSettings(string directory)
    {
        path = Path.Combine(directory, "updates.json");
        try
        {
            if (OutputSettings.ReadJson<Saved>(path) is { } saved)
                (Automatic, LastChecked) = (saved.Automatic, saved.LastChecked);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            CanEdit = Automatic = false;
            Warning = "Could not read updates.json. Only manual checks are available.";
        }
    }

    internal void SetAutomatic(bool automatic)
    {
        if (Save(automatic, LastChecked)) Automatic = automatic;
    }

    internal void RecordCheck(DateTimeOffset time)
    {
        LastChecked = time;
        Save(Automatic, time);
    }

    private bool Save(bool automatic, DateTimeOffset? lastChecked)
    {
        if (!CanEdit) return false;
        try
        {
            OutputSettings.WriteJson(path, new Saved(automatic, lastChecked));
            Warning = null;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Warning = "Could not save update settings. Check write access to the SoundHitch settings folder.";
            return false;
        }
    }
}
