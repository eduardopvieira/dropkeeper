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

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect();
}
