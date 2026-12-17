using Dropkeeper.Core.Badges;
using Xunit;

namespace Dropkeeper.Tests.Badges;

public class BadgeParserTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Badges", "Fixtures", name));

    [Fact]
    public void ParsesNameAppIdCardsHours()
    {
        var games = BadgeParser.ParseBadgesPage(Fixture("badges_page1.html"));
        var dota = Assert.Single(games, g => g.AppId == 570);
        Assert.Equal("Dota 2", dota.Name);
        Assert.Equal(1, dota.CardsRemaining);
        Assert.Equal(0.4, dota.HoursPlayed);
        Assert.Equal("Counter-Strike & Co", games.Single(g => g.AppId == 730).Name);
    }

    [Fact]
    public void HoursWithThousandsSeparator_Parsed()
    {
        var tf2 = BadgeParser.ParseBadgesPage(Fixture("badges_page1.html")).Single(g => g.AppId == 440);
        Assert.Equal(1234.5, tf2.HoursPlayed);
        Assert.Equal(3, tf2.CardsRemaining);
    }

    [Fact]
    public void NoCardDropsRemaining_IsZero()
    {
        var games = BadgeParser.ParseBadgesPage(Fixture("badges_no_drops.html"));
        var game = Assert.Single(games);
        Assert.Equal(0, game.CardsRemaining);
        Assert.Equal(3.5, game.HoursPlayed);
    }

    [Fact]
    public void FoilAndSpecialBadges_Skipped()
    {
        var games = BadgeParser.ParseBadgesPage(Fixture("badges_page1.html"));
        Assert.Equal([440u, 730u, 570u], games.Select(g => g.AppId).ToArray());
    }

    [Fact]
    public void MissingPlaytime_IsZeroHours()
    {
        var games = BadgeParser.ParseBadgesPage(Fixture("badges_page2.html"));
        Assert.Equal(0, games.Single(g => g.AppId == 620).HoursPlayed);
        Assert.Equal(7.5, games.Single(g => g.AppId == 400).HoursPlayed);
    }

    [Fact]
    public void PageCount_FromPagelinks() =>
        Assert.Equal(3, BadgeParser.ParsePageCount(Fixture("badges_page1.html")));

    [Fact]
    public void PageCount_NoPagelinks_IsOne() =>
        Assert.Equal(1, BadgeParser.ParsePageCount(Fixture("badges_page2.html")));

    [Fact]
    public void GameCardsPage_ReturnsUpdatedState()
    {
        var state = BadgeParser.ParseGameCardsPage(Fixture("gamecards_single.html"), 220, "Half-Life 2");
        Assert.NotNull(state);
        Assert.Equal(220u, state.AppId);
        Assert.Equal("Half-Life 2", state.Name);
        Assert.Equal(5, state.CardsRemaining);
        Assert.Equal(9.9, state.HoursPlayed);
    }

    [Fact]
    public void GameCardsPage_NoCardDropsRemaining_IsZero()
    {
        var state = BadgeParser.ParseGameCardsPage(Fixture("gamecards_no_drops.html"), 220, "Half-Life 2");
        Assert.NotNull(state);
        Assert.Equal(0, state.CardsRemaining);
        Assert.Equal(1204.3, state.HoursPlayed);
    }

    [Fact]
    public void GameCardsPage_WithoutFallbackName_UsesPageTitle()
    {
        var state = BadgeParser.ParseGameCardsPage(Fixture("gamecards_single.html"), 220, "");
        Assert.Equal("Half-Life 2", state?.Name);
    }

    [Fact]
    public void GameCardsPage_NotAGameCardsPage_IsNull()
    {
        Assert.Null(BadgeParser.ParseGameCardsPage("<html></html>", 220, "Fallback"));
        // A badges-list row is not the game's card page: unknown, never "0 cards".
        Assert.Null(BadgeParser.ParseGameCardsPage(Fixture("badges_page1.html"), 440, "Fallback"));
    }

    [Fact]
    public void GameCardsPage_WithoutDropsLine_IsNull()
    {
        var html = Fixture("gamecards_single.html").Replace("progress_info_bold", "something_else");
        Assert.Null(BadgeParser.ParseGameCardsPage(html, 220, "Half-Life 2"));
    }

    [Fact]
    public void LoginPage_NotLoggedIn()
    {
        Assert.False(BadgeParser.LooksLoggedIn(Fixture("login.html")));
        Assert.True(BadgeParser.LooksLoggedIn(Fixture("badges_page1.html")));
    }

    [Fact]
    public void LoginPage_WithUnencodedGotoProfilePath_NotLoggedIn() =>
        Assert.False(BadgeParser.LooksLoggedIn(Fixture("login_goto.html")));
}
