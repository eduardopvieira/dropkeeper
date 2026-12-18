using System.Threading.Channels;
using Dropkeeper.Core.Badges;
using Dropkeeper.Core.Steam;
using Dropkeeper.Core.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dropkeeper.Core.Farming;

/// <summary>
/// Drives farming: reads badges, plans, declares games and re-checks. Every state change runs on one
/// async loop fed by a channel, so session events and user actions never race each other.
/// The Farmer never logs in; it reacts to the session's status. One <see cref="RunAsync"/> per instance.
/// </summary>
public sealed class Farmer(
    ISteamSession session, IBadgeSource badges, SettingsStore settings, TimeProvider time, ILogger? log = null)
{
    internal static readonly TimeSpan MinFarmingDelayAfterBlock = TimeSpan.FromSeconds(60);
    internal static readonly TimeSpan SessionReplacedAfter = TimeSpan.FromMinutes(2);
    internal const string SessionReplacedMessage = "Sessão substituída por outro login";

    /// <summary>
    /// A logged-out web page is not proof that the login is gone (maintenance, anti-bot or layout pages
    /// look the same). While the CM session is logged in, a new login is asked for only after this many
    /// expired reads in a row, spanning at least <see cref="WebFailureIntervals"/> check intervals.
    /// </summary>
    internal const int WebFailuresBeforeLogin = 3;
    internal const int WebFailureIntervals = 2;

    private readonly ILogger _log = log ?? NullLogger.Instance;

    private abstract record FarmerSignal;
    private sealed record StatusSignal(SessionStatus Status) : FarmerSignal;
    private sealed record PlayingBlockedSignal(bool Blocked) : FarmerSignal;
    private sealed record NewItemsSignal : FarmerSignal;
    private sealed record PauseSignal(bool Paused) : FarmerSignal;
    private sealed record RunNowSignal(uint AppId) : FarmerSignal;
    private sealed record ReplanSignal : FarmerSignal;
    private sealed record StrategySignal(FarmStrategy Strategy) : FarmerSignal;
    private sealed record RefreshSignal(TaskCompletionSource Done, bool ClearRunNow) : FarmerSignal;

    private readonly Channel<FarmerSignal> _signals =
        Channel.CreateUnbounded<FarmerSignal>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Lock _settingsGate = new();
    private SynchronizationContext? _context;
    private volatile FarmerSnapshot _current = new(FarmerStatus.Connecting, [], 0, 0, 0, 0, null);

    // Loop state: touched only by the loop.
    private SessionStatus _sessionStatus = SessionStatus.Disconnected;
    private bool _needsLogin, _userPaused, _playingBlocked;
    private string? _error;
    private List<GameState>? _games;
    private FarmPlan? _plan;
    private IReadOnlyList<uint> _declared = [];
    private uint? _runNow;
    private readonly Dictionary<uint, TimeSpan> _soloTime = [];
    private uint? _soloApp;
    private long _soloSince;
    private DateTimeOffset? _nextCheckAt, _resumeAt, _replacedAt;
    private int _webFailures;
    private DateTimeOffset? _firstWebFailureAt;
    private FarmerStatus? _loggedStatus;
    private FarmOptions _options = new();
    private IReadOnlySet<uint> _blocked = new HashSet<uint>();

    public event Action<FarmerSnapshot>? Changed;

    /// <summary>Test seam: raised on the loop when it has nothing left to do and its timer is armed.</summary>
    internal event Action? Idle;

    public FarmerSnapshot Current => _current;

    public async Task RunAsync(CancellationToken ct)
    {
        _context = SynchronizationContext.Current;
        session.StatusChanged += OnStatusChanged;
        session.PlayingBlockedChanged += OnPlayingBlockedChanged;
        session.NewItemsReceived += OnNewItemsReceived;
        try
        {
            Send(new StatusSignal(session.Status));
            await Task.Run(() => LoopAsync(ct), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            session.StatusChanged -= OnStatusChanged;
            session.PlayingBlockedChanged -= OnPlayingBlockedChanged;
            session.NewItemsReceived -= OnNewItemsReceived;
        }
    }

    public void Pause() => Send(new PauseSignal(true));

    public void Resume() => Send(new PauseSignal(false));

    public void RunNow(uint appId) => Send(new RunNowSignal(appId));

    public void Block(uint appId) => UpdateBlocked(b => b.Add(appId));

    public void Unblock(uint appId) => UpdateBlocked(b => b.Remove(appId));

    /// <summary>
    /// The mode band: saves the mode, drops any "Rodar agora" and replans with the badges already read.
    /// Throws when the settings file cannot be written.
    /// </summary>
    public void SetStrategy(FarmStrategy strategy)
    {
        lock (_settingsGate)
        {
            var s = settings.Load();
            s.Strategy = strategy;
            settings.Save(s);
        }
        Send(new StrategySignal(strategy));
    }

    /// <summary>
    /// The settings were saved: drops any "Rodar agora" (the new settings decide again), reads every badge
    /// and replans with the new options.
    /// </summary>
    public Task ApplySettingsAsync() => RefreshAsync(clearRunNow: true);

    /// <summary>"Atualizar": reads every badge now and replans; a "Rodar agora" stays.</summary>
    public Task RefreshAsync() => RefreshAsync(clearRunNow: false);

    private Task RefreshAsync(bool clearRunNow)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_signals.Writer.TryWrite(new RefreshSignal(done, clearRunNow))) done.TrySetResult();
        return done.Task;
    }

    private void OnStatusChanged(SessionStatus status) => Send(new StatusSignal(status));
    private void OnPlayingBlockedChanged(bool blocked) => Send(new PlayingBlockedSignal(blocked));
    private void OnNewItemsReceived() => Send(new NewItemsSignal());

    private void Send(FarmerSignal signal) => _signals.Writer.TryWrite(signal);

    private void UpdateBlocked(Action<HashSet<uint>> mutate)
    {
        lock (_settingsGate)
        {
            var s = settings.Load();
            s.Blocked ??= [];
            mutate(s.Blocked);
            settings.Save(s);
        }
        Send(new ReplanSignal());
    }

    private bool CanFarm =>
        _sessionStatus == SessionStatus.LoggedIn && !_needsLogin && !_userPaused && !_playingBlocked
        && _resumeAt is null && _error is null && _games is not null;

    private async Task LoopAsync(CancellationToken ct)
    {
        LoadSettings(); // the first snapshot already carries the saved mode
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                while (_signals.Reader.TryRead(out var signal)) await GuardAsync(() => HandleAsync(signal, ct), ct);
                await GuardAsync(() => HandleDeadlinesAsync(ct), ct);
                if (_signals.Reader.TryPeek(out _)) continue;
                await WaitAsync(ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            _signals.Writer.TryComplete();
            while (_signals.Reader.TryRead(out var signal))
                if (signal is RefreshSignal r) r.Done.TrySetResult();
            if (_declared.Count > 0) await DeclareAsync([]);
        }
    }

    /// <summary>
    /// Keeps the loop alive through unexpected failures (I/O, bugs): the step is abandoned and retried at
    /// the next check.
    /// </summary>
    private async Task GuardAsync(Func<Task> step, CancellationToken ct)
    {
        try { await step(); }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _log.LogError("Farmer step failed: {Type}: {Message}", ex.GetType().Name, ex.Message);
            ScheduleRetry();
            Publish();
        }
    }

    private void ScheduleRetry()
    {
        if (_sessionStatus == SessionStatus.LoggedIn) _nextCheckAt = time.GetUtcNow() + _options.CheckInterval;
    }

    private async Task WaitAsync(CancellationToken ct)
    {
        DateTimeOffset? next = null;
        foreach (var at in new[] { _nextCheckAt, _resumeAt, _replacedAt })
            if (at is { } a && (next is null || a < next)) next = a;

        CancellationTokenSource? timeout = null;
        if (next is { } due)
        {
            var delay = due - time.GetUtcNow();
            if (delay <= TimeSpan.Zero) return;
            timeout = new CancellationTokenSource(delay, time);
        }

        using (timeout)
        using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout?.Token ?? CancellationToken.None))
        {
            Idle?.Invoke();
            try { await _signals.Reader.WaitToReadAsync(linked.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        }
    }

    private async Task HandleDeadlinesAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (_replacedAt <= now)
        {
            _replacedAt = null;
            _error = SessionReplacedMessage;
            Publish();
        }
        if (_resumeAt <= now)
        {
            _resumeAt = null;
            await ReplanAsync(force: true, ct);
            ScheduleCheck();
        }
        if (_nextCheckAt <= now)
        {
            _nextCheckAt = null;
            await CheckAsync(ct);
        }
    }

    private async Task HandleAsync(FarmerSignal signal, CancellationToken ct)
    {
        switch (signal)
        {
            case StatusSignal s:
                await OnSessionStatusAsync(s.Status, ct);
                break;

            case PlayingBlockedSignal { Blocked: true }:
                _log.LogInformation("Playing elsewhere: games cleared");
                _playingBlocked = true;
                _resumeAt = null;
                _nextCheckAt = null;
                StopSoloClock();
                await DeclareAsync([]);
                Publish();
                break;

            case PlayingBlockedSignal { Blocked: false }:
                if (!_playingBlocked) break;
                _log.LogInformation("No longer playing elsewhere: resuming in {Delay}", MinFarmingDelayAfterBlock);
                _playingBlocked = false;
                _resumeAt = time.GetUtcNow() + MinFarmingDelayAfterBlock;
                Publish();
                break;

            case NewItemsSignal:
                if (CanFarm) await CheckAsync(ct);
                else Publish();
                break;

            case PauseSignal { Paused: true }:
                _log.LogInformation("Paused by the user");
                _userPaused = true;
                _nextCheckAt = null;
                StopSoloClock();
                await DeclareAsync([]);
                Publish();
                break;

            case PauseSignal { Paused: false }:
                if (!_userPaused) break;
                _log.LogInformation("Resumed by the user");
                _userPaused = false;
                await ReplanAsync(force: true, ct);
                ScheduleCheck();
                break;

            case RunNowSignal r when _runNow == r.AppId:
                // The same game again: back to the automatic plan.
                _log.LogInformation("Run now cleared: {AppId}", r.AppId);
                _runNow = null;
                await ReplanAsync(force: false, ct);
                break;

            case RunNowSignal r:
                _log.LogInformation("Run now: {AppId}", r.AppId);
                _runNow = r.AppId;
                await ReplanAsync(force: false, ct);
                break;

            case ReplanSignal:
                await ReplanAsync(force: false, ct);
                break;

            case StrategySignal m:
                _log.LogInformation("Mode: {Strategy}", m.Strategy);
                if (_runNow is uint cleared) _log.LogInformation("Mode changed: run now cleared ({AppId})", cleared);
                _runNow = null;
                await ReplanAsync(force: false, ct);
                break;

            case RefreshSignal r:
                try
                {
                    if (r.ClearRunNow && _runNow is uint pinned)
                    {
                        _log.LogInformation("Settings changed: run now cleared ({AppId})", pinned);
                        _runNow = null;
                    }
                    else if (!r.ClearRunNow) _log.LogInformation("Refresh requested by the user");
                    if (_sessionStatus == SessionStatus.LoggedIn) await LoadAllAsync(ct);
                    else Publish();
                }
                finally { r.Done.TrySetResult(); }
                break;
        }
    }

    private async Task OnSessionStatusAsync(SessionStatus status, CancellationToken ct)
    {
        var previous = _sessionStatus;
        _sessionStatus = status;
        if (status != previous) _log.LogInformation("Session status: {Status}", status);
        switch (status)
        {
            case SessionStatus.LoggedIn:
                _replacedAt = null;
                _error = null;
                if (previous == SessionStatus.LoggedIn) break;
                if (_games is null || _needsLogin)
                {
                    await LoadAllAsync(ct);
                    return;
                }
                // Reconnect: Steam forgot the declared games; declare the same plan again, keeping SoloTime.
                await ReplanAsync(force: true, ct);
                ScheduleCheck();
                return;

            case SessionStatus.NeedsLogin:
                _needsLogin = true;
                _replacedAt = null;
                LoseSession();
                break;

            case SessionStatus.Connecting:
                _replacedAt = null;
                _error = null;
                LoseSession();
                break;

            case SessionStatus.Disconnected:
                // After LogonSessionReplaced the session stops reconnecting and stays Disconnected (ruling R8).
                if (previous == SessionStatus.LoggedIn) _replacedAt = time.GetUtcNow() + SessionReplacedAfter;
                LoseSession();
                break;
        }
        Publish();
    }

    /// <summary>The connection is gone: Steam no longer has our games declared.</summary>
    private void LoseSession()
    {
        StopSoloClock();
        _declared = [];
        _nextCheckAt = null;
    }

    /// <summary>Reads every badge, then plans and declares.</summary>
    private async Task LoadAllAsync(CancellationToken ct)
    {
        if (!await TryReadAsync(async () => _games = [.. await badges.GetAllAsync(ct)], ct)) return;
        _log.LogInformation(
            "Badges read: {Count} games, {WithCards} with cards ({Cards} cards)",
            _games!.Count, _games.Count(g => g.CardsRemaining > 0), _games.Sum(g => g.CardsRemaining));
        _needsLogin = false;
        await ReplanAsync(force: false, ct);
        ScheduleCheck();
    }

    /// <summary>
    /// Re-check: the current game alone in Solo mode, every badge otherwise. After an expired session only a
    /// full read clears NeedsLogin, so the stale Solo plan is not trusted then.
    /// </summary>
    private async Task CheckAsync(CancellationToken ct)
    {
        var i = !_needsLogin && _plan is { Mode: FarmMode.Solo, AppIds: [var appId] } && _games is not null
            ? _games.FindIndex(g => g.AppId == appId)
            : -1;
        if (i >= 0)
        {
            var old = _games![i];
            GameState? fresh = null;
            if (!await TryReadAsync(async () => fresh = await badges.GetGameAsync(old.AppId, old.Name, ct), ct))
                return;
            if (fresh is not null)
            {
                _log.LogInformation(
                    "Game {AppId} re-read: {Cards} cards, {Hours:0.0} h", fresh.AppId, fresh.CardsRemaining, fresh.HoursPlayed);
                _games[i] = fresh;
                await ReplanAsync(force: false, ct);
                ScheduleCheck();
                return;
            }
            // Unknown (not the card page we expect): never assume the game is finished; read every badge.
            _log.LogWarning("Game {AppId} card page unreadable; reading all badges", old.AppId);
        }
        await LoadAllAsync(ct);
    }

    /// <summary>
    /// Runs a badge read. Any failure keeps the current plan declared and retries at the next check: idling
    /// needs only the CM session. An expired web session asks for a new login (NeedsLogin, games cleared)
    /// only after <see cref="WebFailuresBeforeLogin"/> expired reads in a row spanning
    /// <see cref="WebFailureIntervals"/> check intervals. Returns false when the read failed.
    /// </summary>
    private async Task<bool> TryReadAsync(Func<Task> read, CancellationToken ct)
    {
        try
        {
            await read();
            _webFailures = 0;
            _firstWebFailureAt = null;
            return true;
        }
        catch (SessionExpiredException ex)
        {
            var now = time.GetUtcNow();
            _webFailures++;
            _firstWebFailureAt ??= now;
            _log.LogWarning(
                "Badge read failed: {Type}: {Message} ({Count} in a row)", ex.GetType().Name, ex.Message, _webFailures);
            if (_webFailures >= WebFailuresBeforeLogin && now - _firstWebFailureAt >= WebFailureIntervals * _options.CheckInterval)
            {
                _log.LogWarning("Web session still expired after {Count} reads; asking for a new login", _webFailures);
                _webFailures = 0;
                _firstWebFailureAt = null;
                _needsLogin = true;
                _nextCheckAt = null;
                StopSoloClock();
                await DeclareAsync([]);
                Publish();
                return false;
            }
            ScheduleRetry();
            Publish();
            return false;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _log.LogWarning("Badge read failed: {Type}: {Message}", ex.GetType().Name, ex.Message);
            // Retry even before the first successful read (_games is still null then).
            ScheduleRetry();
            Publish();
            return false;
        }
    }

    private void ScheduleCheck()
    {
        if (!CanFarm) return;
        var wait = _plan?.Mode == FarmMode.Done ? _options.IdleRecheck : _options.CheckInterval;
        _nextCheckAt = time.GetUtcNow() + wait;
    }

    /// <summary>Plans with fresh settings and declares the plan when it changed (always when <paramref name="force"/>).</summary>
    private async Task ReplanAsync(bool force, CancellationToken ct)
    {
        LoadSettings();
        if (!CanFarm)
        {
            Publish();
            return;
        }

        UpdateSoloClock();
        var games = _games!;
        if (_runNow is uint runNow && !games.Any(g => g.AppId == runNow && g.CardsRemaining > 0 && !_blocked.Contains(g.AppId)))
            _runNow = null;

        var plan = FarmPlanner.Plan(new PlannerInput(games, _blocked, _runNow, _soloTime, Paused: false, _options));
        ct.ThrowIfCancellationRequested();
        if (_plan is null || plan.Mode != _plan.Mode || !plan.AppIds.SequenceEqual(_plan.AppIds))
            _log.LogInformation("Plan: {Mode} [{AppIds}]", plan.Mode, string.Join(", ", plan.AppIds));
        if (force || !plan.AppIds.SequenceEqual(_declared)) await DeclareAsync(plan.AppIds);
        _plan = plan;

        if (plan is { Mode: FarmMode.Solo, AppIds: [var solo] })
        {
            if (_soloApp != solo) _soloSince = time.GetTimestamp();
            _soloApp = solo;
        }
        else _soloApp = null;

        Publish();
    }

    private void LoadSettings()
    {
        Settings s;
        try
        {
            lock (_settingsGate) s = settings.Load();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning("Settings unreadable, keeping the last options: {Type}: {Message}", e.GetType().Name, e.Message);
            return; // file busy (settings window saving, antivirus): keep the last good options
        }
        _options = s.ToFarmOptions();
        _blocked = s.Blocked ?? [];
    }

    private async Task DeclareAsync(IReadOnlyList<uint> appIds)
    {
        _declared = appIds;
        try { await session.SetGamesPlayedAsync(appIds); }
        catch (Exception ex)
        {
            _log.LogWarning("Declaring games failed: {Type}: {Message}", ex.GetType().Name, ex.Message);
            // Usually the connection just dropped; the status change that follows decides what to do.
            // Forget the declaration so the next replan declares again.
            _declared = [];
        }
    }

    private void UpdateSoloClock()
    {
        if (_soloApp is not uint app) return;
        var now = time.GetTimestamp();
        _soloTime[app] = _soloTime.GetValueOrDefault(app) + time.GetElapsedTime(_soloSince, now);
        _soloSince = now;
    }

    private void StopSoloClock()
    {
        UpdateSoloClock();
        _soloApp = null;
    }

    private void Publish()
    {
        var snapshot = BuildSnapshot();
        _current = snapshot;
        if (snapshot.Status != _loggedStatus)
        {
            _loggedStatus = snapshot.Status;
            _log.LogInformation("Farmer status: {Status}", snapshot.Status);
        }
        if (_context is { } context) context.Post(_ => Changed?.Invoke(snapshot), null);
        else Changed?.Invoke(snapshot);
    }

    private FarmerSnapshot BuildSnapshot()
    {
        var threshold = _options.SoloThreshold;
        // The bar shows hours toward the Auto threshold; in Solo and Multi it still tells how far a game is.
        var barTarget = _options.HoursUntilCardDrops;
        var active = CanFarm ? _plan : null;
        var rows = (_games ?? []).Where(g => g.CardsRemaining > 0).Select(g =>
        {
            var state =
                _blocked.Contains(g.AppId) ? GameRowState.Blocked
                : active?.AppIds.Contains(g.AppId) != true ? GameRowState.Queued
                : active.Mode == FarmMode.Solo ? GameRowState.Dropping
                : GameRowState.Accumulating;
            var progress = barTarget <= 0 ? 1 : Math.Clamp(g.HoursPlayed / barTarget, 0, 1);
            return new GameRow(
                g.AppId, g.Name, g.CardsRemaining, g.HoursPlayed, state, progress, IsRunNow: _runNow == g.AppId);
        }).ToList();

        var farmable = rows.Where(r => r.State != GameRowState.Blocked).ToList();
        var solo = farmable.Count(r => r.HoursPlayed >= threshold);
        return new FarmerSnapshot(
            ComputeStatus(), rows, farmable.Sum(r => r.CardsRemaining), farmable.Count,
            solo, farmable.Count - solo, _error, _options);
    }

    private FarmerStatus ComputeStatus()
    {
        if (_error is not null) return FarmerStatus.Error;
        if (_needsLogin) return FarmerStatus.NeedsLogin;
        if (_userPaused) return FarmerStatus.PausedByUser;
        if (_sessionStatus != SessionStatus.LoggedIn || _games is null) return FarmerStatus.Connecting;
        if (_playingBlocked || _resumeAt is not null) return FarmerStatus.PlayingElsewhere;
        return _plan?.Mode == FarmMode.Done ? FarmerStatus.Done : FarmerStatus.Farming;
    }
}
