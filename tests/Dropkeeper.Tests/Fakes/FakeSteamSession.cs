using Dropkeeper.Core.Steam;

namespace Dropkeeper.Tests.Fakes;

/// <summary>Records declared games; tests raise session events by hand.</summary>
public sealed class FakeSteamSession : ISteamSession
{
    private readonly Lock _gate = new();
    private readonly List<IReadOnlyList<uint>> _declared = [];

    public SessionStatus Status { get; set; } = SessionStatus.LoggedIn;
    public ulong SteamId => 76561197960287930;
    public string? AccountName => "fake";

    public event Action<SessionStatus>? StatusChanged;
    public event Action<bool>? PlayingBlockedChanged;
    public event Action? NewItemsReceived;

    /// <summary>Every SetGamesPlayedAsync call, in order.</summary>
    public IReadOnlyList<IReadOnlyList<uint>> Declared
    {
        get { lock (_gate) return [.. _declared]; }
    }

    public IReadOnlyList<uint>? LastDeclared
    {
        get { lock (_gate) return _declared.Count == 0 ? null : _declared[^1]; }
    }

    public bool HasSubscribers => StatusChanged is not null || PlayingBlockedChanged is not null || NewItemsReceived is not null;

    public void RaiseStatus(SessionStatus status)
    {
        Status = status;
        StatusChanged?.Invoke(status);
    }

    public void RaisePlayingBlocked(bool blocked) => PlayingBlockedChanged?.Invoke(blocked);

    public void RaiseNewItems() => NewItemsReceived?.Invoke();

    public Task SetGamesPlayedAsync(IReadOnlyList<uint> appIds)
    {
        lock (_gate) _declared.Add([.. appIds]);
        return Task.CompletedTask;
    }

    public Task<bool> TryResumeAsync(CancellationToken ct) => throw new NotSupportedException("The Farmer must not log in.");

    /// <summary>Plays the QR login; when unset, logging in is a test failure (the Farmer must not log in).</summary>
    public Func<Action<string>, CancellationToken, Task>? QrLogin { get; set; }

    public Task LoginWithQrAsync(Action<string> onChallengeUrl, CancellationToken ct) =>
        QrLogin?.Invoke(onChallengeUrl, ct) ?? throw new NotSupportedException("The Farmer must not log in.");

    public Task<string> GetAccessTokenAsync(bool forceRefresh, CancellationToken ct) => Task.FromResult("token");

    public int LogoutCalls { get; private set; }

    public Task LogoutAsync()
    {
        LogoutCalls++;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
