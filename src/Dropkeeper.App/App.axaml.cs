using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Dropkeeper.App.Resources;
using Dropkeeper.App.Services;
using Dropkeeper.App.ViewModels;
using Dropkeeper.App.Views;
using Dropkeeper.Core.Badges;
using Dropkeeper.Core.Farming;
using Dropkeeper.Core.Steam;
using Dropkeeper.Core.Storage;
using Microsoft.Extensions.Logging;

namespace Dropkeeper.App;

/// <summary>
/// The shell: builds the session and the Farmer, owns the tray and the windows. With a tray, X hides
/// the window and only the tray's "Sair" exits; without one, X exits (ruling R13).
/// </summary>
public partial class App : Application
{
    private static readonly TimeSpan ExitStepTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Marks a window (in <see cref="Window.Tag"/>) whose close must really close it.</summary>
    private static readonly object CloseToken = new();

    private readonly CancellationTokenSource _cts = new();
    private readonly RedactingLog _log = new();
    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private ITokenStore? _store;
    private SteamSession? _session;
    private SteamBadgeSource? _badges;
    private Farmer? _farmer;
    private Task? _farmerRun;
    private INotifier? _notifier;
    private TrayController? _tray;
    private bool _trayAvailable;
    private bool _loggedIn;
    private bool _resuming;
    private bool _exiting;
    private FarmerStatus? _lastStatus;
    private MainWindow? _main;
    private LoginWindow? _login;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _desktop = desktop;
            _ = StartAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private async Task StartAsync()
    {
        try
        {
            var runner = new ProcessRunner();
            _notifier = OperatingSystem.IsWindows() ? new WindowsNotifier(runner) : new LinuxNotifier(runner);
            _store = await TokenStoreFactory.CreateAsync(runner);
            _session = new SteamSession(_store, _log);
            _badges = new SteamBadgeSource(_session);
            _farmer = new Farmer(_session, _badges, new SettingsStore(AppPaths.SettingsFile), TimeProvider.System);

            _trayAvailable = await TrayController.IsSupportedAsync();
            _tray = new TrayController(this, _farmer.Current);
            _tray.OpenRequested += Open;
            _tray.PauseRequested += _farmer.Pause;
            _tray.ResumeRequested += _farmer.Resume;
            _tray.ExitRequested += () => _ = ExitAsync();
            _farmer.Changed += OnFarmerChanged;

            // Started before logging in (ruling R11): the Farmer learns the session state, including a game
            // already open elsewhere, only from events. Started on the UI thread so Changed arrives here.
            _farmerRun = _farmer.RunAsync(_cts.Token);

            _resuming = true;
            var resumed = await _session.TryResumeAsync(_cts.Token);
            _resuming = false;
            if (resumed) OnLoggedIn();
            else ShowLogin();
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Startup failed");
            _resuming = false;
            if (_session is null) _desktop?.Shutdown(1); // nothing to show: no session, maybe no tray
            else ShowLogin(forceQr: true);
        }
    }

    private void OnFarmerChanged(FarmerSnapshot snapshot)
    {
        if (_exiting) return;
        _tray?.Update(snapshot);

        var previous = _lastStatus;
        _lastStatus = snapshot.Status;
        if (snapshot.Status == previous) return;

        if (snapshot.Status == FarmerStatus.Done)
        {
            _notifier?.Show(Strings.AppName, Strings.NotifyDone);
        }
        else if (snapshot.Status == FarmerStatus.NeedsLogin && _loggedIn)
        {
            _loggedIn = false;
            _notifier?.Show(Strings.AppName, Strings.NotifyLoginAgain);
            _main?.Hide();
            ShowLogin();
        }
    }

    private void OnLoggedIn()
    {
        _loggedIn = true;
        if (_login is { } login)
        {
            _login = null;
            (login.DataContext as LoginViewModel)?.StartCommand.Cancel();
            CloseForReal(login);
        }
        ShowMain();
    }

    /// <summary>While the stored login is being resumed, "Abrir" never starts a competing QR login.</summary>
    private void Open()
    {
        if (_loggedIn || _resuming) ShowMain();
        else ShowLogin();
    }

    private void ShowMain()
    {
        if (_main is null)
        {
            _main = new MainWindow();
            HideOnClose(_main);
        }
        Activate(_main);
    }

    /// <summary>
    /// Shows the login window. The QR starts only when a login is really needed (the session, or the Farmer
    /// after the web session expired, says NeedsLogin) and no resume is in flight, or when startup failed.
    /// </summary>
    private void ShowLogin(bool forceQr = false)
    {
        if (_exiting || _session is null || _store is null) return;
        if (_login is null)
        {
            var vm = new LoginViewModel(_session, _store);
            vm.LoggedIn += OnLoggedIn;
            _login = new LoginWindow { DataContext = vm };
            HideOnClose(_login);
        }
        Activate(_login);
        var needed = forceQr
            || (!_resuming && (_session.Status == SessionStatus.NeedsLogin || _lastStatus == FarmerStatus.NeedsLogin));
        if (needed && _login.DataContext is LoginViewModel { StartCommand.IsRunning: false, CanRetry: false } idle)
            idle.StartCommand.Execute(null);
    }

    private static void Activate(Window window)
    {
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    private void HideOnClose(Window window) => window.Closing += (_, e) =>
    {
        if (_exiting || ReferenceEquals(window.Tag, CloseToken)) return;
        e.Cancel = true;
        // Without a tray (no host, or startup failed before it existed) closing is the only way out (ruling R13).
        if (_trayAvailable && _tray is not null) window.Hide();
        else _ = ExitAsync();
    };

    private static void CloseForReal(Window window)
    {
        window.Tag = CloseToken;
        window.Close();
    }

    /// <summary>The tray's "Sair": stops farming, clears the games played on Steam, disconnects and exits.</summary>
    private async Task ExitAsync()
    {
        if (_exiting) return;
        _exiting = true;
        (_login?.DataContext as LoginViewModel)?.StartCommand.Cancel();
        await _cts.CancelAsync();

        if (_farmerRun is not null)
            await Task.WhenAny(_farmerRun, Task.Delay(ExitStepTimeout));
        if (_session is not null)
        {
            try
            {
                await _session.SetGamesPlayedAsync([]).WaitAsync(ExitStepTimeout);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Could not clear the games played on exit");
            }
            try
            {
                await _session.DisposeAsync().AsTask().WaitAsync(ExitStepTimeout);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Could not dispose the Steam session on exit");
            }
        }
        _badges?.Dispose();
        _tray?.Dispose();
        _desktop?.Shutdown();
    }
}
