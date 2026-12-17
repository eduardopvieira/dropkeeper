using Dropkeeper.Core.Badges;
using Dropkeeper.Core.Farming;

namespace Dropkeeper.Tests.Fakes;

/// <summary>Serves a mutable list of games and counts reads.</summary>
public sealed class FakeBadgeSource(params GameState[] games) : IBadgeSource
{
    private readonly Lock _gate = new();
    private readonly List<GameState> _games = [.. games];
    private readonly List<uint> _gameReads = [];
    private int _allReads;

    public Exception? ThrowOnRead { get; set; }

    /// <summary>GetGameAsync answers null ("unknown": the card page could not be read).</summary>
    public bool GameReadUnknown { get; set; }

    public int AllReads { get { lock (_gate) return _allReads; } }

    /// <summary>App ids passed to GetGameAsync, in order.</summary>
    public IReadOnlyList<uint> GameReads { get { lock (_gate) return [.. _gameReads]; } }

    public void Set(GameState game)
    {
        lock (_gate)
        {
            var i = _games.FindIndex(g => g.AppId == game.AppId);
            if (i >= 0) _games[i] = game;
            else _games.Add(game);
        }
    }

    public Task<IReadOnlyList<GameState>> GetAllAsync(CancellationToken ct)
    {
        lock (_gate)
        {
            _allReads++;
            if (ThrowOnRead is { } ex) return Task.FromException<IReadOnlyList<GameState>>(ex);
            return Task.FromResult<IReadOnlyList<GameState>>([.. _games]);
        }
    }

    public Task<GameState?> GetGameAsync(uint appId, string name, CancellationToken ct)
    {
        lock (_gate)
        {
            _gameReads.Add(appId);
            if (ThrowOnRead is { } ex) return Task.FromException<GameState?>(ex);
            if (GameReadUnknown) return Task.FromResult<GameState?>(null);
            return Task.FromResult(_games.FirstOrDefault(g => g.AppId == appId));
        }
    }
}
