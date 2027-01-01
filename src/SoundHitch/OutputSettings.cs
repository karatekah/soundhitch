using System.Text.Json;

namespace SoundHitch;

internal static class OutputSettings
{
    internal static readonly string SettingsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SoundHitch");

    private static readonly JsonSerializerOptions ReadOptions = new() { AllowDuplicateProperties = false };

    internal static ProfileStore LoadProfiles() => LoadProfiles(SettingsDirectory,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DinamicScreenSound"));

    internal static ProfileStore LoadProfiles(string directory, string legacyDirectory)
    {
        Dictionary<string, string?> Read(string filename) =>
            ReadJson<Dictionary<string, string?>>(Path.Combine(directory, filename)) ??
            ReadJson<Dictionary<string, string?>>(Path.Combine(legacyDirectory, filename)) ?? new();

        return ProfileStore.Load(directory, () => new RoutingProfile("Default", Read("outputs.json"), Read("exceptions.json")));
    }

    // Only a missing file permits fallback. A corrupt or inaccessible file must be preserved.
    internal static T? ReadJson<T>(string path) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), ReadOptions) ?? throw new JsonException();
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    internal static void WriteJson<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string pending = path + ".tmp";
        File.WriteAllText(pending, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(pending, path, overwrite: true);
    }
}
