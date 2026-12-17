using System.Globalization;
using System.Text.RegularExpressions;
using Dropkeeper.Core.Farming;
using HtmlAgilityPack;

namespace Dropkeeper.Core.Badges;

/// <summary>Parses Steam badge pages (English locale, l=english). Pure: no I/O.</summary>
public static partial class BadgeParser
{
    private static readonly HashSet<uint> SkippedAppIds = [368020, 335590];

    [GeneratedRegex(@"gamecards/(\d+)/")]
    private static partial Regex AppIdRegex();

    [GeneratedRegex(@"[\d,]*\.?\d+")]
    private static partial Regex HoursRegex();

    [GeneratedRegex(@"\d+")]
    private static partial Regex IntegerRegex();

    [GeneratedRegex(@"[?&]p=(\d+)")]
    private static partial Regex PageRegex();

    [GeneratedRegex(@"g_steamID\s*=\s*""7656\d+""")]
    private static partial Regex SteamIdRegex();

    public static IReadOnlyList<GameState> ParseBadgesPage(string html)
    {
        var games = new List<GameState>();
        foreach (var row in BadgeRows(Load(html)))
        {
            var game = ParseRow(row);
            if (game is not null) games.Add(game);
        }
        return games;
    }

    public static int ParsePageCount(string html)
    {
        var max = 1;
        var links = Load(html).DocumentNode.SelectNodes("//a[contains(concat(' ', normalize-space(@class), ' '), ' pagelink ')]");
        if (links is null) return max;
        foreach (var link in links)
        {
            var m = PageRegex().Match(link.GetAttributeValue("href", ""));
            if (m.Success && int.TryParse(m.Groups[1].Value, out var p) && p > max) max = p;
        }
        return max;
    }

    /// <summary>
    /// Parses a game's own card page (<c>/gamecards/{appid}/</c>): one <c>badge_gamecard_page</c>, not a
    /// badges-list row. Null means "unknown" (not that page, or no readable drops line): the caller must
    /// not read it as zero cards. The name comes from <paramref name="fallbackName"/> (the badges list),
    /// or from the page title when that is empty.
    /// </summary>
    public static GameState? ParseGameCardsPage(string html, uint appId, string fallbackName)
    {
        var page = Load(html).DocumentNode.SelectSingleNode(
            "//div[contains(concat(' ', normalize-space(@class), ' '), ' badge_gamecard_page ')]");
        if (page is null) return null;
        var drops = ByClass(page, "div", "badge_title_stats_drops");
        if (drops is null || ParseDrops(ByClass(drops, "span", "progress_info_bold")) is not int cards) return null;
        var name = string.IsNullOrWhiteSpace(fallbackName) ? GameCardsTitle(page) : fallbackName;
        return new GameState(appId, name, cards, ParseHours(page));
    }

    public static bool LooksLoggedIn(string html)
    {
        var doc = Load(html);
        var links = doc.DocumentNode.SelectNodes("//*[@id='global_actions']//a[@href]");
        if (links is not null && links.Any(a => IsProfileLink(a.GetAttributeValue("href", ""))))
            return true;
        return SteamIdRegex().IsMatch(html);
    }

    private static bool IsProfileLink(string href)
    {
        if (!Uri.TryCreate(HtmlEntity.DeEntitize(href), UriKind.RelativeOrAbsolute, out var uri)) return false;
        // Only the path counts; a login link may echo /id/... in its query string.
        var path = uri.IsAbsoluteUri ? uri.AbsolutePath : href.Split('?', '#')[0];
        if (path.StartsWith("/login", StringComparison.OrdinalIgnoreCase)) return false;
        return path.StartsWith("/id/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/profiles/", StringComparison.OrdinalIgnoreCase);
    }

    private static HtmlDocument Load(string html)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        return doc;
    }

    private static IEnumerable<HtmlNode> BadgeRows(HtmlDocument doc) =>
        doc.DocumentNode.SelectNodes("//div[contains(concat(' ', normalize-space(@class), ' '), ' badge_row ') and contains(concat(' ', normalize-space(@class), ' '), ' is_link ')]")
        ?? Enumerable.Empty<HtmlNode>();

    private static HtmlNode? ByClass(HtmlNode row, string tag, string cls) =>
        row.SelectSingleNode($".//{tag}[contains(concat(' ', normalize-space(@class), ' '), ' {cls} ')]");

    private static GameState? ParseRow(HtmlNode row)
    {
        var href = ByClass(row, "a", "badge_row_overlay")?.GetAttributeValue("href", "") ?? "";
        var m = AppIdRegex().Match(href);
        if (!m.Success || !uint.TryParse(m.Groups[1].Value, out var appId)) return null;
        if (href.Contains("border=1", StringComparison.Ordinal) || SkippedAppIds.Contains(appId)) return null;
        return new GameState(appId, ParseName(row), ParseCards(row), ParseHours(row));
    }

    private static string ParseName(HtmlNode row)
    {
        var title = ByClass(row, "div", "badge_title");
        var text = title?.ChildNodes.FirstOrDefault(n => n.NodeType == HtmlNodeType.Text && !string.IsNullOrWhiteSpace(HtmlEntity.DeEntitize(n.InnerText)));
        return text is null ? "" : HtmlEntity.DeEntitize(text.InnerText).Trim();
    }

    private static double ParseHours(HtmlNode row)
    {
        var node = ByClass(row, "div", "badge_title_stats_playtime");
        if (node is null) return 0;
        var m = HoursRegex().Match(HtmlEntity.DeEntitize(node.InnerText));
        return m.Success && double.TryParse(m.Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var h) ? h : 0;
    }

    private static int ParseCards(HtmlNode row) => ParseDrops(ByClass(row, "span", "progress_info_bold")) ?? 0;

    /// <summary>"5 card drops remaining" → 5, "No card drops remaining" → 0, anything else → null.</summary>
    private static int? ParseDrops(HtmlNode? node)
    {
        if (node is null) return null;
        var text = HtmlEntity.DeEntitize(node.InnerText);
        var m = IntegerRegex().Match(text);
        if (m.Success) return int.TryParse(m.Value, out var n) ? n : null;
        return text.Contains("no card drops", StringComparison.OrdinalIgnoreCase) ? 0 : null;
    }

    /// <summary>The card page's title reads "Game Name Badge".</summary>
    private static string GameCardsTitle(HtmlNode page)
    {
        var title = ParseName(page);
        return title.EndsWith(" Badge", StringComparison.Ordinal) ? title[..^" Badge".Length].TrimEnd() : title;
    }
}
