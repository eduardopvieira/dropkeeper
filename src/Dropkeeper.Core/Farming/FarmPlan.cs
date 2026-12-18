namespace Dropkeeper.Core.Farming;

public enum FarmMode { Done, Paused, Solo, Multi }

/// <summary>
/// The mode the user picks. Auto: games farm together until they reach <see cref="FarmOptions.HoursUntilCardDrops"/>,
/// then one at a time. Solo: always one at a time. Multi: always together.
/// </summary>
public enum FarmStrategy { Auto, Solo, Multi }

public sealed record FarmPlan(FarmMode Mode, IReadOnlyList<uint> AppIds);

public sealed record PlannerInput(
    IReadOnlyList<GameState> Games,
    IReadOnlySet<uint> Blocked,
    uint? RunNow,
    IReadOnlyDictionary<uint, TimeSpan> SoloTime,
    bool Paused,
    FarmOptions Options);
