namespace Dropkeeper.Core.Steam;

/// <summary>Reconnect delays: 5 s, doubling each time, capped at 5 min.</summary>
public sealed class Backoff
{
    private static readonly TimeSpan First = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Cap = TimeSpan.FromMinutes(5);

    private TimeSpan _next = First;

    public TimeSpan Next()
    {
        var current = _next;
        _next = current * 2 > Cap ? Cap : current * 2;
        return current;
    }

    public void Reset() => _next = First;
}
