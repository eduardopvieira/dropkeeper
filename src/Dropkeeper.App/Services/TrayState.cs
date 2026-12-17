using Dropkeeper.App.Resources;
using Dropkeeper.Core.Farming;

namespace Dropkeeper.App.Services;

/// <summary>Which tray icon (asset name under <c>Assets/</c>, without <c>.png</c>) and tooltip each status shows.</summary>
public static class TrayState
{
    public static (string IconAsset, string Tooltip) For(FarmerStatus s) => s switch
    {
        FarmerStatus.Farming => ("tray-farming", Strings.StatusFarming),
        FarmerStatus.Connecting => ("tray-farming", Strings.StatusConnecting),
        FarmerStatus.PausedByUser => ("tray-paused", Strings.StatusPaused),
        FarmerStatus.PlayingElsewhere => ("tray-playing", Strings.StatusPlayingElsewhere),
        FarmerStatus.Done => ("tray-done", Strings.StatusDone),
        FarmerStatus.NeedsLogin => ("tray-login", Strings.StatusNeedsLogin),
        FarmerStatus.Error => ("tray-login", Strings.StatusError),
        _ => throw new ArgumentOutOfRangeException(nameof(s), s, null),
    };
}
