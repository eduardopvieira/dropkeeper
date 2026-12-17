namespace Dropkeeper.Core.Farming;

public sealed record GameState(uint AppId, string Name, int CardsRemaining, double HoursPlayed);
