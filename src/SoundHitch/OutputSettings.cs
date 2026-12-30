using System.Text.Json;

namespace SoundHitch;

internal static class OutputSettings
{
    internal static readonly string SettingsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SoundHitch");

    internal static Dictionary<string, string?> Load() => Read("outputs.json");

    internal static Dictionary<string, string?> LoadExceptions() => Read("exceptions.json");

    internal static void Save(Dictionary<string, string?> outputs) => Write("outputs.json", outputs);

    internal static void SaveExceptions(Dictionary<string, string?> exceptions) => Write("exceptions.json", exceptions);

    private static Dictionary<string, string?> Read(string filename)
    {
        string path = Path.Combine(SettingsDirectory, filename);
        string json;
        bool import = false;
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
            import = true;
        }

        var saved = JsonSerializer.Deserialize<Dictionary<string, string?>>(json) ?? throw new JsonException();
        var rules = new Dictionary<string, string?>(saved, StringComparer.OrdinalIgnoreCase);
        if (import)
        {
            Write(filename, rules);
        }
        return rules;
    }

    private static void Write(string filename, Dictionary<string, string?> outputs) =>
        WriteJson(Path.Combine(SettingsDirectory, filename), outputs);

    internal static void WriteJson<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string pending = path + ".tmp";
        File.WriteAllText(pending, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(pending, path, overwrite: true);
    }
}
