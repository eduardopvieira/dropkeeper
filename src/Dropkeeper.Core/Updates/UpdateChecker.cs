using System.Net.Http.Headers;
using System.Text.Json;

namespace Dropkeeper.Core.Updates;

/// <param name="AssetName">The file this install would update itself with; null when there is none (portable copy).</param>
public sealed record AvailableUpdate(Version Version, string PageUrl, string? AssetName, Uri? AssetUrl, Uri? SumsUrl);

/// <summary>
/// Asks GitHub for the latest release. Anything unexpected (offline, private repository, rate limit, odd JSON)
/// means "no update": the check runs again later and must never bother the user with errors.
/// </summary>
public sealed class UpdateChecker(HttpClient http, string repository)
{
    public const string DefaultRepository = "eduardopvieira/dropkeeper";

    /// <param name="assetFor">From a version ("0.2.0"), the release file this install updates with, or null.</param>
    public async Task<AvailableUpdate?> CheckAsync(Version current, Func<string, string?> assetFor, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repository}/releases/latest");
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Dropkeeper", current.ToString(3)));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        try
        {
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            return Read(json.RootElement, current, assetFor);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) // HttpClient timeout
        {
            return null;
        }
    }

    private static AvailableUpdate? Read(JsonElement root, Version current, Func<string, string?> assetFor)
    {
        if (!root.TryGetProperty("tag_name", out var tag) || ParseVersion(tag.GetString()) is not { } latest) return null;
        if (latest <= current) return null;

        var page = root.TryGetProperty("html_url", out var html) ? html.GetString() : null;
        var assets = new Dictionary<string, Uri>(StringComparer.Ordinal);
        if (root.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in list.EnumerateArray())
            {
                if (a.TryGetProperty("name", out var n) && a.TryGetProperty("browser_download_url", out var u)
                    && n.GetString() is { } name && Uri.TryCreate(u.GetString(), UriKind.Absolute, out var uri)
                    && uri.Scheme == Uri.UriSchemeHttps)
                    assets[name] = uri;
            }
        }

        var assetName = assetFor(latest.ToString(3));
        var assetUrl = assetName is not null && assets.TryGetValue(assetName, out var found) ? found : null;
        assets.TryGetValue("SHA256SUMS.txt", out var sums);
        return new AvailableUpdate(latest, page ?? $"https://github.com/{DefaultRepository}/releases/latest",
            assetUrl is null ? null : assetName, assetUrl, sums);
    }

    /// <summary>"v1.2.3", "1.2", "1.2.3-dev" or "1.2.3+commit" as a three-part version; null otherwise.</summary>
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var core = text.Trim().TrimStart('v', 'V').Split('-', '+')[0];
        if (!Version.TryParse(core, out var v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
    }
}
