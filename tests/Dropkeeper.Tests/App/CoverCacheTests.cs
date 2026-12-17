using System.Net;
using Dropkeeper.App.Services;
using Xunit;

namespace Dropkeeper.Tests.App;

public sealed class CoverCacheTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dropkeeper-covers").FullName;

    public void Dispose() => TempDir.Delete(_dir);

    [Fact]
    public async Task CoverCache_DownloadsOnce_ReturnsNullOnFailure()
    {
        var ct = TestContext.Current.CancellationToken;
        var ok = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([0xFF, 0xD8, 0xFF]) })
        {
            Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        using (var cache = new CoverCache(_dir, ok))
        {
            // Concurrent callers share one download.
            var first = cache.GetPathAsync(570);
            var second = cache.GetPathAsync(570);
            ok.Gate.SetResult();
            var paths = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10), ct);

            var expected = Path.Combine(_dir, "570.jpg");
            Assert.Equal([expected, expected], paths);
            Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF }, await File.ReadAllBytesAsync(expected, ct));
            Assert.Equal(expected, await cache.GetPathAsync(570));
            Assert.Equal([new Uri("https://cdn.akamai.steamstatic.com/steam/apps/570/header.jpg")], ok.Requests);
            Assert.Equal(["570.jpg"], Directory.GetFiles(_dir).Select(Path.GetFileName)); // no temp file left
        }

        // A file already on disk is served without the network, even by a new cache, which also removes a
        // temp file left by a download cut short (the app exited mid-download).
        await File.WriteAllBytesAsync(Path.Combine(_dir, "620.jpg.0123.tmp"), [1], ct);
        var none = new StubHandler(_ => throw new InvalidOperationException("no request expected"));
        using (var cache = new CoverCache(_dir, none))
            Assert.Equal(Path.Combine(_dir, "570.jpg"), await cache.GetPathAsync(570));
        Assert.Empty(none.Requests);

        // Failures (HTTP error, network error) yield null and never throw; a failed app is not retried.
        var notFound = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var broken = new StubHandler(_ => throw new HttpRequestException("offline"));
        using (var cache = new CoverCache(_dir, notFound))
        {
            Assert.Null(await cache.GetPathAsync(10));
            Assert.Null(await cache.GetPathAsync(10));
            Assert.Single(notFound.Requests);
        }
        using (var cache = new CoverCache(_dir, broken))
            Assert.Null(await cache.GetPathAsync(20));
        Assert.Equal(["570.jpg"], Directory.GetFiles(_dir).Select(Path.GetFileName));
    }
}
