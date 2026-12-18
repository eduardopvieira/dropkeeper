using Dropkeeper.Core.Badges;
using Dropkeeper.Core.Farming;
using Dropkeeper.Core.Steam;
using Dropkeeper.Core.Storage;
using Dropkeeper.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Dropkeeper.Tests.Farming;

public sealed class FarmerTests : IAsyncDisposable
{
    // A and B are ready to drop (>= 3 h); C still accumulates hours.
    private static readonly GameState A = new(10, "A", 3, 5);
    private static readonly GameState B = new(20, "B", 2, 4);
    private static readonly GameState C = new(30, "C", 1, 1);

    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(10);

    private readonly string _dir = Directory.CreateTempSubdirectory("dropkeeper-farmer").FullName;
    private readonly FakeTimeProvider _time = new();
    private readonly FakeSteamSession _session = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly ListLogger _log = new();
    private FakeBadgeSource _badges = new(A, B, C);
    private Farmer? _farmer;
    private Task? _run;

    private string SettingsPath => Path.Combine(_dir, "settings.json");
    private Farmer F => _farmer ?? throw new InvalidOperationException("Call StartAsync first.");

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        if (_run is not null) await _run.WaitAsync(StepTimeout, TestContext.Current.CancellationToken);
        _cts.Dispose();
        Directory.Delete(_dir, true);
    }

    private async Task StartAsync()
    {
        _farmer = new Farmer(_session, _badges, new SettingsStore(SettingsPath), _time, _log);
        await StepAsync(() => _run = _farmer.RunAsync(_cts.Token));
    }

    /// <summary>Runs <paramref name="act"/>, then waits until the loop has handled it and is idle again.</summary>
    private async Task StepAsync(Action act)
    {
        var idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnIdle() => idle.TrySetResult();
        var farmer = _farmer!;
        farmer.Idle += OnIdle;
        try
        {
            act();
            await idle.Task.WaitAsync(StepTimeout, TestContext.Current.CancellationToken);
        }
        finally { farmer.Idle -= OnIdle; }
    }

    private Task AdvanceAsync(TimeSpan by) => StepAsync(() => _time.Advance(by));

    /// <summary>
    /// The web session fails three reads in a row over two check intervals (t, t+15 min, t+30 min) while
    /// the CM session stays logged in: only then does the Farmer ask for a new login.
    /// </summary>
    private async Task ExpireWebSessionAsync()
    {
        _badges.ThrowOnRead = new SessionExpiredException();
        await StepAsync(_session.RaiseNewItems);
        await AdvanceAsync(TimeSpan.FromMinutes(15));
        await AdvanceAsync(TimeSpan.FromMinutes(15));
    }

    [Fact]
    public async Task Start_DeclaresPlannedGames()
    {
        await StartAsync();

        Assert.Equal(1, _badges.AllReads);
        Assert.Equal(new uint[] { 10 }, _session.LastDeclared);
        var s = F.Current;
        Assert.Equal(FarmerStatus.Farming, s.Status);
        Assert.Null(s.ErrorMessage);
        Assert.Equal(6, s.TotalCards);
        Assert.Equal(3, s.GameCount);
        Assert.Equal(2, s.SoloCount);
        Assert.Equal(1, s.MultiCount);
        Assert.Equal(
            [new GameRow(10, "A", 3, 5, GameRowState.Dropping, 1),
             new GameRow(20, "B", 2, 4, GameRowState.Queued, 1),
             new GameRow(30, "C", 1, 1, GameRowState.Queued, 1.0 / 3)],
            s.Games);
    }

    [Fact]
    public async Task Start_OnlyAccumulatingGames_DeclaresMulti()
    {
        _badges = new FakeBadgeSource(C, new GameState(40, "D", 4, 0.5));
        await StartAsync();

        Assert.Equal(new uint[] { 30, 40 }, _session.LastDeclared);
        Assert.All(F.Current.Games, g => Assert.Equal(GameRowState.Accumulating, g.State));
    }

    [Fact]
    public async Task NotLoggedInAtStart_WaitsForLoggedIn()
    {
        _session.Status = SessionStatus.Connecting;
        await StartAsync();

        Assert.Equal(FarmerStatus.Connecting, F.Current.Status);
        Assert.Equal(0, _badges.AllReads);
        Assert.Empty(_session.Declared);

        await StepAsync(() => _session.RaiseStatus(SessionStatus.LoggedIn));

        Assert.Equal(1, _badges.AllReads);
        Assert.Equal(new uint[] { 10 }, _session.LastDeclared);
        Assert.Equal(FarmerStatus.Farming, F.Current.Status);
    }

    [Fact]
    public async Task NewItem_RechecksCurrentGame_MovesOnWhenZeroCards()
    {
        await StartAsync();
        _badges.Set(A with { CardsRemaining = 0 });

        await StepAsync(_session.RaiseNewItems);

        Assert.Equal(new uint[] { 10 }, _badges.GameReads);
        Assert.Equal(1, _badges.AllReads);
        Assert.Equal(new uint[] { 20 }, _session.LastDeclared);
        Assert.DoesNotContain(F.Current.Games, g => g.AppId == 10);
    }

    [Fact]
    public async Task NoEvents_RechecksEvery15Minutes()
    {
        await StartAsync();

        _time.Advance(TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(1));
        Assert.Empty(_badges.GameReads);

        await AdvanceAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(new uint[] { 10 }, _badges.GameReads);

        await AdvanceAsync(TimeSpan.FromMinutes(15));
        Assert.Equal(new uint[] { 10, 10 }, _badges.GameReads);
        Assert.Equal(1, _badges.AllReads);
        Assert.Single(_session.Declared); // the plan did not change, so nothing was declared again
    }

    [Fact]
    public async Task NoEvents_MultiMode_ReadsAllEvery15Minutes()
    {
        _badges = new FakeBadgeSource(C);
        await StartAsync();

        await AdvanceAsync(TimeSpan.FromMinutes(15));

        Assert.Equal(2, _badges.AllReads);
        Assert.Empty(_badges.GameReads);
    }

    [Fact]
    public async Task PlayingElsewhere_ClearsGames_ResumesAfter60s()
    {
        await StartAsync();

        await StepAsync(() => _session.RaisePlayingBlocked(true));
        Assert.Empty(_session.LastDeclared!);
        Assert.Equal(FarmerStatus.PlayingElsewhere, F.Current.Status);

        await StepAsync(() => _session.RaisePlayingBlocked(false));
        Assert.Equal(2, _session.Declared.Count);
        Assert.Equal(FarmerStatus.PlayingElsewhere, F.Current.Status);

        _time.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(2, _session.Declared.Count);

        await AdvanceAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(new uint[] { 10 }, _session.LastDeclared);
        Assert.Equal(FarmerStatus.Farming, F.Current.Status);
    }

    [Fact]
    public async Task Reconnect_RedeclaresSameGames_KeepsSoloTime()
    {
        await StartAsync();
        await AdvanceAsync(TimeSpan.FromHours(9));

        await StepAsync(() => _session.RaiseStatus(SessionStatus.Disconnected));
        Assert.Equal(FarmerStatus.Connecting, F.Current.Status);

        await StepAsync(() => _session.RaiseStatus(SessionStatus.Connecting));
        await StepAsync(() => _session.RaiseStatus(SessionStatus.LoggedIn));
        Assert.Equal(2, _session.Declared.Count);
        Assert.Equal(new uint[] { 10 }, _session.LastDeclared);
        Assert.Equal(1, _badges.AllReads);
        Assert.Equal(FarmerStatus.Farming, F.Current.Status);

        // 9 h before the reconnect + 1 h after reaches the 10 h solo limit.
        await AdvanceAsync(TimeSpan.FromHours(1));
        Assert.Equal(new uint[] { 20 }, _session.LastDeclared);
    }

    [Fact]
    public async Task Disconnected_Over2Minutes_StatusError()
    {
        await StartAsync();

        await StepAsync(() => _session.RaiseStatus(SessionStatus.Disconnected));
        _time.Advance(TimeSpan.FromMinutes(2) - TimeSpan.FromSeconds(1));
        Assert.Equal(FarmerStatus.Connecting, F.Current.Status);

        await AdvanceAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(FarmerStatus.Error, F.Current.Status);
        Assert.Equal("Sessão substituída por outro login", F.Current.ErrorMessage);

        await StepAsync(() => _session.RaiseStatus(SessionStatus.Connecting));
        Assert.Equal(FarmerStatus.Connecting, F.Current.Status);
        Assert.Null(F.Current.ErrorMessage);
    }

    [Fact]
    public async Task Disconnected_ThenReconnecting_NoError()
    {
        await StartAsync();

        await StepAsync(() => _session.RaiseStatus(SessionStatus.Disconnected));
        await StepAsync(() => _session.RaiseStatus(SessionStatus.Connecting));
        await StepAsync(() => _session.RaiseStatus(SessionStatus.Disconnected));
        _time.Advance(TimeSpan.FromMinutes(5));
        await StepAsync(() => _session.RaiseStatus(SessionStatus.Disconnected));

        Assert.Equal(FarmerStatus.Connecting, F.Current.Status);
        Assert.Null(F.Current.ErrorMessage);
    }

    [Fact]
    public async Task BlockCurrentGame_StopsDeclaringImmediately_AndPersists()
    {
        await StartAsync();

        await StepAsync(() => F.Block(10));

        Assert.Equal(new uint[] { 20 }, _session.LastDeclared);
        Assert.Contains(10u, new SettingsStore(SettingsPath).Load().Blocked);
        Assert.Equal(GameRowState.Blocked, F.Current.Games.Single(g => g.AppId == 10).State);

        await StepAsync(() => F.Unblock(10));

        Assert.DoesNotContain(10u, new SettingsStore(SettingsPath).Load().Blocked);
        Assert.Equal(new uint[] { 10 }, _session.LastDeclared);
    }

    [Fact]
    public async Task SettingsChange_AppliesOnNextReplan()
    {
        await StartAsync();
        var store = new SettingsStore(SettingsPath);
        var settings = store.Load();
        settings.HoursUntilCardDrops = 0;
        store.Save(settings);

        await StepAsync(_session.RaiseNewItems);

        Assert.All(F.Current.Games, g => Assert.Equal(1, g.HoursProgress));
        Assert.Equal(3, F.Current.SoloCount);
    }

    [Fact]
    public async Task RunNow_SwitchesToThatGame()
    {
        await StartAsync();

        await StepAsync(() => F.RunNow(30));

        Assert.Equal(new uint[] { 30 }, _session.LastDeclared);
        Assert.Equal(GameRowState.Dropping, F.Current.Games.Single(g => g.AppId == 30).State);
    }

    [Fact]
    public async Task RunNow_MarksOnlyThatRow()
    {
        await StartAsync();

        await StepAsync(() => F.RunNow(30));

        Assert.True(F.Current.Games.Single(g => g.AppId == 30).IsRunNow);
        Assert.All(F.Current.Games.Where(g => g.AppId != 30), g => Assert.False(g.IsRunNow));
    }

    [Fact]
    public async Task RunNow_SameGameAgain_ReturnsToAutomatic()
    {
        await StartAsync();
        await StepAsync(() => F.RunNow(30));

        await StepAsync(() => F.RunNow(30));

        Assert.Equal(new uint[] { 10 }, _session.LastDeclared);
        Assert.All(F.Current.Games, g => Assert.False(g.IsRunNow));
    }

    [Fact]
    public async Task Refresh_ReadsAllAndKeepsRunNow()
    {
        await StartAsync();
        await StepAsync(() => F.RunNow(30));

        await F.RefreshAsync().WaitAsync(StepTimeout, TestContext.Current.CancellationToken);

        Assert.Equal(2, _badges.AllReads);
        Assert.Equal(new uint[] { 30 }, _session.LastDeclared);
        Assert.True(F.Current.Games.Single(g => g.AppId == 30).IsRunNow);
    }

    [Fact]
    public async Task ApplySettings_ClearsRunNow()
    {
        await StartAsync();
        await StepAsync(() => F.RunNow(30));

        await F.ApplySettingsAsync().WaitAsync(StepTimeout, TestContext.Current.CancellationToken);

        Assert.Equal(new uint[] { 10 }, _session.LastDeclared);
        Assert.All(F.Current.Games, g => Assert.False(g.IsRunNow));
    }

    [Fact]
    public async Task SetStrategy_SavesAndReplans_WithoutReadingBadges()
    {
        await StartAsync();

        await StepAsync(() => F.SetStrategy(FarmStrategy.Multi));

        Assert.Equal(FarmStrategy.Multi, new SettingsStore(SettingsPath).Load().Strategy);
        Assert.Equal(new uint[] { 10, 20, 30 }, _session.LastDeclared);
        Assert.Equal(1, _badges.AllReads);
        Assert.Equal(FarmStrategy.Multi, F.Current.Options?.Strategy);

        await StepAsync(() => F.SetStrategy(FarmStrategy.Solo));
        Assert.Equal(new uint[] { 10 }, _session.LastDeclared);
    }

    [Fact]
    public async Task SetStrategy_ClearsRunNow()
    {
        await StartAsync();
        await StepAsync(() => F.RunNow(30));

        await StepAsync(() => F.SetStrategy(FarmStrategy.Multi));

        Assert.Equal(new uint[] { 10, 20, 30 }, _session.LastDeclared);
        Assert.All(F.Current.Games, g => Assert.False(g.IsRunNow));
    }

    [Fact]
    public async Task UserPause_ClearsGames_ResumeRedeclares()
    {
        await StartAsync();

        await StepAsync(F.Pause);
        Assert.Empty(_session.LastDeclared!);
        Assert.Equal(FarmerStatus.PausedByUser, F.Current.Status);

        _time.Advance(TimeSpan.FromHours(1));
        await StepAsync(F.Resume);

        Assert.Empty(_badges.GameReads); // no re-check while paused
        Assert.Equal(new uint[] { 10 }, _session.LastDeclared);
        Assert.Equal(FarmerStatus.Farming, F.Current.Status);
    }

    [Fact]
    public async Task AllDone_StatusDone_RechecksAfter8Hours()
    {
        _badges = new FakeBadgeSource(A with { CardsRemaining = 0 });
        await StartAsync();

        Assert.Equal(FarmerStatus.Done, F.Current.Status);
        Assert.Empty(F.Current.Games);
        Assert.Empty(_session.Declared);

        _time.Advance(TimeSpan.FromHours(8) - TimeSpan.FromMinutes(1));
        Assert.Equal(1, _badges.AllReads);

        _badges.Set(B);
        await AdvanceAsync(TimeSpan.FromMinutes(1));

        Assert.Equal(2, _badges.AllReads);
        Assert.Equal(new uint[] { 20 }, _session.LastDeclared);
        Assert.Equal(FarmerStatus.Farming, F.Current.Status);
    }

    [Fact]
    public async Task SoloOver10Hours_RotatesToNextReadyGame()
    {
        await StartAsync();

        await AdvanceAsync(TimeSpan.FromHours(10) - TimeSpan.FromMinutes(1));
        Assert.Equal(new uint[] { 10 }, _session.LastDeclared);

        await AdvanceAsync(TimeSpan.FromMinutes(15));
        Assert.Equal(new uint[] { 20 }, _session.LastDeclared);
        Assert.Equal(GameRowState.Dropping, F.Current.Games.Single(g => g.AppId == 20).State);
    }

    [Fact]
    public async Task GameCardsUnknown_ReadsAll_GameNotFinished()
    {
        await StartAsync();
        _badges.GameReadUnknown = true;

        await StepAsync(_session.RaiseNewItems);

        Assert.Equal(new uint[] { 10 }, _badges.GameReads);
        Assert.Equal(2, _badges.AllReads); // unknown → full read, never "0 cards"
        Assert.Equal(new uint[] { 10 }, _session.LastDeclared);
        Assert.Single(_session.Declared);
        Assert.Equal(3, F.Current.Games.Single(g => g.AppId == 10).CardsRemaining);
        Assert.Equal(FarmerStatus.Farming, F.Current.Status);
    }

    [Fact]
    public async Task SessionExpired_WhileCmLoggedIn_KeepsFarming_RetriesAtNextCheck()
    {
        await StartAsync();
        _badges.ThrowOnRead = new SessionExpiredException();

        await StepAsync(_session.RaiseNewItems);
        await StepAsync(_session.RaiseNewItems);
        await StepAsync(_session.RaiseNewItems); // three failures within minutes: not yet a login problem

        Assert.Equal(FarmerStatus.Farming, F.Current.Status);
        Assert.Equal(new uint[] { 10 }, _session.LastDeclared);
        Assert.Single(_session.Declared);
        Assert.Equal(3, _badges.GameReads.Count);

        _badges.ThrowOnRead = null;
        await AdvanceAsync(TimeSpan.FromMinutes(15));

        Assert.Equal(4, _badges.GameReads.Count);
        Assert.Equal(FarmerStatus.Farming, F.Current.Status);
        Assert.Contains(_log.Lines, l => l.Contains(nameof(SessionExpiredException)));
    }

    [Fact]
    public async Task SessionExpired_SuccessInBetween_ResetsTheCount()
    {
        await StartAsync();
        _badges.ThrowOnRead = new SessionExpiredException();
        await StepAsync(_session.RaiseNewItems);
        await AdvanceAsync(TimeSpan.FromMinutes(15));
        _badges.ThrowOnRead = null;
        await StepAsync(_session.RaiseNewItems);
        _badges.ThrowOnRead = new SessionExpiredException();
        await AdvanceAsync(TimeSpan.FromMinutes(15));

        Assert.Equal(FarmerStatus.Farming, F.Current.Status);
        Assert.Equal(new uint[] { 10 }, _session.LastDeclared);
    }

    /// <summary>
    /// Was SessionExpired_StatusNeedsLogin_ClearsGames (one expired read → NeedsLogin). Now the web session
    /// must fail three times over two check intervals while the CM session is logged in.
    /// </summary>
    [Fact]
    public async Task SessionExpired_ThreeTimesOverTwoIntervals_StatusNeedsLogin_ClearsGames()
    {
        await StartAsync();
        _badges.ThrowOnRead = new SessionExpiredException();

        await StepAsync(_session.RaiseNewItems);
        await AdvanceAsync(TimeSpan.FromMinutes(15));
        Assert.Equal(FarmerStatus.Farming, F.Current.Status);
        Assert.Equal(new uint[] { 10 }, _session.LastDeclared);

        await AdvanceAsync(TimeSpan.FromMinutes(15));

        Assert.Empty(_session.LastDeclared!);
        Assert.Equal(FarmerStatus.NeedsLogin, F.Current.Status);

        await StepAsync(_session.RaiseNewItems);
        Assert.Equal(3, _badges.GameReads.Count); // stopped farming: no more re-checks
    }

    [Fact]
    public async Task ReadFailure_RetriesAtNextCheck()
    {
        _badges.ThrowOnRead = new HttpRequestException("offline");
        await StartAsync();

        Assert.Equal(FarmerStatus.Connecting, F.Current.Status);
        Assert.Empty(_session.Declared);

        _badges.ThrowOnRead = null;
        await AdvanceAsync(TimeSpan.FromMinutes(15));

        Assert.Equal(2, _badges.AllReads);
        Assert.Equal(new uint[] { 10 }, _session.LastDeclared);
        Assert.Equal(FarmerStatus.Farming, F.Current.Status);
    }

    [Fact]
    public async Task ExpiredInSolo_ReloginWithReadFailure_RecoversAtNextCheck()
    {
        await StartAsync();
        await ExpireWebSessionAsync();
        Assert.Equal(FarmerStatus.NeedsLogin, F.Current.Status);

        await StepAsync(() => _session.RaiseStatus(SessionStatus.NeedsLogin));
        await StepAsync(() => _session.RaiseStatus(SessionStatus.Connecting));
        _badges.ThrowOnRead = new HttpRequestException("offline");
        await StepAsync(() => _session.RaiseStatus(SessionStatus.LoggedIn));

        _badges.ThrowOnRead = null;
        await AdvanceAsync(TimeSpan.FromMinutes(15));

        Assert.Equal(FarmerStatus.Farming, F.Current.Status);
        Assert.Equal(new uint[] { 10 }, _session.LastDeclared);
    }

    [Fact]
    public async Task SettingsUnreadable_LoopSurvives_KeepsLastOptions()
    {
        var store = new SettingsStore(SettingsPath);
        store.Save(new Settings());
        await StartAsync();

        using (new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Throws<IOException>(() => store.Load()); // precondition: the lock is honored here
            await StepAsync(_session.RaiseNewItems);
            Assert.Equal(FarmerStatus.Farming, F.Current.Status);
        }

        _badges.Set(A with { CardsRemaining = 0 });
        await StepAsync(_session.RaiseNewItems);

        Assert.False(_run!.IsCompleted);
        Assert.Equal(new uint[] { 20 }, _session.LastDeclared);
    }

    [Fact]
    public async Task SessionNeedsLogin_StatusNeedsLogin()
    {
        await StartAsync();

        await StepAsync(() => _session.RaiseStatus(SessionStatus.NeedsLogin));

        Assert.Equal(FarmerStatus.NeedsLogin, F.Current.Status);
    }

    [Fact]
    public async Task Logs_ReadsPlansAndStatus()
    {
        await StartAsync();
        await StepAsync(F.Pause);

        Assert.Contains(_log.Lines, l => l.Contains("3 games"));
        Assert.Contains(_log.Lines, l => l.Contains("Solo") && l.Contains("[10]"));
        Assert.Contains(_log.Lines, l => l.Contains(nameof(FarmerStatus.Farming)));
        Assert.Contains(_log.Lines, l => l.Contains(nameof(FarmerStatus.PausedByUser)));
    }

    [Fact]
    public async Task ApplySettings_ReadsAllAndReplans()
    {
        await StartAsync();
        _badges.Set(A with { CardsRemaining = 0 });

        await F.ApplySettingsAsync().WaitAsync(StepTimeout, TestContext.Current.CancellationToken);

        Assert.Equal(2, _badges.AllReads);
        Assert.Equal(new uint[] { 20 }, _session.LastDeclared);
    }

    [Fact]
    public async Task Cancel_ReturnsClearsGamesAndUnsubscribes()
    {
        await StartAsync();

        await _cts.CancelAsync();
        await _run!.WaitAsync(StepTimeout, TestContext.Current.CancellationToken);

        Assert.Empty(_session.LastDeclared!);
        Assert.False(_session.HasSubscribers);
    }
}
