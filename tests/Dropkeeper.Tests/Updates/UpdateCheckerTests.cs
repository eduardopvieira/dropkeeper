using System.Net;
using System.Security.Cryptography;
using System.Text;
using Dropkeeper.Core.Updates;
using Dropkeeper.Tests.App;
using Xunit;

namespace Dropkeeper.Tests.Updates;

public sealed class UpdateCheckerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dropkeeper-update").FullName;

    public void Dispose() => TempDir.Delete(_dir);

    private const string Latest = """
        {
          "tag_name": "v0.2.0",
          "html_url": "https://github.com/o/r/releases/tag/v0.2.0",
          "assets": [
            { "name": "Dropkeeper-0.2.0-setup-win-x64.exe", "browser_download_url": "https://github.com/o/r/releases/download/v0.2.0/Dropkeeper-0.2.0-setup-win-x64.exe" },
            { "name": "Dropkeeper-0.2.0-linux-x64", "browser_download_url": "https://github.com/o/r/releases/download/v0.2.0/Dropkeeper-0.2.0-linux-x64" },
            { "name": "SHA256SUMS.txt", "browser_download_url": "https://github.com/o/r/releases/download/v0.2.0/SHA256SUMS.txt" }
          ]
        }
        """;

    private static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static UpdateChecker Checker(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        new(new HttpClient(new StubHandler(respond)), "o/r");

    private static string? Linux(string version) => $"Dropkeeper-{version}-linux-x64";

    [Fact]
    public async Task NewerRelease_ReturnsItWithTheAssetForThisInstall()
    {
        HttpRequestMessage? seen = null;
        var update = await Checker(r => { seen = r; return Json(Latest); })
            .CheckAsync(new Version(0, 1, 1), Linux, TestContext.Current.CancellationToken);

        Assert.Equal("https://api.github.com/repos/o/r/releases/latest", seen!.RequestUri!.ToString());
        Assert.Contains(seen.Headers.UserAgent, p => p.Product?.Name == "Dropkeeper");
        Assert.NotNull(update);
        Assert.Equal(new Version(0, 2, 0), update.Version);
        Assert.Equal("Dropkeeper-0.2.0-linux-x64", update.AssetName);
        Assert.EndsWith("/Dropkeeper-0.2.0-linux-x64", update.AssetUrl!.ToString());
        Assert.EndsWith("/SHA256SUMS.txt", update.SumsUrl!.ToString());
        Assert.Equal("https://github.com/o/r/releases/tag/v0.2.0", update.PageUrl);
    }

    [Theory]
    [InlineData(0, 2, 0)]
    [InlineData(0, 3, 0)]
    public async Task SameOrOlderRelease_ReturnsNull(int major, int minor, int build) =>
        Assert.Null(await Checker(_ => Json(Latest)).CheckAsync(new Version(major, minor, build), Linux, TestContext.Current.CancellationToken));

    [Fact]
    public async Task NoAssetForThisInstall_StillReportsTheReleasePage()
    {
        var update = await Checker(_ => Json(Latest)).CheckAsync(new Version(0, 1, 0), _ => null, TestContext.Current.CancellationToken);

        Assert.NotNull(update);
        Assert.Null(update.AssetUrl);
        Assert.Equal("https://github.com/o/r/releases/tag/v0.2.0", update.PageUrl);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "{}")] // private repository or no release yet
    [InlineData(HttpStatusCode.OK, "not json")]
    [InlineData(HttpStatusCode.OK, """{ "tag_name": "nightly" }""")]
    public async Task UnusableAnswer_ReturnsNull(HttpStatusCode code, string body) =>
        Assert.Null(await Checker(_ => Json(body, code)).CheckAsync(new Version(0, 1, 0), Linux, TestContext.Current.CancellationToken));

    [Theory]
    [InlineData("v1.2.3", 1, 2, 3)]
    [InlineData("1.2", 1, 2, 0)]
    [InlineData("0.1.1-dev", 0, 1, 1)]
    [InlineData("0.1.1+abc123", 0, 1, 1)]
    public void ParseVersion_ReadsTagsAndInformationalVersions(string text, int major, int minor, int build) =>
        Assert.Equal(new Version(major, minor, build), UpdateChecker.ParseVersion(text));

    [Fact]
    public async Task Download_MatchingHash_WritesTheFile()
    {
        var payload = Encoding.UTF8.GetBytes("new build");
        var sums = $"{Convert.ToHexStringLower(SHA256.HashData(payload))}  Dropkeeper-0.2.0-linux-x64\n0000  other\n";
        var update = await Checker(_ => Json(Latest)).CheckAsync(new Version(0, 1, 0), Linux, TestContext.Current.CancellationToken);
        var target = Path.Combine(_dir, "dropkeeper.new");

        await UpdateDownloader.DownloadAsync(new HttpClient(new StubHandler(r =>
            r.RequestUri!.AbsolutePath.EndsWith("SHA256SUMS.txt")
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(sums) }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) })),
            update!, target, TestContext.Current.CancellationToken);

        Assert.Equal(payload, await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000  Dropkeeper-0.2.0-linux-x64\n")]
    [InlineData("abcd  some-other-file\n")]
    public async Task Download_WrongOrMissingHash_ThrowsAndLeavesNothing(string sums)
    {
        var update = await Checker(_ => Json(Latest)).CheckAsync(new Version(0, 1, 0), Linux, TestContext.Current.CancellationToken);
        var target = Path.Combine(_dir, "dropkeeper.new");

        await Assert.ThrowsAsync<InvalidDataException>(() => UpdateDownloader.DownloadAsync(new HttpClient(new StubHandler(r =>
            r.RequestUri!.AbsolutePath.EndsWith("SHA256SUMS.txt")
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(sums) }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) })),
            update!, target, TestContext.Current.CancellationToken));

        Assert.Empty(Directory.GetFiles(_dir));
    }
}
