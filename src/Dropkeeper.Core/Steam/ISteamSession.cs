namespace Dropkeeper.Core.Steam;

public enum SessionStatus { Disconnected, Connecting, NeedsLogin, LoggedIn }

/// <summary>
/// The one Steam connection of the app. Events are raised on a background thread; consumers marshal.
/// </summary>
public interface ISteamSession : IAsyncDisposable
{
    SessionStatus Status { get; }
    ulong SteamId { get; }
    string? AccountName { get; }

    event Action<SessionStatus>? StatusChanged;

    /// <summary>True while the user plays a game elsewhere on this account.</summary>
    event Action<bool>? PlayingBlockedChanged;

    event Action? NewItemsReceived;

    /// <summary>Logs on with the stored token. Returns false (and deletes the token) if Steam rejects it.</summary>
    Task<bool> TryResumeAsync(CancellationToken ct);

    /// <summary>Calls <paramref name="onChallengeUrl"/> with every QR challenge URL, then saves the login and logs on.</summary>
    Task LoginWithQrAsync(Action<string> onChallengeUrl, CancellationToken ct);

    /// <summary>Declares the games being played. An empty list clears.</summary>
    Task SetGamesPlayedAsync(IReadOnlyList<uint> appIds);

    Task<string> GetAccessTokenAsync(bool forceRefresh, CancellationToken ct);

    /// <summary>Revokes the refresh token (best effort), deletes it and disconnects.</summary>
    Task LogoutAsync();
}
