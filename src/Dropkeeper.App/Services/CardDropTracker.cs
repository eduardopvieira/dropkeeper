using Dropkeeper.Core.Farming;

namespace Dropkeeper.App.Services;

/// <summary>
/// Follows the Farmer's snapshots and reports the cards that dropped between one and the next. The baseline is
/// forgotten while the list is not trustworthy (connecting, login needed, error), so the first read after opening
/// the app or logging in again never reports anything. Not thread-safe: feed it from one thread.
/// </summary>
public sealed class CardDropTracker
{
    private IReadOnlyList<GameRow>? _baseline;

    public IReadOnlyList<CardDrop> Observe(FarmerSnapshot snapshot)
    {
        if (snapshot.Status is FarmerStatus.Connecting or FarmerStatus.NeedsLogin or FarmerStatus.Error)
        {
            _baseline = null;
            return [];
        }
        var drops = CardDropDetector.Detect(_baseline, snapshot.Games);
        _baseline = snapshot.Games;
        return drops;
    }
}
