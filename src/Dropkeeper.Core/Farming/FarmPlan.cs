namespace Dropkeeper.Core.Farming;

public enum FarmMode { Done, Paused, Solo, Multi }

public sealed record FarmPlan(FarmMode Mode, IReadOnlyList<uint> AppIds);

public sealed record PlannerInput(
    IReadOnlyList<GameState> Games,
    IReadOnlySet<uint> Blocked,
    uint? RunNow,
    IReadOnlyDictionary<uint, TimeSpan> SoloTime,
    bool Paused,
    FarmOptions Options);
