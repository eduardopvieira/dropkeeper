using Dropkeeper.Core.Steam;
using Xunit;

namespace Dropkeeper.Tests.Steam;

public class SteamWebCookiesTests
{
    [Fact]
    public void Cookies_ContainSteamLoginSecureAndSessionId()
    {
        var cookies = SteamWebCookies.Build(76561198000000000UL, "eyJaccess.token.sig")
            .GetCookies(new Uri("https://steamcommunity.com/profiles/76561198000000000/badges/"));

        Assert.Equal("76561198000000000%7C%7CeyJaccess.token.sig", cookies["steamLoginSecure"]?.Value);
        var sessionId = cookies["sessionid"]?.Value;
        Assert.NotNull(sessionId);
        Assert.Matches("^[0-9a-f]{24}$", sessionId);
        Assert.NotEqual(sessionId, SteamWebCookies.Build(1, "x").GetCookies(new Uri("https://steamcommunity.com/"))["sessionid"]?.Value);
    }
}
