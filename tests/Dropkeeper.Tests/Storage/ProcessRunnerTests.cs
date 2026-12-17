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
            new ProcessRunner().RunAsync("dropkeeper-no-such-binary", [], null));
    }

    [Fact]
    public async Task ProcessRunner_StdinRoundTrip()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix-only");
        var (exit, stdout, _) = await new ProcessRunner().RunAsync("cat", [], "hello secret");
        Assert.Equal(0, exit);
        Assert.Equal("hello secret", stdout);
    }

    [Fact]
    public async Task ProcessRunner_ReturnsExitCodeAndStderr()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix-only");
        var (exit, stdout, stderr) = await new ProcessRunner().RunAsync("sh", ["-c", "echo err 1>&2; exit 3"], null);
        Assert.Equal(3, exit);
        Assert.Equal("", stdout);
        Assert.Equal("err", stderr.Trim());
    }
}
