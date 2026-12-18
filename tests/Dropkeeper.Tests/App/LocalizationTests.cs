using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using Dropkeeper.App.Resources;
using Dropkeeper.App.Services;
using Xunit;

namespace Dropkeeper.Tests.App;

public partial class LocalizationTests
{
    private static Dictionary<string, string> Texts(CultureInfo culture) =>
        Strings.ResourceManager.GetResourceSet(culture, createIfNotExists: true, tryParents: false)!
            .Cast<DictionaryEntry>()
            .ToDictionary(e => (string)e.Key, e => (string)e.Value!);

    [GeneratedRegex(@"\{\d+(:[^}]*)?\}")]
    private static partial Regex Placeholder();

    private static string[] Placeholders(string text) =>
        Placeholder().Matches(text).Select(m => m.Value).Order().ToArray();

    [Fact]
    public void Portuguese_TranslatesEveryText_WithTheSamePlaceholders()
    {
        var english = Texts(CultureInfo.InvariantCulture);
        var portuguese = Texts(CultureInfo.GetCultureInfo(Localization.Portuguese));

        Assert.Equal(english.Keys.Order(), portuguese.Keys.Order());
        Assert.All(english, e => Assert.Equal(Placeholders(e.Value), Placeholders(portuguese[e.Key])));
    }

    [Fact]
    public void Portuguese_IsServedForPtBr_EnglishOtherwise()
    {
        Assert.Equal("Pausar", Strings.ResourceManager.GetString(nameof(Strings.TrayPause), CultureInfo.GetCultureInfo("pt-BR")));
        Assert.Equal("Pause", Strings.ResourceManager.GetString(nameof(Strings.TrayPause), CultureInfo.GetCultureInfo("en")));
        Assert.Equal("Pause", Strings.ResourceManager.GetString(nameof(Strings.TrayPause), CultureInfo.GetCultureInfo("de-DE")));
    }

    [Theory]
    [InlineData("pt-BR", "pt-BR")]
    [InlineData("PT-br", "pt-BR")]
    [InlineData("en", "en")]
    [InlineData(null, "en")]
    [InlineData("", "en")]
    [InlineData("fr", "en")]
    public void Normalize_UnknownMeansEnglish(string? code, string expected) =>
        Assert.Equal(expected, Localization.Normalize(code));
}
