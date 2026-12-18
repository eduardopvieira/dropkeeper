namespace Dropkeeper.Core.Farming;

public sealed record FarmOptions(
    double HoursUntilCardDrops = 3,
    int MaxConcurrentGames = 32,
    TimeSpan? MaxSoloTime = null,
    TimeSpan? FarmingDelay = null,
    TimeSpan? IdleFarmingPeriod = null,
    FarmStrategy Strategy = FarmStrategy.Auto)
{
    public TimeSpan SoloLimit => MaxSoloTime ?? TimeSpan.FromHours(10);
    public TimeSpan CheckInterval => FarmingDelay ?? TimeSpan.FromMinutes(15);
    public TimeSpan IdleRecheck => IdleFarmingPeriod ?? TimeSpan.FromHours(8);

    /// <summary>
    /// Hours from which a game farms alone: the setting in Auto, none in Solo (every game is ready),
    /// never in Multi.
    /// </summary>
    public double SoloThreshold => Strategy switch
    {
        FarmStrategy.Solo => 0,
        FarmStrategy.Multi => double.PositiveInfinity,
        _ => HoursUntilCardDrops,
    };
}
