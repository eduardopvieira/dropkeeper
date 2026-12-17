namespace Dropkeeper.Core.Storage;

public static class AppPaths
{
    private static string? _dataDirOverride;

    public static string DataDir
    {
        get => _dataDirOverride ?? DefaultDataDir();
        internal set => _dataDirOverride = value;
    }

    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string LogDir => Path.Combine(DataDir, "logs");
    public static string CoverCacheDir => Path.Combine(DataDir, "covers");

    private static string DefaultDataDir()
    {
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dropkeeper");

        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var baseDir = !string.IsNullOrWhiteSpace(xdg) && Path.IsPathRooted(xdg)
            ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.Combine(baseDir, "dropkeeper");
    }
}
