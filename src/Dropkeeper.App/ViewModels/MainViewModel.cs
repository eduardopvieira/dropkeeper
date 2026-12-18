using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dropkeeper.App.Resources;
using Dropkeeper.App.Services;
using Dropkeeper.Core.Farming;
using Dropkeeper.Core.Steam;

namespace Dropkeeper.App.ViewModels;

/// <summary>
/// The main window: status, card count and the game list, fed by the Farmer's snapshots (raised on the UI
/// thread). Opening the other windows and going back to the QR are left to the shell through events.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly Farmer _farmer;
    private readonly ISteamSession _session;
    private readonly CoverCache _covers;
    private readonly Dictionary<uint, GameRowViewModel> _rows = [];
    private readonly TimeProvider _time;

    /// <summary>
    /// After "Atualizar", the button waits this long: each refresh reads Steam's badge pages, and clicking
    /// again and again could get those requests rate-limited.
    /// </summary>
    internal static readonly TimeSpan RefreshCooldown = TimeSpan.FromSeconds(30);

    /// <summary>How long the "collection updated" notice stays on screen.</summary>
    internal static readonly TimeSpan NoticeDuration = TimeSpan.FromSeconds(6);

    private readonly CardDropTracker _drops = new();
    private readonly object _dropsGate = new();
    private int _cardsSinceRefresh;
    private int _noticeVersion;

    public MainViewModel(Farmer farmer, ISteamSession session, CoverCache covers, TimeProvider? time = null)
    {
        _farmer = farmer;
        _time = time ?? TimeProvider.System;
        _session = session;
        _covers = covers;
        _farmer.Changed += Apply;
        Apply(farmer.Current);
    }

    /// <summary>Raised on the UI thread after "Sair da conta" logged out: the shell shows the QR again.</summary>
    public event Action? LoggedOut;

    public event Action? OpenBlocklistRequested;
    public event Action? OpenSettingsRequested;

    public ObservableCollection<GameRowViewModel> Games { get; } = [];

    [ObservableProperty]
    public partial string StatusText { get; private set; } = "";

    /// <summary>Theme key of the status dot.</summary>
    [ObservableProperty]
    public partial string StatusBrushKey { get; private set; } = "Neutral";

    [ObservableProperty]
    public partial string CardsText { get; private set; } = "";

    [ObservableProperty]
    public partial string AccountName { get; private set; } = "";

    /// <summary>
    /// The user's own pause. Tracked here, not read from the Farmer status, because an error or an expired
    /// login outranks the pause there.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PauseLabel))]
    public partial bool IsPaused { get; private set; }

    public string PauseLabel => IsPaused ? Strings.TrayResume : Strings.TrayPause;

    /// <summary>A short message after an action failed; cleared by the next action.</summary>
    [ObservableProperty]
    public partial string? ErrorText { get; private set; }

    /// <summary>Shows a message from the shell (e.g. the login could not be saved) in the error line.</summary>
    public void ShowNotice(string text) => ErrorText = text;

    /// <summary>Pauses or resumes farming; used by the button and by the tray menu.</summary>
    public void SetPaused(bool paused)
    {
        if (paused == IsPaused) return;
        IsPaused = paused;
        if (paused) _farmer.Pause();
        else _farmer.Resume();
    }

    [RelayCommand]
    private void PauseResume() => SetPaused(!IsPaused);

    /// <summary>True while the badges are being read (the refresh icon spins).</summary>
    [ObservableProperty]
    public partial bool IsRefreshing { get; private set; }

    /// <summary>True while the button waits out <see cref="RefreshCooldown"/>; it shows the seconds left.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RefreshTip))]
    public partial bool IsCoolingDown { get; private set; }

    /// <summary>Seconds left of the cooldown, as the button's text.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RefreshTip))]
    public partial string CooldownText { get; private set; } = "";

    public string RefreshTip => IsCoolingDown ? string.Format(Strings.RefreshCooldownTip, CooldownText) : Strings.RefreshTip;

    /// <summary>The "collection updated" notice that slides in from the top; null when none is showing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNoticeVisible))]
    public partial string? NoticeText { get; private set; }

    public bool IsNoticeVisible => NoticeText is not null;

    /// <summary>
    /// "Atualizar": reads every badge now and says what came in, then stays disabled for
    /// <see cref="RefreshCooldown"/> counting the seconds down. The command runs until the cooldown ends, so it
    /// cannot start again before that.
    /// </summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsRefreshing = true;
        try { await _farmer.RefreshAsync(); }
        finally { IsRefreshing = false; }
        ShowRefreshNotice();

        IsCoolingDown = true;
        try
        {
            for (var left = (int)RefreshCooldown.TotalSeconds; left > 0; left--)
            {
                CooldownText = left.ToString();
                await Task.Delay(TimeSpan.FromSeconds(1), _time);
            }
        }
        finally
        {
            IsCoolingDown = false;
            CooldownText = "";
        }
    }

    /// <summary>
    /// Tells how many cards came in since the last "Atualizar" (or since the app opened), unless the read left the
    /// Farmer without a trustworthy list (then the status already says what is wrong).
    /// </summary>
    private void ShowRefreshNotice()
    {
        int cards;
        lock (_dropsGate)
        {
            cards = _cardsSinceRefresh;
            _cardsSinceRefresh = 0;
        }
        if (_farmer.Current.Status is FarmerStatus.Connecting or FarmerStatus.NeedsLogin or FarmerStatus.Error) return;

        NoticeText = cards switch
        {
            0 => Strings.RefreshNoticeNone,
            1 => Strings.RefreshNoticeOne,
            _ => string.Format(Strings.RefreshNoticeMany, cards),
        };
        _ = HideNoticeLaterAsync(++_noticeVersion);
    }

    private async Task HideNoticeLaterAsync(int version)
    {
        await Task.Delay(NoticeDuration, _time);
        if (version == _noticeVersion) NoticeText = null; // a newer notice keeps its own time
    }

    /// <summary>The mode in use: from the Farmer's snapshots, or the user's click until the next one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsModeAuto), nameof(IsModeSolo), nameof(IsModeMulti), nameof(ModeHint))]
    public partial FarmStrategy Mode { get; private set; }

    public bool IsModeAuto => Mode == FarmStrategy.Auto;
    public bool IsModeSolo => Mode == FarmStrategy.Solo;
    public bool IsModeMulti => Mode == FarmStrategy.Multi;

    private FarmOptions _modeOptions = new();

    /// <summary>One line under the band saying what the mode does, with the values from the settings.</summary>
    public string ModeHint => Mode switch
    {
        FarmStrategy.Solo => string.Format(Strings.ModeSoloHint, _modeOptions.SoloLimit.TotalHours),
        FarmStrategy.Multi => string.Format(Strings.ModeMultiHint, _modeOptions.MaxConcurrentGames),
        _ => string.Format(Strings.ModeAutoHint, _modeOptions.HoursUntilCardDrops),
    };

    [RelayCommand]
    private void SetMode(FarmStrategy mode)
    {
        if (mode == Mode) return;
        try
        {
            _farmer.SetStrategy(mode);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ErrorText = Strings.ErrorSettingsBusy;
            return;
        }
        ErrorText = null;
        Mode = mode;
    }

    private Func<Task>? _applyUpdate;

    /// <summary>"Dropkeeper 0.2.0 is available."; null hides the update bar.</summary>
    [ObservableProperty]
    public partial string? UpdateText { get; private set; }

    /// <summary>"Update" when this copy can install it, "Download" when it can only open the release page.</summary>
    [ObservableProperty]
    public partial string UpdateButtonText { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallUpdateCommand))]
    public partial bool IsUpdating { get; private set; }

    /// <summary>Shows the update bar. <paramref name="apply"/> installs it; it throws when that fails.</summary>
    public void ShowUpdate(string version, bool canInstall, Func<Task> apply)
    {
        _applyUpdate = apply;
        UpdateText = string.Format(Strings.UpdateAvailable, version);
        UpdateButtonText = canInstall ? Strings.UpdateInstall : Strings.UpdateDownload;
    }

    [RelayCommand(CanExecute = nameof(CanInstallUpdate))]
    private async Task InstallUpdateAsync()
    {
        if (_applyUpdate is null) return;
        IsUpdating = true;
        ErrorText = null;
        try { await _applyUpdate(); }
        catch (Exception)
        {
            ErrorText = Strings.UpdateFailed;
        }
        finally { IsUpdating = false; }
    }

    private bool CanInstallUpdate() => !IsUpdating;

    /// <summary>"Later": hides the bar until the next start or the next version.</summary>
    [RelayCommand]
    private void DismissUpdate() => UpdateText = null;

    [RelayCommand]
    private void RunNow(uint appId) => _farmer.RunNow(appId);

    [RelayCommand]
    private void Block(uint appId)
    {
        try
        {
            _farmer.Block(appId);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ErrorText = Strings.ErrorSettingsBusy;
            return;
        }
        ErrorText = null;
        // Gone at once; the Farmer's next snapshot marks it blocked.
        if (_rows.Remove(appId, out var row)) Games.Remove(row);
    }

    [RelayCommand]
    private async Task LogoutAsync()
    {
        try
        {
            await _session.LogoutAsync();
        }
        catch (Exception)
        {
            ErrorText = Strings.ErrorLogout;
            return;
        }
        ErrorText = null;
        LoggedOut?.Invoke();
    }

    [RelayCommand]
    private void OpenBlocklist() => OpenBlocklistRequested?.Invoke();

    [RelayCommand]
    private void OpenSettings() => OpenSettingsRequested?.Invoke();

    internal void Apply(FarmerSnapshot snapshot)
    {
        var dropped = _drops.Observe(snapshot).Sum(d => d.Cards);
        if (dropped > 0)
            lock (_dropsGate) _cardsSinceRefresh += dropped;
        (StatusText, StatusBrushKey) = snapshot.Status switch
        {
            FarmerStatus.Farming => (Strings.StatusFarming, "Accent"),
            FarmerStatus.Done => (Strings.StatusDone, "Accent"),
            FarmerStatus.Connecting => (Strings.StatusConnecting, "AccentAccum"),
            FarmerStatus.PausedByUser => (Strings.StatusPaused, "Warning"),
            FarmerStatus.PlayingElsewhere => (Strings.StatusPlayingElsewhere, "Warning"),
            FarmerStatus.NeedsLogin => (Strings.StatusNeedsLogin, "Danger"),
            _ => (snapshot.Error is { } error ? string.Format(Strings.ErrorFormat, Localization.Describe(error)) : Strings.StatusError, "Danger"),
        };
        CardsText = snapshot.GameCount == 1
            ? string.Format(Strings.CardsFormatOne, snapshot.TotalCards)
            : string.Format(Strings.CardsFormat, snapshot.TotalCards, snapshot.GameCount);
        AccountName = _session.AccountName ?? "";
        if (snapshot.Options is { } options)
        {
            _modeOptions = options;
            Mode = options.Strategy;
            OnPropertyChanged(nameof(ModeHint)); // the values may change while the mode stays
        }
        UpdateRows(snapshot.Games.Where(g => g.State != GameRowState.Blocked).ToList());
    }

    /// <summary>Updates rows in place by app id (same instances, moved when the order changed).</summary>
    private void UpdateRows(List<GameRow> rows)
    {
        var keep = rows.Select(r => r.AppId).ToHashSet();
        for (var i = Games.Count - 1; i >= 0; i--)
        {
            if (keep.Contains(Games[i].AppId)) continue;
            _rows.Remove(Games[i].AppId);
            Games.RemoveAt(i);
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (_rows.TryGetValue(row.AppId, out var vm))
            {
                vm.Update(row);
                var at = Games.IndexOf(vm);
                if (at != i) Games.Move(at, i);
            }
            else
            {
                vm = new GameRowViewModel(row);
                _rows[row.AppId] = vm;
                Games.Insert(i, vm);
                _ = LoadCoverAsync(vm);
            }
        }
    }

    private async Task LoadCoverAsync(GameRowViewModel row) => row.CoverPath = await _covers.GetPathAsync(row.AppId);
}
