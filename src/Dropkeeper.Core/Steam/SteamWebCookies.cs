using System.Net;
using System.Security.Cryptography;

namespace Dropkeeper.Core.Steam;

/// <summary>Builds the steamcommunity.com web session cookies. In memory only; never persisted.</summary>
public static class SteamWebCookies
{
    private const string Domain = "steamcommunity.com";

    public static CookieContainer Build(ulong steamId, string accessToken)
    {
        var container = new CookieContainer();
        container.Add(new Cookie("steamLoginSecure", $"{steamId}%7C%7C{accessToken}", "/", Domain) { Secure = true, HttpOnly = true });
        container.Add(new Cookie("sessionid", RandomNumberGenerator.GetHexString(24, lowercase: true), "/", Domain) { Secure = true });
        return container;
    }
}
