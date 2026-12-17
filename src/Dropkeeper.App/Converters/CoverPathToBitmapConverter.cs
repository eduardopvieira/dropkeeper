using System.Collections.Concurrent;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;

namespace Dropkeeper.App.Converters;

/// <summary>
/// Turns a cached cover path into a small <see cref="Bitmap"/>. Each file is decoded once, at thumbnail
/// size, and kept for the rest of the run (a few KB each). Null or an unreadable file gives null, so the
/// view's placeholder shows.
/// </summary>
public sealed class CoverPathToBitmapConverter : IValueConverter
{
    public static readonly CoverPathToBitmapConverter Instance = new();

    /// <summary>Twice the 72 px thumbnail, for high-DPI screens.</summary>
    private const int DecodeWidth = 144;

    private readonly ConcurrentDictionary<string, Bitmap?> _cache = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string { Length: > 0 } path ? _cache.GetOrAdd(path, Load) : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static Bitmap? Load(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Bitmap.DecodeToWidth(stream, DecodeWidth);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
