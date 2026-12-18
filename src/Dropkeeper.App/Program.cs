using Avalonia;
using Avalonia.Controls;
using Dropkeeper.App.Services;
using Dropkeeper.Core.Storage;

namespace Dropkeeper.App;

internal static class Program
{
    private static readonly TimeSpan SignalTimeout = TimeSpan.FromSeconds(5);

    [STAThread]
    public static void Main(string[] args)
    {
        var dataDir = AppPaths.EnsureDataDir();
        ApplyLanguage();
        using var instance = SingleInstance.TryAcquire(dataDir);
        if (instance is null)
        {
            // Already running: bring that window up and leave.
            SingleInstance.SignalAsync(dataDir, SignalTimeout).GetAwaiter().GetResult();
            return;
        }
        App.Instance = instance;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    /// <summary>Before any window: every text is read in the saved language. A busy file means English.</summary>
    private static void ApplyLanguage()
    {
        string? language = null;
        try { language = new SettingsStore(AppPaths.SettingsFile).Load().Language; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Localization.Apply(language);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect();
}
