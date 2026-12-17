using Dropkeeper.Core.Storage;
using Xunit;

namespace Dropkeeper.Tests.Storage;

public class ProcessRunnerTests
{
    [Fact]
    public async Task ProcessRunner_MissingBinary_Throws()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix-only");
        await Assert.ThrowsAnyAsync<Exception>(() =>
            new ProcessRunner().RunAsync("dropkeeper-no-such-binary", [], null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ProcessRunner_StdinRoundTrip()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix-only");
        var (exit, stdout, _) = await new ProcessRunner().RunAsync("cat", [], "hello secret", TestContext.Current.CancellationToken);
        Assert.Equal(0, exit);
        Assert.Equal("hello secret", stdout);
    }

    [Fact]
    public async Task ProcessRunner_ReturnsExitCodeAndStderr()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix-only");
        var (exit, stdout, stderr) = await new ProcessRunner().RunAsync("sh", ["-c", "echo err 1>&2; exit 3"], null, TestContext.Current.CancellationToken);
        Assert.Equal(3, exit);
        Assert.Equal("", stdout);
        Assert.Equal("err", stderr.Trim());
    }

    [Fact]
    public async Task ProcessRunner_Cancelled_KillsTheProcess()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix-only");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromMilliseconds(200));
        var started = System.Diagnostics.Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ProcessRunner().RunAsync("sleep", ["30"], null, cts.Token));

        Assert.True(started.Elapsed < TimeSpan.FromSeconds(10));
    }
}
