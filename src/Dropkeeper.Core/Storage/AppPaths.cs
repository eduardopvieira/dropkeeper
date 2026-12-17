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

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>Creates the data directory (owner-only on Linux) and returns it. Call once at startup.</summary>
    public static string EnsureDataDir()
    {
        var dir = DataDir;
        EnsurePrivateDirectory(dir);
        return dir;
    }

    /// <summary>Creates <paramref name="dir"/>; outside Windows it is made (or tightened to) 0700.</summary>
    internal static void EnsurePrivateDirectory(string dir)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(dir);
            return;
        }
        Directory.CreateDirectory(dir, OwnerOnly);
        if (File.GetUnixFileMode(dir) != OwnerOnly) File.SetUnixFileMode(dir, OwnerOnly);
    }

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
