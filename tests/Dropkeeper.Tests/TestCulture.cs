using System.Globalization;
using System.Runtime.CompilerServices;
using Dropkeeper.App.Services;

namespace Dropkeeper.Tests;

internal static class TestCulture
{
    /// <summary>Tests expect the default (English) texts, whatever the language of the machine running them.</summary>
    [ModuleInitializer]
    internal static void UseEnglish() => Localization.Apply(Localization.English);
}
