using System.Text.Json;

namespace SoundHitch;

internal static class OutputSettings
{
    internal static readonly string SettingsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SoundHitch");

    internal static ProfileStore LoadProfiles() => ProfileStore.Load(SettingsDirectory,
        () => new RoutingProfile("Default", Read("outputs.json"), Read("exceptions.json")));

    private static Dictionary<string, string?> Read(string filename)
    {
        string path = Path.Combine(SettingsDirectory, filename);
        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            string legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DinamicScreenSound", filename);
            if (!File.Exists(legacy))
            {
                return new(StringComparer.OrdinalIgnoreCase);
            }
            json = File.ReadAllText(legacy);
        }

        var saved = JsonSerializer.Deserialize<Dictionary<string, string?>>(json) ?? throw new JsonException();
        return new Dictionary<string, string?>(saved, StringComparer.OrdinalIgnoreCase);
    }

    internal static void WriteJson<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string pending = path + ".tmp";
        File.WriteAllText(pending, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(pending, path, overwrite: true);
    }
}
