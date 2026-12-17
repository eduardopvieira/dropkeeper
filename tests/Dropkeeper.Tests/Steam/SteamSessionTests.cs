using Dropkeeper.Core.Steam;
using SteamKit2;
using Xunit;

namespace Dropkeeper.Tests.Steam;

public class SteamSessionTests
{
    [Theory]
    [InlineData(EResult.InvalidPassword)]
    [InlineData(EResult.AccessDenied)]
    [InlineData(EResult.Expired)]
    [InlineData(EResult.Revoked)]
    public void TryResume_RejectedToken_DeletesAndReturnsFalse(EResult result) =>
        Assert.Equal(ResumeOutcome.DeleteAndNeedsLogin, SteamSession.HandleLogOnResult(result));

    [Theory]
    [InlineData(EResult.TryAnotherCM)]
    [InlineData(EResult.ServiceUnavailable)]
    public void TryResume_TransientFailure_Retries(EResult result) =>
        Assert.Equal(ResumeOutcome.Retry, SteamSession.HandleLogOnResult(result));

    [Fact]
    public void TryResume_Ok_IsLoggedIn() =>
        Assert.Equal(ResumeOutcome.LoggedIn, SteamSession.HandleLogOnResult(EResult.OK));

    [Fact]
    public void LoggedOff_SessionReplaced_Stops() =>
        Assert.Equal(LogOffOutcome.Stop, SteamSession.HandleLoggedOffResult(EResult.LogonSessionReplaced));

    [Fact]
    public void LoggedOff_LoggedInElsewhere_BlockedAndReconnects() =>
        Assert.Equal(LogOffOutcome.BlockedAndReconnect, SteamSession.HandleLoggedOffResult(EResult.LoggedInElsewhere));

    [Theory]
    [InlineData(EResult.ServiceUnavailable)]
    [InlineData(EResult.TryAnotherCM)]
    [InlineData(EResult.Fail)]
    public void LoggedOff_Other_ReconnectsWithBackoff(EResult result) =>
        Assert.Equal(LogOffOutcome.Reconnect, SteamSession.HandleLoggedOffResult(result));

    [Fact]
    public void Qr_WhileLoggedOn_DropsTheConnectionFirst() =>
        Assert.Equal(QrPreparation.DropLoggedOnConnection, SteamSession.PrepareQr(connected: true, SessionStatus.LoggedIn));

    [Theory]
    [InlineData(true, SessionStatus.NeedsLogin)]
    [InlineData(true, SessionStatus.Connecting)]
    [InlineData(false, SessionStatus.Disconnected)]
    [InlineData(false, SessionStatus.NeedsLogin)]
    public void Qr_NotLoggedOn_UsesTheConnectionAsIs(bool connected, SessionStatus status) =>
        Assert.Equal(QrPreparation.None, SteamSession.PrepareQr(connected, status));
}
