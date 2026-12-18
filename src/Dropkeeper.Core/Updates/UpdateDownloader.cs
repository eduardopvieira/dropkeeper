using System.Security.Cryptography;

namespace Dropkeeper.Core.Updates;

/// <summary>Downloads an update and keeps it only when it matches the release's SHA256SUMS.txt.</summary>
public static class UpdateDownloader
{
    /// <summary>Writes the asset to <paramref name="target"/>. Throws <see cref="InvalidDataException"/> on a hash problem.</summary>
    public static async Task DownloadAsync(HttpClient http, AvailableUpdate update, string target, CancellationToken ct)
    {
        if (update.AssetUrl is null || update.AssetName is null || update.SumsUrl is null)
            throw new InvalidOperationException("This release has no file for this install.");

        var sums = await http.GetStringAsync(update.SumsUrl, ct).ConfigureAwait(false);
        var expected = ExpectedHash(sums, update.AssetName)
            ?? throw new InvalidDataException($"{update.AssetName} is missing from SHA256SUMS.txt.");

        var partial = target + ".part";
        try
        {
            using (var response = await http.GetAsync(update.AssetUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var file = File.Create(partial);
                await source.CopyToAsync(file, ct).ConfigureAwait(false);
            }

            byte[] actual;
            await using (var file = File.OpenRead(partial))
                actual = await SHA256.HashDataAsync(file, ct).ConfigureAwait(false);
            if (!Convert.ToHexStringLower(actual).Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"{update.AssetName} does not match SHA256SUMS.txt.");

            File.Move(partial, target, overwrite: true);
        }
        finally
        {
            File.Delete(partial);
        }
    }

    /// <summary>The hash on the "hash  name" line for <paramref name="name"/> (sha256sum's format).</summary>
    internal static string? ExpectedHash(string sums, string name)
    {
        foreach (var line in sums.Split('\n'))
        {
            var parts = line.Trim().Split(' ', 2, StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && parts[1].TrimStart('*') == name && parts[0].Length == 64) return parts[0];
        }
        return null;
    }
}
