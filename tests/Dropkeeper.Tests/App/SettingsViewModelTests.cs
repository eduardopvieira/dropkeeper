using Dropkeeper.App.ViewModels;
using Dropkeeper.Core.Farming;
using Dropkeeper.Core.Storage;
using Dropkeeper.Tests.Fakes;
using Xunit;

namespace Dropkeeper.Tests.App;

public sealed class SettingsViewModelTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dropkeeper-settings").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Settings_ClampsRanges_SavesToStore()
    {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        store.Save(new Settings { HoursUntilCardDrops = 2, IdleRecheckHours = 6, Blocked = [7] });
        var farmer = new Farmer(new FakeSteamSession(), new FakeBadgeSource(), store, TimeProvider.System);
        var vm = new SettingsViewModel(store, farmer);
        Assert.Equal(2, vm.HoursUntilCardDrops);
        Assert.Equal(6, vm.IdleRecheckHours);

        vm.HoursUntilCardDrops = 12;
        Assert.Equal(10, vm.HoursUntilCardDrops);
        vm.HoursUntilCardDrops = -1;
        Assert.Equal(0, vm.HoursUntilCardDrops);
        vm.HoursUntilCardDrops = 1.3; // snaps to the 0.5 step
        Assert.Equal(1.5, vm.HoursUntilCardDrops);
        vm.IdleRecheckHours = 0;
        Assert.Equal(1, vm.IdleRecheckHours);
        vm.IdleRecheckHours = 100;
        Assert.Equal(48, vm.IdleRecheckHours);
        vm.IdleRecheckHours = 12;

        var saved = 0;
        vm.Saved += () => saved++;
        vm.SaveCommand.Execute(null);

        var s = store.Load();
        Assert.Equal(1.5, s.HoursUntilCardDrops);
        Assert.Equal(12, s.IdleRecheckHours);
        Assert.Equal([7u], s.Blocked); // the rest of the settings is kept
        Assert.Equal("B", s.Theme);
        Assert.Equal(1, saved);
        Assert.Null(vm.ErrorText);
    }
}
