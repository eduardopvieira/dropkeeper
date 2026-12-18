using Dropkeeper.Core.Farming;
using Xunit;

namespace Dropkeeper.Tests.Farming;

public class FarmPlannerTests
{
    private static GameState G(uint id, int cards = 3, double hours = 0) => new(id, $"Game{id}", cards, hours);

    private static PlannerInput In(
        IEnumerable<GameState> games,
        IEnumerable<uint>? blocked = null,
        uint? runNow = null,
        Dictionary<uint, TimeSpan>? solo = null,
        bool paused = false,
        FarmOptions? options = null) =>
        new(games.ToList(), (blocked ?? []).ToHashSet(), runNow, solo ?? new(), paused, options ?? new FarmOptions());

    [Fact]
    public void Paused_ReturnsPausedEmpty()
    {
        var plan = FarmPlanner.Plan(In([G(1, hours: 5)], paused: true));
        Assert.Equal(FarmMode.Paused, plan.Mode);
        Assert.Empty(plan.AppIds);
    }

    [Fact]
    public void NoEligibleGames_ReturnsDone()
    {
        var plan = FarmPlanner.Plan(In([G(1, cards: 0), G(2)], blocked: [2]));
        Assert.Equal(FarmMode.Done, plan.Mode);
        Assert.Empty(plan.AppIds);
    }

    [Fact]
    public void ReadyGame_FarmedSolo()
    {
        var plan = FarmPlanner.Plan(In([G(1, hours: 4.2)]));
        Assert.Equal(FarmMode.Solo, plan.Mode);
        Assert.Equal(new uint[] { 1 }, plan.AppIds);
    }

    [Fact]
    public void OnlyAccumulating_FarmedTogetherInBadgeOrder()
    {
        var plan = FarmPlanner.Plan(In([G(10, hours: 1), G(5, hours: 2), G(7)]));
        Assert.Equal(FarmMode.Multi, plan.Mode);
        Assert.Equal(new uint[] { 10, 5, 7 }, plan.AppIds);
    }

    [Fact]
    public void Multi_CappedAt32()
    {
        var games = Enumerable.Range(1, 40).Select(i => G((uint)i, hours: 1));
        var plan = FarmPlanner.Plan(In(games));
        Assert.Equal(FarmMode.Multi, plan.Mode);
        Assert.Equal(Enumerable.Range(1, 32).Select(i => (uint)i), plan.AppIds);
    }

    [Fact]
    public void ReadyBeatsAccumulating()
    {
        var plan = FarmPlanner.Plan(In([G(1, hours: 1), G(2, hours: 5)]));
        Assert.Equal(FarmMode.Solo, plan.Mode);
        Assert.Equal(new uint[] { 2 }, plan.AppIds);
    }

    [Fact]
    public void ThresholdZero_EverythingSolo()
    {
        var plan = FarmPlanner.Plan(In([G(1), G(2)], options: new FarmOptions(HoursUntilCardDrops: 0)));
        Assert.Equal(FarmMode.Solo, plan.Mode);
        Assert.Equal(new uint[] { 1 }, plan.AppIds);
    }

    [Fact]
    public void RunNow_OverridesEvenIfAccumulating()
    {
        var plan = FarmPlanner.Plan(In([G(1, hours: 5), G(2, hours: 0)], runNow: 2));
        Assert.Equal(FarmMode.Solo, plan.Mode);
        Assert.Equal(new uint[] { 2 }, plan.AppIds);
    }

    [Fact]
    public void RunNow_IgnoredWhenBlockedOrNoCards()
    {
        var blocked = FarmPlanner.Plan(In([G(1, hours: 1), G(2, hours: 1)], blocked: [2], runNow: 2));
        Assert.Equal(FarmMode.Multi, blocked.Mode);
        Assert.Equal(new uint[] { 1 }, blocked.AppIds);

        var noCards = FarmPlanner.Plan(In([G(1, hours: 5), G(2, cards: 0)], runNow: 2));
        Assert.Equal(FarmMode.Solo, noCards.Mode);
        Assert.Equal(new uint[] { 1 }, noCards.AppIds);
    }

    [Fact]
    public void SoloLimitReached_GameMovesToBackOfQueue()
    {
        var solo = new Dictionary<uint, TimeSpan> { [1] = TimeSpan.FromHours(10) };
        var plan = FarmPlanner.Plan(In([G(1, hours: 5), G(2, hours: 5)], solo: solo));
        Assert.Equal(FarmMode.Solo, plan.Mode);
        Assert.Equal(new uint[] { 2 }, plan.AppIds);
    }

    [Fact]
    public void AllAtSoloLimit_RoundRobinStillPicksOne()
    {
        var solo = new Dictionary<uint, TimeSpan> { [1] = TimeSpan.FromHours(10), [2] = TimeSpan.FromHours(10) };
        var plan = FarmPlanner.Plan(In([G(1, hours: 5), G(2, hours: 5)], solo: solo));
        Assert.Equal(FarmMode.Solo, plan.Mode);
        Assert.Equal(new uint[] { 1 }, plan.AppIds);
    }

    [Fact]
    public void BlockedGame_NeverReturned()
    {
        var plan = FarmPlanner.Plan(In([G(1, hours: 5), G(2, hours: 5)], blocked: [1]));
        Assert.Equal(new uint[] { 2 }, plan.AppIds);
    }

    [Fact]
    public void StrategySolo_FarmsOneGameEvenWithoutHours()
    {
        var plan = FarmPlanner.Plan(In([G(10), G(5, hours: 1)], options: new FarmOptions(Strategy: FarmStrategy.Solo)));
        Assert.Equal(FarmMode.Solo, plan.Mode);
        Assert.Equal(new uint[] { 10 }, plan.AppIds);
    }

    [Fact]
    public void StrategyMulti_FarmsTogetherEvenWhenReady()
    {
        var plan = FarmPlanner.Plan(In([G(10, hours: 8), G(5), G(7, hours: 4)], options: new FarmOptions(Strategy: FarmStrategy.Multi)));
        Assert.Equal(FarmMode.Multi, plan.Mode);
        Assert.Equal(new uint[] { 10, 5, 7 }, plan.AppIds);
    }

    [Fact]
    public void StrategyMulti_CappedAtTheConfiguredCount()
    {
        var games = Enumerable.Range(1, 10).Select(i => G((uint)i, hours: 5));
        var plan = FarmPlanner.Plan(In(games, options: new FarmOptions(MaxConcurrentGames: 4, Strategy: FarmStrategy.Multi)));
        Assert.Equal(new uint[] { 1, 2, 3, 4 }, plan.AppIds);
    }

    [Fact]
    public void RunNow_OverridesStrategyMulti()
    {
        var plan = FarmPlanner.Plan(In([G(10), G(5)], runNow: 5, options: new FarmOptions(Strategy: FarmStrategy.Multi)));
        Assert.Equal(FarmMode.Solo, plan.Mode);
        Assert.Equal(new uint[] { 5 }, plan.AppIds);
    }
}
