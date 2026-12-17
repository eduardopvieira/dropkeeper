using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;

namespace Dropkeeper.App.Converters;

/// <summary>
/// Looks up a theme brush by the key a view model exposes (for example "Accent"). The converter parameter
/// is appended to the key, so "Soft" gives the pill background that pairs with the state color.
/// </summary>
public sealed class ThemeBrushConverter : IValueConverter
{
    public static readonly ThemeBrushConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string key && Application.Current is { } app
        && app.TryGetResource(key + parameter, app.ActualThemeVariant, out var brush)
            ? brush
            : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
