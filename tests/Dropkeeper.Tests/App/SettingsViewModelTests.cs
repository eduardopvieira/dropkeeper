using Dropkeeper.App.ViewModels;
using Dropkeeper.Core.Farming;
using Dropkeeper.Core.Storage;
using Dropkeeper.Tests.Fakes;
using Xunit;

namespace Dropkeeper.Tests.App;

public sealed class SettingsViewModelTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dropkeeper-settings").FullName;

    public void Dispose() => TempDir.Delete(_dir);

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
        Assert.True(vm.NotifyCardDrops);

        var saved = 0;
        vm.Saved += () => saved++;
        vm.SaveCommand.Execute(null);

        var s = store.Load();
        Assert.Equal(1.5, s.HoursUntilCardDrops);
        Assert.Equal(12, s.IdleRecheckHours);
        Assert.Equal([7u], s.Blocked); // the rest of the settings is kept
        Assert.Equal("B", s.Theme);
        Assert.True(s.NotifyCardDrops);
        Assert.Equal(1, saved);
        Assert.Null(vm.ErrorText);
    }

    [Fact]
    public void ModeValues_ClampAndSave_KeepingTheMode()
    {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        store.Save(new Settings { Strategy = FarmStrategy.Solo, MaxConcurrentGames = 20, SoloHoursPerGame = 6 });
        var farmer = new Farmer(new FakeSteamSession(), new FakeBadgeSource(), store, TimeProvider.System);
        var vm = new SettingsViewModel(store, farmer);
        Assert.Equal(20, vm.MaxConcurrentGames);
        Assert.Equal(6, vm.SoloHoursPerGame);

        vm.MaxConcurrentGames = 0;
        Assert.Equal(1, vm.MaxConcurrentGames);
        vm.MaxConcurrentGames = 50;
        Assert.Equal(32, vm.MaxConcurrentGames);
        vm.SoloHoursPerGame = 0;
        Assert.Equal(1, vm.SoloHoursPerGame);
        vm.SoloHoursPerGame = 30;
        Assert.Equal(24, vm.SoloHoursPerGame);

        vm.MaxConcurrentGames = 8;
        vm.SoloHoursPerGame = 5;
        vm.SaveCommand.Execute(null);

        var s = store.Load();
        Assert.Equal(8, s.MaxConcurrentGames);
        Assert.Equal(5, s.SoloHoursPerGame);
        Assert.Equal(FarmStrategy.Solo, s.Strategy);
    }

    [Fact]
    public void Language_DefaultsToEnglish_SavesPortuguese()
    {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        var farmer = new Farmer(new FakeSteamSession(), new FakeBadgeSource(), store, TimeProvider.System);
        var vm = new SettingsViewModel(store, farmer);
        Assert.Equal(["English", "Português (Brasil)"], vm.LanguageNames);
        Assert.Equal(0, vm.LanguageIndex);

        vm.LanguageIndex = 7;
        Assert.Equal(0, vm.LanguageIndex);
        vm.LanguageIndex = 1;
        vm.SaveCommand.Execute(null);

        Assert.Equal("pt-BR", store.Load().Language);
        Assert.Equal(1, new SettingsViewModel(store, farmer).LanguageIndex);
    }

    [Fact]
    public void CheckForUpdates_OnByDefault_CanBeTurnedOff()
    {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        var farmer = new Farmer(new FakeSteamSession(), new FakeBadgeSource(), store, TimeProvider.System);
        var vm = new SettingsViewModel(store, farmer);
        Assert.True(vm.CheckForUpdates);

        vm.CheckForUpdates = false;
        vm.SaveCommand.Execute(null);

        Assert.False(store.Load().CheckForUpdates);
    }
}
