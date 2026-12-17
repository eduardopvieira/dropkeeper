using Dropkeeper.App.ViewModels;
using Dropkeeper.Core.Storage;
using Dropkeeper.Tests.Fakes;
using Xunit;

namespace Dropkeeper.Tests.App;

public class LoginViewModelTests
{
    private sealed class FakeTokenStore(bool persistent) : ITokenStore
    {
        public bool IsPersistent => persistent;
        public Task<StoredLogin?> LoadAsync() => Task.FromResult<StoredLogin?>(null);
        public Task SaveAsync(StoredLogin login) => Task.CompletedTask;
        public Task DeleteAsync() => Task.CompletedTask;
    }

    [Fact]
    public async Task Login_ChallengeUrlChange_RegeneratesQr()
    {
        var session = new FakeSteamSession();
        var vm = new LoginViewModel(session, new FakeTokenStore(persistent: true));
        var seen = new List<byte[]?>();
        session.QrLogin = (onChallengeUrl, _) =>
        {
            onChallengeUrl("https://s.team/q/1/1111111111111111111");
            seen.Add(vm.QrPng);
            onChallengeUrl("https://s.team/q/1/2222222222222222222");
            seen.Add(vm.QrPng);
            return Task.CompletedTask;
        };

        await vm.StartCommand.ExecuteAsync(null);

        Assert.Equal(2, seen.Count);
        Assert.NotNull(seen[0]);
        Assert.NotNull(seen[1]);
        Assert.NotSame(seen[0], seen[1]);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, seen[1]![..4]); // PNG signature
    }

    [Fact]
    public void Login_NonPersistentStore_ShowsWarning()
    {
        var session = new FakeSteamSession();
        Assert.True(new LoginViewModel(session, new FakeTokenStore(persistent: false)).PersistenceWarning);
        Assert.False(new LoginViewModel(session, new FakeTokenStore(persistent: true)).PersistenceWarning);
    }

    [Fact]
    public void OfferRelogin_ShowsTheButton_WithoutStartingTheQr()
    {
        var session = new FakeSteamSession(); // QrLogin unset: starting a login would throw
        var vm = new LoginViewModel(session, new FakeTokenStore(persistent: true));

        vm.OfferRelogin();

        Assert.True(vm.CanRelogin);
        Assert.False(vm.CanRetry);
        Assert.Null(vm.QrPng);
        Assert.False(vm.StartCommand.IsRunning);
    }

    [Fact]
    public async Task Relogin_Pressed_StartsTheQr_HidesTheButton()
    {
        var session = new FakeSteamSession();
        var vm = new LoginViewModel(session, new FakeTokenStore(persistent: true));
        var started = 0;
        session.QrLogin = (_, _) =>
        {
            started++;
            return Task.CompletedTask;
        };
        vm.OfferRelogin();

        await vm.StartCommand.ExecuteAsync(null);

        Assert.Equal(1, started);
        Assert.False(vm.CanRelogin);
    }

    [Fact]
    public async Task Login_Failure_IsLogged_RetryOffered()
    {
        var session = new FakeSteamSession { QrLogin = (_, _) => throw new TimeoutException("qr expired") };
        var log = new ListLogger();
        var vm = new LoginViewModel(session, new FakeTokenStore(persistent: true), log);

        await vm.StartCommand.ExecuteAsync(null);

        Assert.True(vm.CanRetry);
        Assert.Contains(log.Lines, l => l.Contains("TimeoutException") && l.Contains("qr expired"));
    }
}
