using System.Text.Json;

namespace Dropkeeper.Core.Storage;

public sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public Settings Load()
    {
        if (!File.Exists(path)) return new Settings();
        try
        {
            var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Options);
            if (settings is not null) return settings;
        }
        catch (JsonException) { }

        try { File.Move(path, path + ".bak", overwrite: true); }
        catch (IOException) { }
        return new Settings();
    }

    public void Save(Settings s)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s, Options));
        File.Move(tmp, path, overwrite: true);
    }
}
