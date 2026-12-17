namespace Dropkeeper.Core.Farming;

public sealed record FarmOptions(
    double HoursUntilCardDrops = 3,
    int MaxConcurrentGames = 32,
    TimeSpan? MaxSoloTime = null,
    TimeSpan? FarmingDelay = null,
    TimeSpan? IdleFarmingPeriod = null)
{
    public TimeSpan SoloLimit => MaxSoloTime ?? TimeSpan.FromHours(10);
    public TimeSpan CheckInterval => FarmingDelay ?? TimeSpan.FromMinutes(15);
    public TimeSpan IdleRecheck => IdleFarmingPeriod ?? TimeSpan.FromHours(8);
}
