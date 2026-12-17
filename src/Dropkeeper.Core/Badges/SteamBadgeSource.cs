using System.Diagnostics;
using Dropkeeper.Core.Farming;
using Dropkeeper.Core.Steam;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dropkeeper.Core.Badges;

/// <summary>Reads badge pages from steamcommunity.com with the session's web cookies, at most one request per second.</summary>
public sealed class SteamBadgeSource : IBadgeSource, IDisposable
{
    private static readonly TimeSpan MinSpacing = TimeSpan.FromSeconds(1);

    private readonly ISteamSession _session;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ILogger _log;
    private long _lastRequest;

    /// <remarks>Logs page counts and outcomes only: never a URL, cookie or token.</remarks>
    public SteamBadgeSource(ISteamSession session, HttpMessageHandler? handler = null, ILogger? log = null)
    {
        _session = session;
        _log = log ?? NullLogger.Instance;
        _http = new HttpClient(handler ?? new HttpClientHandler { UseCookies = false }, disposeHandler: handler is null)
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
    }

    public async Task<IReadOnlyList<GameState>> GetAllAsync(CancellationToken ct)
    {
        var first = await FetchAsync(BadgesUrl(1), ct);
        var games = new List<GameState>(BadgeParser.ParseBadgesPage(first));
        var pages = BadgeParser.ParsePageCount(first);
        for (var page = 2; page <= pages; page++)
            games.AddRange(BadgeParser.ParseBadgesPage(await FetchAsync(BadgesUrl(page), ct)));
        _log.LogInformation("Badge pages read: {Pages} pages, {Games} games", pages, games.Count);
        return games;
    }

    public async Task<GameState?> GetGameAsync(uint appId, string name, CancellationToken ct)
    {
        var html = await FetchAsync(new Uri($"{ProfileUrl}/gamecards/{appId}/?l=english"), ct);
        return BadgeParser.ParseGameCardsPage(html, appId, name);
    }

    public void Dispose()
    {
        _http.Dispose();
        _gate.Dispose();
    }

    private string ProfileUrl => $"https://steamcommunity.com/profiles/{_session.SteamId}";

    private Uri BadgesUrl(int page) => new($"{ProfileUrl}/badges/?p={page}&l=english");

    /// <summary>Gets a page; if it looks logged out, refreshes the access token once and retries.</summary>
    private async Task<string> FetchAsync(Uri uri, CancellationToken ct)
    {
        var html = await GetAsync(uri, forceRefresh: false, ct);
        if (BadgeParser.LooksLoggedIn(html)) return html;
        _log.LogInformation("Steam page looked logged out; retrying with a fresh access token");
        html = await GetAsync(uri, forceRefresh: true, ct);
        if (BadgeParser.LooksLoggedIn(html)) return html;
        _log.LogWarning("Steam page still looked logged out after a fresh access token");
        throw new SessionExpiredException();
    }

    private async Task<string> GetAsync(Uri uri, bool forceRefresh, CancellationToken ct)
    {
        var token = await _session.GetAccessTokenAsync(forceRefresh, ct);
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Add("Cookie", SteamWebCookies.Build(_session.SteamId, token).GetCookieHeader(uri));

        await _gate.WaitAsync(ct);
        try
        {
            var wait = MinSpacing - Stopwatch.GetElapsedTime(_lastRequest);
            if (_lastRequest != 0 && wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            _lastRequest = Stopwatch.GetTimestamp();
            using var response = await _http.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }
}
