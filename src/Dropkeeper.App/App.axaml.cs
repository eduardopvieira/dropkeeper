using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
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
    private SettingsStore? _settings;
    private CoverCache? _covers;
    private MainViewModel? _mainVm;
    private Task? _farmerRun;
    private INotifier? _notifier;
    private AppUpdater? _updater;

    /// <summary>First update check this long after start, then once a day.</summary>
    private static readonly TimeSpan FirstUpdateCheck = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan UpdateCheckInterval = TimeSpan.FromHours(24);
    private TrayController? _tray;
    private bool _trayAvailable;
    private bool _loggedIn;
    private bool _resuming;
    private bool _exiting;
    private FarmerStatus? _lastStatus;
    private readonly CardDropTracker _cardDrops = new();
    private MainWindow? _main;
    private LoginWindow? _login;
    private BlocklistWindow? _blocklist;
    private SettingsWindow? _settingsWindow;

    /// <summary>The single-instance guard taken by <see cref="Program.Main"/>; null under tests.</summary>
    internal static SingleInstance? Instance { get; set; }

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
            _badges = new SteamBadgeSource(_session, log: _log);
            _settings = new SettingsStore(AppPaths.SettingsFile);
            _farmer = new Farmer(_session, _badges, _settings, TimeProvider.System, _log);
            _covers = new CoverCache(AppPaths.CoverCacheDir);
            var mainVm = _mainVm = new MainViewModel(_farmer, _session, _covers);
            mainVm.LoggedOut += OnLoggedOut;
            mainVm.OpenBlocklistRequested += ShowBlocklist;
            mainVm.OpenSettingsRequested += ShowSettings;

            _trayAvailable = await TrayController.IsSupportedAsync();
            var tray = _tray = new TrayController(this, _farmer.Current);
            tray.OpenRequested += Open;
            // Both the tray and the main window pause through the view model, so their labels agree.
            tray.PauseRequested += () => mainVm.SetPaused(true);
            tray.ResumeRequested += () => mainVm.SetPaused(false);
            // Same command as the window's button, so the cooldown holds for both.
            tray.RefreshRequested += () =>
            {
                if (mainVm.RefreshCommand.CanExecute(null)) mainVm.RefreshCommand.Execute(null);
            };
            mainVm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.IsPaused)) tray.SetPaused(mainVm.IsPaused);
            };
            tray.ExitRequested += () => _ = ExitAsync();
            _farmer.Changed += OnFarmerChanged;

            // Started before logging in (ruling R11): the Farmer learns the session state, including a game
            // already open elsewhere, only from events. Started on the UI thread so Changed arrives here.
            _farmerRun = _farmer.RunAsync(_cts.Token);
            _ = CheckForUpdatesAsync(mainVm, _cts.Token);

            // A second launch asks this one to show its window.
            Instance?.SetShowHandler(() => Dispatcher.UIThread.Post(Open));

            // With a stored login the main window ("Conectando…") shows now, not after the logon.
            var hasLogin = await _store.LoadAsync() is not null;
            _resuming = true;
            if (hasLogin) ShowMain();
            var resumed = await _session.TryResumeAsync(_cts.Token);
            _resuming = false;
            if (resumed) OnLoggedIn();
            else
            {
                _main?.Hide();
                ShowLogin();
            }
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Startup failed");
            _resuming = false;
            _main?.Hide();
            if (_session is null) _desktop?.Shutdown(1); // nothing to show: no session, maybe no tray
            else ShowLogin(forceQr: true);
        }
    }

    private void OnFarmerChanged(FarmerSnapshot snapshot)
    {
        if (_exiting) return;
        _tray?.Update(snapshot);
        NotifyCardDrops(snapshot);

        var previous = _lastStatus;
        _lastStatus = snapshot.Status;
        if (snapshot.Status == previous) return;

        if (snapshot.Status == FarmerStatus.Done)
        {
            _notifier?.Show(Strings.AppName, Strings.NotifyDone);
        }
        else if (snapshot.Status == FarmerStatus.NeedsLogin && _loggedIn && _mainVm?.LogoutCommand.IsRunning != true)
        {
            _loggedIn = false;
            _notifier?.Show(Strings.AppName, Strings.NotifyLoginAgain);
            _main?.Hide();
            ShowLogin();
        }
        else if (previous == FarmerStatus.NeedsLogin && !_loggedIn && _session?.Status == SessionStatus.LoggedIn
                 && _login?.DataContext is LoginViewModel { StartCommand.IsRunning: false })
        {
            // The web session came back by itself (e.g. after a reconnect) before the user pressed "Entrar de novo".
            OnLoggedIn();
        }
    }

    /// <summary>Notifies about the cards that dropped since the previous snapshot (when the settings allow it).</summary>
    private void NotifyCardDrops(FarmerSnapshot snapshot)
    {
        var drops = _cardDrops.Observe(snapshot);
        if (drops.Count > 0 && CardNotificationsAllowed())
            _notifier?.Show(Strings.AppName, CardDropDetector.Message(drops));
    }

    private bool CardNotificationsAllowed()
    {
        try { return _settings?.Load().NotifyCardDrops ?? true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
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
        if (_session?.LoginSaveFailed == true) _mainVm?.ShowNotice(Strings.LoginNotSaved);
    }

    /// <summary>"Sair da conta": the token is gone, so the QR is shown again (forced).</summary>
    private void OnLoggedOut()
    {
        _loggedIn = false;
        if (_blocklist is { } blocklist) CloseForReal(blocklist);
        if (_settingsWindow is { } settings) CloseForReal(settings);
        _main?.Hide();
        ShowLogin(forceQr: true);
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
            _main = new MainWindow { DataContext = _mainVm };
            HideOnClose(_main);
        }
        Activate(_main);
    }

    private void ShowBlocklist()
    {
        if (_settings is null || _farmer is null) return;
        if (_blocklist is null)
        {
            _blocklist = new BlocklistWindow { DataContext = new BlocklistViewModel(_settings, _farmer) };
            _blocklist.Closed += (_, _) => _blocklist = null;
            ShowChild(_blocklist);
        }
        else Activate(_blocklist);
    }

    private void ShowSettings()
    {
        if (_settings is null || _farmer is null) return;
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow { DataContext = new SettingsViewModel(_settings, _farmer) };
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            ShowChild(_settingsWindow);
        }
        else Activate(_settingsWindow);
    }

    /// <summary>Blocklist and settings close for real with X; they sit over the main window when it is shown.</summary>
    private void ShowChild(Window window)
    {
        if (_main is { IsVisible: true } main) window.Show(main);
        else window.Show();
    }

    /// <summary>
    /// Shows the login window. The QR starts by itself only when a login is really needed (the CM session
    /// says NeedsLogin, or the Farmer does while the CM session is down) and no resume is in flight, or when
    /// forced. If only the web session expired and the CM session is still logged in, the window offers
    /// "Entrar de novo" and the user starts the QR (see <see cref="LoginPolicy"/>).
    /// </summary>
    private void ShowLogin(bool forceQr = false)
    {
        if (_exiting || _session is null || _store is null) return;
        if (_login is null)
        {
            var vm = new LoginViewModel(_session, _store, _log);
            vm.LoggedIn += OnLoggedIn;
            _login = new LoginWindow { DataContext = vm };
            HideOnClose(_login);
        }
        Activate(_login);
        if (_login.DataContext is not LoginViewModel { StartCommand.IsRunning: false, CanRetry: false } idle) return;
        switch (LoginPolicy.Decide(forceQr, _resuming, _session.Status, _lastStatus))
        {
            case LoginStart.Qr:
                idle.StartCommand.Execute(null);
                break;
            case LoginStart.AskUser:
                idle.OfferRelogin();
                break;
        }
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
        _covers?.Dispose();
        _tray?.Dispose();
        _updater?.Dispose();
        _desktop?.Shutdown();
    }

    /// <summary>
    /// Once a day (when allowed in the settings), asks GitHub for a newer release and shows the update bar;
    /// the tray notification comes once per version. Local builds (0.0.0-dev) never check.
    /// </summary>
    private async Task CheckForUpdatesAsync(MainViewModel mainVm, CancellationToken ct)
    {
        if (AppUpdater.CurrentVersion is null) return;
        var updater = _updater = new AppUpdater(_log);
        Version? notified = null;
        try
        {
            await Task.Delay(FirstUpdateCheck, ct);
            while (true)
            {
                if (UpdateChecksAllowed() && await updater.CheckAsync(ct) is { } update && update.Version != notified)
                {
                    notified = update.Version;
                    var version = update.Version.ToString(3);
                    _log.LogInformation("Update available: {Version} ({Kind})", version, updater.Kind);
                    var canInstall = update.AssetUrl is not null && updater.Kind != InstallKind.Manual;
                    mainVm.ShowUpdate(version, canInstall, async () =>
                    {
                        if (await updater.ApplyAsync(update, ct)) await ExitAsync();
                    });
                    _notifier?.Show(Strings.AppName, string.Format(Strings.NotifyUpdate, version));
                }
                await Task.Delay(UpdateCheckInterval, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Update checks stopped");
        }
    }

    private bool UpdateChecksAllowed()
    {
        try { return _settings?.Load().CheckForUpdates ?? true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }
}
