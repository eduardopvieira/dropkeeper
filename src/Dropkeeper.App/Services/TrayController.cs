using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Dropkeeper.App.Resources;
using Dropkeeper.Core.Farming;
using Tmds.DBus.Protocol;

namespace Dropkeeper.App.Services;

/// <summary>
/// The tray icon and its menu: "Abrir", "Pausar"/"Retomar", "Atualizar" and "Sair". The pause label follows the user's
/// own pause (<see cref="SetPaused"/>), not the Farmer status, where an error or an expired login outranks it.
/// </summary>
public sealed class TrayController : IDisposable
{
    private readonly TrayIcon _tray;
    private readonly NativeMenuItem _pauseItem;
    private readonly Dictionary<string, WindowIcon> _icons = [];
    private bool _paused;

    public event Action? OpenRequested;
    public event Action? PauseRequested;
    public event Action? ResumeRequested;
    public event Action? RefreshRequested;
    public event Action? ExitRequested;

    public TrayController(Application app, FarmerSnapshot initial)
    {
        var open = new NativeMenuItem(Strings.TrayOpen);
        open.Click += (_, _) => OpenRequested?.Invoke();
        _pauseItem = new NativeMenuItem(Strings.TrayPause);
        _pauseItem.Click += (_, _) => (_paused ? ResumeRequested : PauseRequested)?.Invoke();
        var refresh = new NativeMenuItem(Strings.TrayRefresh);
        refresh.Click += (_, _) => RefreshRequested?.Invoke();
        var exit = new NativeMenuItem(Strings.TrayExit);
        exit.Click += (_, _) => ExitRequested?.Invoke();

        _tray = new TrayIcon { Menu = [open, _pauseItem, refresh, new NativeMenuItemSeparator(), exit] };
        _tray.Clicked += (_, _) => OpenRequested?.Invoke();
        Update(initial);
        TrayIcon.SetIcons(app, [_tray]);
    }

    /// <summary>Call on the UI thread.</summary>
    public void Update(FarmerSnapshot snapshot)
    {
        var (asset, tooltip) = TrayState.For(snapshot.Status);
        _tray.Icon = Icon(asset);
        _tray.ToolTipText = snapshot is { Status: FarmerStatus.Error, Error: { } error } ? $"{tooltip}: {Localization.Describe(error)}" : tooltip;
    }

    /// <summary>Call on the UI thread when the user paused or resumed, from here or from the main window.</summary>
    public void SetPaused(bool paused)
    {
        _paused = paused;
        _pauseItem.Header = paused ? Strings.TrayResume : Strings.TrayPause;
    }

    /// <summary>
    /// Whether a tray host exists. Windows always has one. On Linux the icon only shows when a
    /// StatusNotifierItem host owns <c>org.kde.StatusNotifierWatcher</c> on the session bus.
    /// </summary>
    public static async Task<bool> IsSupportedAsync()
    {
        if (!OperatingSystem.IsLinux()) return true;
        try
        {
            if (DBusAddress.Session is not { } address) return false;
            using var bus = new DBusConnection(address);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await bus.ConnectAsync().AsTask().WaitAsync(timeout.Token);
            var names = await bus.ListServicesAsync().WaitAsync(timeout.Token);
            return names.Contains("org.kde.StatusNotifierWatcher");
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _tray.IsVisible = false;
        _tray.Dispose();
    }

    private WindowIcon Icon(string asset)
    {
        if (!_icons.TryGetValue(asset, out var icon))
        {
            using var stream = AssetLoader.Open(new Uri($"avares://Dropkeeper.App/Assets/{asset}.png"));
            _icons[asset] = icon = new WindowIcon(stream);
        }
        return icon;
    }
}
