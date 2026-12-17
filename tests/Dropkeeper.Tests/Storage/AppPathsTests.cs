using System.Runtime.Versioning;
using Dropkeeper.Core.Storage;
using Xunit;

namespace Dropkeeper.Tests.Storage;

public class AppPathsTests
{
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void PrivateDirectory_OnUnix_IsOwnerOnly()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix modes only");
        var root = Directory.CreateTempSubdirectory("dropkeeper-paths").FullName;
        try
        {
            var fresh = Path.Combine(root, "fresh");
            var loose = Directory.CreateDirectory(Path.Combine(root, "loose")).FullName;
            File.SetUnixFileMode(loose, (UnixFileMode)0b111_101_101); // 0755

            AppPaths.EnsurePrivateDirectory(fresh);
            AppPaths.EnsurePrivateDirectory(loose);

            const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            Assert.Equal(ownerOnly, File.GetUnixFileMode(fresh));
            Assert.Equal(ownerOnly, File.GetUnixFileMode(loose));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
