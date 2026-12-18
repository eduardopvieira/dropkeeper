using System.Text.Json.Serialization;
using Dropkeeper.Core.Farming;

namespace Dropkeeper.Core.Storage;

public sealed class Settings
{
    /// <summary>Written as its name ("Auto", "Solo", "Multi") so the file stays readable.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<FarmStrategy>))]
    public FarmStrategy Strategy { get; set; } = FarmStrategy.Auto;

    public double HoursUntilCardDrops { get; set; } = 3;

    /// <summary>How many games farm together (Auto and Multi), 1 to 32.</summary>
    public int MaxConcurrentGames { get; set; } = 32;

    /// <summary>Hours one game farms alone before the next one gets a turn (Auto and Solo), 1 to 24.</summary>
    public int SoloHoursPerGame { get; set; } = 10;

    public int IdleRecheckHours { get; set; } = 8;
    public HashSet<uint> Blocked { get; set; } = [];
    public string Theme { get; set; } = "B";

    /// <summary>UI language: "en" (default) or "pt-BR". Read once at startup.</summary>
    public string Language { get; set; } = "en";

    /// <summary>Show a desktop notification when a card drops.</summary>
    public bool NotifyCardDrops { get; set; } = true;

    /// <summary>Look for a newer release on GitHub once a day.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Always yields valid options: out-of-range values are clamped.</summary>
    public FarmOptions ToFarmOptions()
    {
        var hours = double.IsNaN(HoursUntilCardDrops) ? 3 : Math.Clamp(HoursUntilCardDrops, 0, 10);
        var idle = Math.Clamp(IdleRecheckHours, 1, 48);
        return new FarmOptions(
            HoursUntilCardDrops: hours,
            MaxConcurrentGames: Math.Clamp(MaxConcurrentGames, 1, 32),
            MaxSoloTime: TimeSpan.FromHours(Math.Clamp(SoloHoursPerGame, 1, 24)),
            IdleFarmingPeriod: TimeSpan.FromHours(idle),
            Strategy: Enum.IsDefined(Strategy) ? Strategy : FarmStrategy.Auto);
    }
}
