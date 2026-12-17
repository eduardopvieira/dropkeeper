using System.Collections.Concurrent;

namespace Dropkeeper.App.Services;

/// <summary>
/// Game covers (the app's <c>header.jpg</c>) cached on disk. Only <c>cdn.akamai.steamstatic.com</c> is ever
/// asked, redirects are not followed, and each app is downloaded at most once per run, even when many
/// callers ask at the same time. Never throws: any failure yields null and the UI shows a placeholder.
/// </summary>
public sealed class CoverCache : IDisposable
{
    private const string Host = "cdn.akamai.steamstatic.com";

    private readonly string _dir;
    private readonly HttpClient _http;
    private readonly ConcurrentDictionary<uint, Lazy<Task<string?>>> _pending = new();

    public CoverCache(string dir, HttpMessageHandler? handler = null)
    {
        _dir = dir;
        _http = handler is null
            ? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })
            : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = TimeSpan.FromSeconds(30);
        DeleteStaleTempFiles();
    }

    /// <summary>The local path of the cover, or null when it could not be downloaded.</summary>
    public Task<string?> GetPathAsync(uint appId)
    {
        var path = PathFor(appId);
        if (File.Exists(path)) return Task.FromResult<string?>(path);
        return _pending.GetOrAdd(appId, id => new Lazy<Task<string?>>(() => DownloadAsync(id))).Value;
    }

    public void Dispose() => _http.Dispose();

    /// <summary>A download cut short by exiting the app leaves its temp file; the next run removes it.</summary>
    private void DeleteStaleTempFiles()
    {
        try
        {
            foreach (var tmp in Directory.EnumerateFiles(_dir, "*.tmp"))
            {
                try { File.Delete(tmp); }
                catch (Exception) { }
            }
        }
        catch (Exception) { } // no folder yet, or unreadable: nothing to clean
    }

    private string PathFor(uint appId) => Path.Combine(_dir, $"{appId}.jpg");

    private async Task<string?> DownloadAsync(uint appId)
    {
        var path = PathFor(appId);
        var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using var response = await _http.GetAsync(new Uri($"https://{Host}/steam/apps/{appId}/header.jpg"),
                HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;

            Directory.CreateDirectory(_dir);
            await using (var file = File.Create(tmp))
                await response.Content.CopyToAsync(file).ConfigureAwait(false);
            File.Move(tmp, path, overwrite: true);
            return path;
        }
        catch (Exception)
        {
            try { File.Delete(tmp); }
            catch (Exception) { }
            return null;
        }
    }
}
