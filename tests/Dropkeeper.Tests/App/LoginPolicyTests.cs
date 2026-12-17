using Dropkeeper.App.Services;
using Dropkeeper.Core.Farming;
using Dropkeeper.Core.Steam;
using Xunit;

namespace Dropkeeper.Tests.App;

public class LoginPolicyTests
{
    [Fact]
    public void WebExpired_WhileCmLoggedIn_AsksTheUser() =>
        Assert.Equal(LoginStart.AskUser,
            LoginPolicy.Decide(forceQr: false, resuming: false, SessionStatus.LoggedIn, FarmerStatus.NeedsLogin));

    [Fact]
    public void CmNeedsLogin_StartsTheQr() =>
        Assert.Equal(LoginStart.Qr,
            LoginPolicy.Decide(forceQr: false, resuming: false, SessionStatus.NeedsLogin, FarmerStatus.NeedsLogin));

    [Fact]
    public void FarmerNeedsLogin_CmNotLoggedIn_StartsTheQr() =>
        Assert.Equal(LoginStart.Qr,
            LoginPolicy.Decide(forceQr: false, resuming: false, SessionStatus.Disconnected, FarmerStatus.NeedsLogin));

    [Fact]
    public void Forced_StartsTheQr() =>
        Assert.Equal(LoginStart.Qr,
            LoginPolicy.Decide(forceQr: true, resuming: true, SessionStatus.Connecting, null));

    [Theory]
    [InlineData(true, SessionStatus.NeedsLogin)]
    [InlineData(false, SessionStatus.Connecting)]
    [InlineData(false, SessionStatus.LoggedIn)]
    public void NothingToDo_WaitsQuietly(bool resuming, SessionStatus status) =>
        Assert.Equal(LoginStart.None, LoginPolicy.Decide(forceQr: false, resuming, status, FarmerStatus.Farming));
}
