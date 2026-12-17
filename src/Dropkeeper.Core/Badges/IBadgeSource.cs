using Dropkeeper.Core.Farming;

namespace Dropkeeper.Core.Badges;

public interface IBadgeSource
{
    Task<IReadOnlyList<GameState>> GetAllAsync(CancellationToken ct);

    /// <summary>Reads one game's card page; null when the game has no badge row.</summary>
    Task<GameState?> GetGameAsync(uint appId, string name, CancellationToken ct);
}

/// <summary>Steam served a logged-out page even after a fresh access token.</summary>
public sealed class SessionExpiredException() : Exception("Steam web session expired.");
