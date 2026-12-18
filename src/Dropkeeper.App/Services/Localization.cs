using System.Globalization;
using Dropkeeper.App.Resources;
using Dropkeeper.Core.Farming;

namespace Dropkeeper.App.Services;

/// <summary>
/// The UI language. English is the default (Strings.resx); Brazilian Portuguese comes from Strings.pt-BR.resx.
/// Applied once at startup, before any window exists: the views read their texts when they load.
/// </summary>
public static class Localization
{
    public const string English = "en";
    public const string Portuguese = "pt-BR";

    /// <summary>The choices in the settings window, in this order, each named in its own language.</summary>
    public static readonly IReadOnlyList<(string Code, string Name)> Languages =
        [(English, "English"), (Portuguese, "Português (Brasil)")];

    /// <summary>A supported code, or English for anything else (missing, misspelled, from a newer version).</summary>
    public static string Normalize(string? code) =>
        string.Equals(code, Portuguese, StringComparison.OrdinalIgnoreCase) ? Portuguese : English;

    public static void Apply(string? code)
    {
        var culture = CultureInfo.GetCultureInfo(Normalize(code));
        Strings.Culture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }

    public static string Describe(FarmerError error) => error switch
    {
        FarmerError.SessionReplaced => Strings.ErrorSessionReplaced,
        _ => error.ToString(),
    };
}
