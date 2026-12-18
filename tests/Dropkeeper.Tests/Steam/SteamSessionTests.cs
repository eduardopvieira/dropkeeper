using Dropkeeper.Core.Steam;
using Dropkeeper.Core.Storage;
using Dropkeeper.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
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

    /// <summary>Networks that drop TCP 27017 still reach Steam over WebSocket (port 443).</summary>
    [Fact]
    public async Task Client_CanUseWebSocket()
    {
        await using var session = new SteamSession(new FailingStore(), NullLogger.Instance);
        Assert.True(session.ClientProtocols.HasFlag(ProtocolTypes.WebSocket));
    }

    /// <summary>SteamKit2 3.5's WebSocket Disconnect threw (SteamRE/SteamKit#1656); 4.0 fixed it.</summary>
    [Fact]
    public void SteamKit_HasTheWebSocketTeardownFix() =>
        Assert.True(typeof(SteamClient).Assembly.GetName().Version!.Major >= 4);

    private sealed class FailingStore : ITokenStore
    {
        public bool IsPersistent => true;
        public Task<StoredLogin?> LoadAsync() => Task.FromResult<StoredLogin?>(null);
        public Task SaveAsync(StoredLogin login) => Task.FromException(new IOException("keychain locked"));
        public Task DeleteAsync() => Task.CompletedTask;
    }

    [Fact]
    public async Task LogOn_AfterLoggedInElsewhere_ClearsPlayingBlocked()
    {
        await using var session = new SteamSession(new NullTokenStore(), NullLogger.Instance);
        var events = new List<bool>();
        session.PlayingBlockedChanged += events.Add;

        session.ApplyLoggedOffResult(EResult.LoggedInElsewhere);
        Assert.Equal([true], events);

        session.ApplyLogOnResult(EResult.OK);

        Assert.Equal([true, false], events);
        Assert.Equal(SessionStatus.LoggedIn, session.Status);
    }

    [Fact]
    public async Task LogOn_NotBlocked_RaisesNoPlayingEvent()
    {
        await using var session = new SteamSession(new NullTokenStore(), NullLogger.Instance);
        var events = new List<bool>();
        session.PlayingBlockedChanged += events.Add;

        session.ApplyLogOnResult(EResult.OK);

        Assert.Empty(events);
    }

    [Fact]
    public async Task SaveLogin_StoreFails_LogsAndContinuesUnsaved()
    {
        var log = new ListLogger();
        await using var session = new SteamSession(new FailingStore(), log);
        var login = new StoredLogin("someaccount", 76561198000000000, "eyJsecret.refresh.token");

        Assert.False(await session.TrySaveLoginAsync(login));

        Assert.True(session.LoginSaveFailed);
        Assert.Contains(log.Lines, l => l.Contains("IOException"));
        Assert.DoesNotContain(log.Lines, l => l.Contains("someaccount") || l.Contains("eyJsecret"));
    }
}
