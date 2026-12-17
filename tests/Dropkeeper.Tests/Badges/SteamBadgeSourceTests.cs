using System.Net;
using Dropkeeper.Core.Badges;
using Dropkeeper.Core.Steam;
using Xunit;

namespace Dropkeeper.Tests.Badges;

public class SteamBadgeSourceTests
{
    private const ulong SteamId = 76561198000000000UL;

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Badges", "Fixtures", name));

    private sealed class FakeHandler(Func<Uri, string> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(respond(request.RequestUri!)) });
        }
    }

    private sealed class FakeSession : ISteamSession
    {
        public int ForcedRefreshes { get; private set; }
        public SessionStatus Status => SessionStatus.LoggedIn;
        public ulong SteamId => SteamBadgeSourceTests.SteamId;
        public string? AccountName => "alice";
        public event Action<SessionStatus>? StatusChanged { add { } remove { } }
        public event Action<bool>? PlayingBlockedChanged { add { } remove { } }
        public event Action? NewItemsReceived { add { } remove { } }
        public Task<bool> TryResumeAsync(CancellationToken ct) => Task.FromResult(true);
        public Task LoginWithQrAsync(Action<string> onChallengeUrl, CancellationToken ct) => Task.CompletedTask;
        public Task SetGamesPlayedAsync(IReadOnlyList<uint> appIds) => Task.CompletedTask;
        public Task LogoutAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public Task<string> GetAccessTokenAsync(bool forceRefresh, CancellationToken ct)
        {
            if (forceRefresh) ForcedRefreshes++;
            return Task.FromResult("eyJaccess.token.sig");
        }
    }

    [Fact]
    public async Task BadgeSource_ReadsAllPages()
    {
        // page 1 links to pages 2 and 3; drop the page-3 link so exactly the two fixtures are merged.
        var page1 = Fixture("badges_page1.html").Replace("<a class=\"pagelink\" href=\"?p=3\">3</a>", "");
        var handler = new FakeHandler(uri => uri.Query.Contains("p=2") ? Fixture("badges_page2.html") : page1);
        using var source = new SteamBadgeSource(new FakeSession(), handler);

        var games = await source.GetAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal([440u, 730u, 570u, 620u, 400u], games.Select(g => g.AppId).ToArray());
        Assert.Equal(
            [$"https://steamcommunity.com/profiles/{SteamId}/badges/?p=1&l=english", $"https://steamcommunity.com/profiles/{SteamId}/badges/?p=2&l=english"],
            handler.Requests.Select(r => r.RequestUri!.ToString()).ToArray());
        Assert.All(handler.Requests, r => Assert.Contains($"steamLoginSecure={SteamId}%7C%7CeyJaccess.token.sig", r.Headers.GetValues("Cookie").Single()));
    }

    [Fact]
    public async Task BadgeSource_GameCardsPage_ParsesSingleGame()
    {
        var handler = new FakeHandler(_ => Fixture("gamecards_single.html"));
        using var source = new SteamBadgeSource(new FakeSession(), handler);

        var game = await source.GetGameAsync(220, "Half-Life 2", TestContext.Current.CancellationToken);

        Assert.NotNull(game);
        Assert.Equal(220u, game.AppId);
        Assert.Equal($"https://steamcommunity.com/profiles/{SteamId}/gamecards/220/?l=english", handler.Requests.Single().RequestUri!.ToString());
    }

    [Fact]
    public async Task BadgeSource_LoggedOut_RefreshesTokenOnceThenThrows()
    {
        var session = new FakeSession();
        var handler = new FakeHandler(_ => Fixture("login.html"));
        using var source = new SteamBadgeSource(session, handler);

        await Assert.ThrowsAsync<SessionExpiredException>(() => source.GetAllAsync(TestContext.Current.CancellationToken));

        Assert.Equal(1, session.ForcedRefreshes);
        Assert.Equal(2, handler.Requests.Count);
    }
}
