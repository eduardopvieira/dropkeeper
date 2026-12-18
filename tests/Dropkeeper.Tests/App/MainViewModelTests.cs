using System.Net;
using Dropkeeper.App.Services;
using Dropkeeper.App.ViewModels;
using Dropkeeper.Core.Farming;
using Dropkeeper.Core.Storage;
using Dropkeeper.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Dropkeeper.Tests.App;

public sealed class MainViewModelTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dropkeeper-main").FullName;
    private readonly FakeSteamSession _session = new();
    private readonly CoverCache _cache;
    private readonly Farmer _farmer;

    public MainViewModelTests()
    {
        // No cover exists: the download fails before touching the disk, so nothing is left open at cleanup.
        _cache = new CoverCache(CoverDir, new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        _farmer = new Farmer(_session, new FakeBadgeSource(), new SettingsStore(SettingsPath), TimeProvider.System);
    }

    private string SettingsPath => Path.Combine(_dir, "settings.json");
    private string CoverDir => Path.Combine(_dir, "covers");

    public void Dispose()
    {
        _cache.Dispose();
        TempDir.Delete(_dir);
    }

    [Fact]
    public async Task Refresh_ReadsAllBadges_ThenWaitsBeforeAllowingAnother()
    {
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider();
        var badges = new FakeBadgeSource(new GameState(10, "A", 3, 5));
        var farmer = new Farmer(_session, badges, new SettingsStore(SettingsPath), time);
        using var cts = new CancellationTokenSource();
        var run = farmer.RunAsync(cts.Token);
        await Until(() => badges.AllReads == 1, ct);
        var vm = new MainViewModel(farmer, _session, _cache, time);

        vm.RefreshCommand.Execute(null);

        // The cooldown starts a moment after the read ends, so wait for it instead of assuming it is already on.
        await Until(() => badges.AllReads == 2 && !vm.IsRefreshing && vm.IsCoolingDown && vm.CooldownText == "30", ct);
        Assert.False(vm.RefreshCommand.CanExecute(null)); // cooling down
        Assert.Contains("30", vm.RefreshTip);

        // The cooldown counts down one second at a time.
        while (!vm.RefreshCommand.CanExecute(null))
        {
            time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(5, ct);
        }
        Assert.False(vm.IsCoolingDown);
        Assert.Equal("", vm.CooldownText);
        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(10), ct);
    }

    [Fact]
    public async Task Refresh_Notice_CountsCardsSinceTheLastRefresh_ThenHidesItself()
    {
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider();
        var badges = new FakeBadgeSource(new GameState(10, "A", 5, 5), new GameState(20, "B", 2, 5));
        var farmer = new Farmer(_session, badges, new SettingsStore(SettingsPath), time);
        using var cts = new CancellationTokenSource();
        var run = farmer.RunAsync(cts.Token);
        await Until(() => badges.AllReads == 1, ct);
        var vm = new MainViewModel(farmer, _session, _cache, time);
        Assert.Null(vm.NoticeText);

        vm.RefreshCommand.Execute(null); // nothing dropped yet
        await Until(() => vm.NoticeText is not null, ct);
        Assert.Equal("Collection updated: no new cards since the last update", vm.NoticeText);
        Assert.True(vm.IsNoticeVisible);

        time.Advance(MainViewModel.NoticeDuration);
        await Until(() => vm.NoticeText is null, ct);
        await DrainCooldown(vm, time, ct);

        badges.Set(new GameState(10, "A", 3, 5)); // two cards drop
        badges.Set(new GameState(20, "B", 1, 5)); // and one more
        vm.RefreshCommand.Execute(null);
        await Until(() => vm.NoticeText is not null, ct);
        Assert.Equal("Collection updated: 3 cards received since the last update", vm.NoticeText);
        await DrainCooldown(vm, time, ct);

        vm.RefreshCommand.Execute(null); // the counter started over
        await Until(() => vm.NoticeText is not null && vm.NoticeText.Contains("no new"), ct);
        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(10), ct);
    }

    private static async Task DrainCooldown(MainViewModel vm, FakeTimeProvider time, CancellationToken ct)
    {
        await Until(() => vm.IsCoolingDown, ct);
        while (!vm.RefreshCommand.CanExecute(null))
        {
            time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(5, ct);
        }
    }

    private static async Task Until(Func<bool> condition, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("condition not reached");
            await Task.Delay(10, ct);
        }
    }

    private static FarmerSnapshot Snapshot(FarmerStatus status, params GameRow[] rows) =>
        new(status, rows, rows.Where(r => r.State != GameRowState.Blocked).Sum(r => r.CardsRemaining),
            rows.Count(r => r.State != GameRowState.Blocked), 0, 0, null);

    [Fact]
    public async Task Snapshot_MapsRowsAndTexts()
    {
        using var covers = new CoverCache(CoverDir,
            new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) }));
        var vm = new MainViewModel(_farmer, _session, covers);

        vm.Apply(new FarmerSnapshot(FarmerStatus.Farming,
            [
                new GameRow(10, "Hollow Something", 3, 5, GameRowState.Dropping, 1),
                new GameRow(20, "Outro Jogo", 4, 0.7, GameRowState.Accumulating, 0.35),
                new GameRow(30, "Space Farm 3", 2, 0, GameRowState.Queued, 0),
                new GameRow(40, "Bloqueado", 9, 0, GameRowState.Blocked, 0),
            ], 87, 31, 1, 30, null));

        Assert.Equal("87 in 31 games", vm.CardsText);
        Assert.Equal("Farming cards", vm.StatusText);
        Assert.Equal("fake", vm.AccountName);
        Assert.Equal([10u, 20u, 30u], vm.Games.Select(g => g.AppId));
        Assert.Equal(["dropping", "idling", "queued"], vm.Games.Select(g => g.StateLabel));
        Assert.Equal(["Accent", "AccentAccum", "Neutral"], vm.Games.Select(g => g.StateBrushKey));
        Assert.Equal([false, true, false], vm.Games.Select(g => g.ShowProgress));
        var accumulating = vm.Games[1];
        Assert.Equal("Outro Jogo", accumulating.Name);
        Assert.Equal(4, accumulating.CardsRemaining);
        Assert.Equal(0.35, accumulating.HoursProgress);

        // Covers arrive in the background, as a path the view turns into a bitmap. Awaiting the same cached
        // downloads also makes sure no file is still open when the test cleans up.
        var paths = await Task.WhenAll(vm.Games.Select(g => covers.GetPathAsync(g.AppId)))
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.All(paths, Assert.NotNull);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10); // the row sets CoverPath in its own continuation
        while (vm.Games.Any(g => g.CoverPath is null) && DateTime.UtcNow < deadline)
            await Task.Yield();
        Assert.Equal(Path.Combine(CoverDir, "20.jpg"), accumulating.CoverPath);
    }

    [Fact]
    public void Snapshot_UpdatesRowsInPlaceByAppId()
    {
        var vm = new MainViewModel(_farmer, _session, _cache);
        vm.Apply(Snapshot(FarmerStatus.Farming,
            new GameRow(10, "A", 3, 5, GameRowState.Dropping, 1),
            new GameRow(20, "B", 4, 1, GameRowState.Queued, 0.3)));
        var a = vm.Games[0];
        var b = vm.Games[1];

        vm.Apply(Snapshot(FarmerStatus.Farming,
            new GameRow(20, "B", 3, 3, GameRowState.Dropping, 1),
            new GameRow(10, "A", 2, 5, GameRowState.Queued, 1),
            new GameRow(30, "C", 1, 0, GameRowState.Queued, 0)));

        Assert.Equal([20u, 10u, 30u], vm.Games.Select(g => g.AppId));
        Assert.Same(b, vm.Games[0]);
        Assert.Same(a, vm.Games[1]);
        Assert.Equal(3, b.CardsRemaining);
        Assert.Equal("dropping", b.StateLabel);
        Assert.Equal("queued", a.StateLabel);
        Assert.Equal("6 in 3 games", vm.CardsText);

        vm.Apply(Snapshot(FarmerStatus.Farming, new GameRow(10, "A", 2, 5, GameRowState.Dropping, 1)));
        Assert.Same(a, Assert.Single(vm.Games));
    }

    [Fact]
    public void Block_CallsFarmerBlock()
    {
        var vm = new MainViewModel(_farmer, _session, _cache);
        vm.Apply(Snapshot(FarmerStatus.Farming,
            new GameRow(10, "A", 3, 5, GameRowState.Dropping, 1),
            new GameRow(20, "B", 4, 1, GameRowState.Queued, 0.3)));

        vm.BlockCommand.Execute(10u);

        Assert.Equal([10u], new SettingsStore(SettingsPath).Load().Blocked);
        Assert.Equal([20u], vm.Games.Select(g => g.AppId)); // gone at once, before the Farmer replans
        Assert.Null(vm.ErrorText);
    }

    [Fact]
    public void Block_SettingsUnwritable_ShowsErrorInsteadOfThrowing()
    {
        Directory.CreateDirectory(SettingsPath); // a directory where the file should be: saving fails
        var vm = new MainViewModel(_farmer, _session, _cache);
        vm.Apply(Snapshot(FarmerStatus.Farming, new GameRow(10, "A", 3, 5, GameRowState.Dropping, 1)));

        vm.BlockCommand.Execute(10u);

        Assert.NotNull(vm.ErrorText);
        Assert.Single(vm.Games);
    }

    [Fact]
    public void PauseResume_TogglesLabel()
    {
        var vm = new MainViewModel(_farmer, _session, _cache);
        Assert.Equal("Pause", vm.PauseLabel);

        vm.PauseResumeCommand.Execute(null);
        Assert.True(vm.IsPaused);
        Assert.Equal("Resume", vm.PauseLabel);

        // An error or an expired login outranks the pause in the Farmer status; the label still follows the user.
        vm.Apply(Snapshot(FarmerStatus.Error));
        vm.Apply(Snapshot(FarmerStatus.NeedsLogin));
        Assert.Equal("Resume", vm.PauseLabel);

        vm.PauseResumeCommand.Execute(null);
        Assert.False(vm.IsPaused);
        Assert.Equal("Pause", vm.PauseLabel);
    }

    [Fact]
    public void Mode_FollowsTheSnapshot_HintShowsTheConfiguredValues()
    {
        var vm = new MainViewModel(_farmer, _session, _cache);
        Assert.True(vm.IsModeAuto);
        Assert.Contains("3 h", vm.ModeHint);

        vm.Apply(Snapshot(FarmerStatus.Farming) with { Options = new FarmOptions(MaxConcurrentGames: 12, Strategy: FarmStrategy.Multi) });
        Assert.True(vm.IsModeMulti);
        Assert.False(vm.IsModeAuto);
        Assert.Contains("12", vm.ModeHint);

        vm.Apply(Snapshot(FarmerStatus.Farming) with { Options = new FarmOptions(MaxSoloTime: TimeSpan.FromHours(4), Strategy: FarmStrategy.Solo) });
        Assert.True(vm.IsModeSolo);
        Assert.Contains("4 h", vm.ModeHint);

        vm.Apply(Snapshot(FarmerStatus.Farming)); // a snapshot without options keeps the mode
        Assert.True(vm.IsModeSolo);
    }

    [Fact]
    public void SetMode_SavesAndSelectsAtOnce()
    {
        var vm = new MainViewModel(_farmer, _session, _cache);

        vm.SetModeCommand.Execute(FarmStrategy.Multi);

        Assert.True(vm.IsModeMulti);
        Assert.Equal(FarmStrategy.Multi, new SettingsStore(SettingsPath).Load().Strategy);
        Assert.Null(vm.ErrorText);
    }

    [Fact]
    public void SetMode_SettingsUnwritable_ShowsErrorAndKeepsTheMode()
    {
        Directory.CreateDirectory(SettingsPath);
        var vm = new MainViewModel(_farmer, _session, _cache);

        vm.SetModeCommand.Execute(FarmStrategy.Solo);

        Assert.NotNull(vm.ErrorText);
        Assert.True(vm.IsModeAuto);
    }

    [Fact]
    public async Task UpdateBar_ShowsInstallsAndReportsFailure()
    {
        var vm = new MainViewModel(_farmer, _session, _cache);
        Assert.Null(vm.UpdateText);

        var calls = 0;
        vm.ShowUpdate("0.2.0", canInstall: true, () => { calls++; return Task.CompletedTask; });
        Assert.Equal("Dropkeeper 0.2.0 is available.", vm.UpdateText);
        Assert.Equal("Update", vm.UpdateButtonText);

        await vm.InstallUpdateCommand.ExecuteAsync(null);
        Assert.Equal(1, calls);
        Assert.False(vm.IsUpdating);
        Assert.Null(vm.ErrorText);

        vm.ShowUpdate("0.2.0", canInstall: false, () => throw new InvalidDataException("bad hash"));
        Assert.Equal("Download", vm.UpdateButtonText);
        await vm.InstallUpdateCommand.ExecuteAsync(null);
        Assert.NotNull(vm.ErrorText);
        Assert.False(vm.IsUpdating);

        vm.DismissUpdateCommand.Execute(null);
        Assert.Null(vm.UpdateText);
    }

    [Fact]
    public async Task Logout_LogsOutThenRaisesLoggedOut()
    {
        var vm = new MainViewModel(_farmer, _session, _cache);
        var raised = 0;
        vm.LoggedOut += () => raised++;

        await vm.LogoutCommand.ExecuteAsync(null);

        Assert.Equal(1, _session.LogoutCalls);
        Assert.Equal(1, raised);
    }
}

/// <summary>Test cleanup that never fails a test: a file still held open (Windows) is left to the OS temp cleaner.</summary>
internal static class TempDir
{
    public static void Delete(string dir)
    {
        try { Directory.Delete(dir, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Answers every request with <paramref name="respond"/> and records the URLs asked for.</summary>
internal sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    private readonly Lock _gate = new();
    private readonly List<Uri> _requests = [];

    public TaskCompletionSource? Gate { get; set; }

    public IReadOnlyList<Uri> Requests { get { lock (_gate) return [.. _requests]; } }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        lock (_gate) _requests.Add(request.RequestUri!);
        if (Gate is { } gate) await gate.Task.WaitAsync(ct);
        return respond(request);
    }
}
