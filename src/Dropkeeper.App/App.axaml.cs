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
/// The shell: builds the session and the Farmer, owns the tray and the windows. Windows never close
/// on X (they hide to the tray, or minimize when there is no tray); only the tray's "Sair" exits.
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

            if (await _session.TryResumeAsync(_cts.Token)) OnLoggedIn();
            else ShowLogin();
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Startup failed");
            if (_session is null) _desktop?.Shutdown(1); // nothing to show: no session, maybe no tray
            else ShowLogin();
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
            CloseForReal(login);
        }
        ShowMain();
    }

    private void Open()
    {
        if (_loggedIn) ShowMain();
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

    private void ShowLogin()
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
        if (_login.DataContext is LoginViewModel { StartCommand.IsRunning: false, CanRetry: false } idle)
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
        if (_trayAvailable) window.Hide();
        else window.WindowState = WindowState.Minimized;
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
