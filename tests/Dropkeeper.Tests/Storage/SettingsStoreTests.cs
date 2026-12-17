using Xunit;
using Dropkeeper.Core.Storage;

namespace Dropkeeper.Tests.Storage;

public class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dropkeeper-settings").FullName;
    private string FilePath => Path.Combine(_dir, "settings.json");

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Settings_RoundTrip()
    {
        var store = new SettingsStore(FilePath);
        store.Save(new Settings { HoursUntilCardDrops = 5, IdleRecheckHours = 12, Blocked = [440, 730], Theme = "A" });

        var loaded = store.Load();

        Assert.Equal(5, loaded.HoursUntilCardDrops);
        Assert.Equal(12, loaded.IdleRecheckHours);
        Assert.Equal(new uint[] { 440, 730 }, loaded.Blocked.OrderBy(x => x));
        Assert.Equal("A", loaded.Theme);
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void Settings_MissingFile_Defaults()
    {
        var loaded = new SettingsStore(FilePath).Load();

        Assert.Equal(3, loaded.HoursUntilCardDrops);
        Assert.Equal(8, loaded.IdleRecheckHours);
    }

    [Fact]
    public void Settings_CorruptFile_DefaultsAndBackup()
    {
        File.WriteAllText(FilePath, "{ not json");

        var loaded = new SettingsStore(FilePath).Load();

        Assert.Equal(3, loaded.HoursUntilCardDrops);
        Assert.False(File.Exists(FilePath));
        Assert.True(File.Exists(FilePath + ".bak"));
    }

    [Fact]
    public void Settings_ToFarmOptions_MapsValues()
    {
        var options = new Settings { HoursUntilCardDrops = 2, IdleRecheckHours = 6 }.ToFarmOptions();

        Assert.Equal(2, options.HoursUntilCardDrops);
        Assert.Equal(TimeSpan.FromHours(6), options.IdleRecheck);
        Assert.Equal(32, options.MaxConcurrentGames);
        Assert.Equal(TimeSpan.FromHours(10), options.SoloLimit);
    }

    [Fact]
    public void Settings_ToFarmOptions_ClampsOutOfRangeValues()
    {
        var high = new Settings { HoursUntilCardDrops = 99, IdleRecheckHours = 999 }.ToFarmOptions();
        var low = new Settings { HoursUntilCardDrops = -5, IdleRecheckHours = 0 }.ToFarmOptions();
        var nan = new Settings { HoursUntilCardDrops = double.NaN }.ToFarmOptions();

        Assert.Equal(10, high.HoursUntilCardDrops);
        Assert.Equal(TimeSpan.FromHours(48), high.IdleRecheck);
        Assert.Equal(0, low.HoursUntilCardDrops);
        Assert.Equal(TimeSpan.FromHours(1), low.IdleRecheck);
        Assert.Equal(3, nan.HoursUntilCardDrops);
        Assert.True(high.MaxConcurrentGames > 0 && high.SoloLimit > TimeSpan.Zero);
    }
}
