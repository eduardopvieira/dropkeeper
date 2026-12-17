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
}
