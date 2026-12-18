namespace Dropkeeper.Core.Farming;

public enum FarmerStatus { NeedsLogin, Connecting, Farming, PausedByUser, PlayingElsewhere, Done, Error }

/// <summary>Why the Farmer stopped with <see cref="FarmerStatus.Error"/>; the app words it.</summary>
public enum FarmerError { SessionReplaced }

public enum GameRowState { Dropping, Accumulating, Queued, Blocked }

public sealed record GameRow(
    uint AppId,
    string Name,
    int CardsRemaining,
    double HoursPlayed,
    GameRowState State,
    double HoursProgress /* 0..1 toward threshold */,
    bool IsRunNow = false /* the user picked it with "Rodar agora" */);

public sealed record FarmerSnapshot(
    FarmerStatus Status,
    IReadOnlyList<GameRow> Games,
    int TotalCards,
    int GameCount,
    int SoloCount,
    int MultiCount,
    FarmerError? Error,
    FarmOptions? Options = null /* the settings in use, for the mode band */);
