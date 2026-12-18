using Dropkeeper.App.Services;
using Dropkeeper.Core.Farming;
using Xunit;

namespace Dropkeeper.Tests.App;

public class TrayStateTests
{
    [Fact]
    public void TrayState_MapsEveryStatus()
    {
        var assets = FindAssetsDir();
        foreach (var status in Enum.GetValues<FarmerStatus>())
        {
            var (asset, tooltip) = TrayState.For(status);
            Assert.False(string.IsNullOrWhiteSpace(asset), $"{status} has no icon");
            Assert.True(File.Exists(Path.Combine(assets, asset + ".png")), $"{status}: {asset}.png is missing");
            Assert.False(string.IsNullOrWhiteSpace(tooltip), $"{status} has no tooltip");
        }

        Assert.Equal("tray-farming", TrayState.For(FarmerStatus.Farming).IconAsset);
        Assert.Equal(("tray-farming", "Connecting…"), TrayState.For(FarmerStatus.Connecting));
        Assert.Equal("tray-paused", TrayState.For(FarmerStatus.PausedByUser).IconAsset);
        Assert.Equal("tray-playing", TrayState.For(FarmerStatus.PlayingElsewhere).IconAsset);
        Assert.Equal("tray-done", TrayState.For(FarmerStatus.Done).IconAsset);
        Assert.Equal("tray-login", TrayState.For(FarmerStatus.NeedsLogin).IconAsset);
        Assert.Equal("tray-login", TrayState.For(FarmerStatus.Error).IconAsset);
    }

    private static string FindAssetsDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Dropkeeper.App", "Assets");
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException("src/Dropkeeper.App/Assets not found above the test output.");
    }
}
