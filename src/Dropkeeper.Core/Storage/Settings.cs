using Dropkeeper.Core.Farming;

namespace Dropkeeper.Core.Storage;

public sealed class Settings
{
    public double HoursUntilCardDrops { get; set; } = 3;
    public int IdleRecheckHours { get; set; } = 8;
    public HashSet<uint> Blocked { get; set; } = [];
    public string Theme { get; set; } = "B";

    /// <summary>Always yields valid options: out-of-range values are clamped.</summary>
    public FarmOptions ToFarmOptions()
    {
        var hours = double.IsNaN(HoursUntilCardDrops) ? 3 : Math.Clamp(HoursUntilCardDrops, 0, 10);
        var idle = Math.Clamp(IdleRecheckHours, 1, 48);
        return new FarmOptions(
            HoursUntilCardDrops: hours,
            MaxConcurrentGames: 32,
            MaxSoloTime: TimeSpan.FromHours(10),
            IdleFarmingPeriod: TimeSpan.FromHours(idle));
    }
}
