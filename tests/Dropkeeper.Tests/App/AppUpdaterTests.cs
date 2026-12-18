using Dropkeeper.App.Services;
using Xunit;

namespace Dropkeeper.Tests.App;

public sealed class AppUpdaterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dropkeeper-kind").FullName;

    public void Dispose() => TempDir.Delete(_dir);

    [Fact]
    public void Windows_WithTheUninstallerBeside_IsTheInstaller()
    {
        Assert.Equal(InstallKind.Manual, AppUpdater.DetectKind(true, Path.Combine(_dir, "Dropkeeper.exe"), _dir, "/unused"));
        File.WriteAllText(Path.Combine(_dir, "unins000.exe"), "");
        Assert.Equal(InstallKind.WindowsInstaller, AppUpdater.DetectKind(true, Path.Combine(_dir, "Dropkeeper.exe"), _dir, "/unused"));
    }

    [Fact]
    public void Linux_OnlyTheScriptsPathIsTheScriptInstall()
    {
        var share = Path.Combine(_dir, "share");
        var scripted = Path.Combine(share, "dropkeeper", "dropkeeper");
        Assert.Equal(InstallKind.LinuxScript, AppUpdater.DetectKind(false, scripted, _dir, share));
        Assert.Equal(InstallKind.Manual, AppUpdater.DetectKind(false, Path.Combine(_dir, "Dropkeeper-0.1.0-linux-x64"), _dir, share));
        Assert.Equal(InstallKind.Manual, AppUpdater.DetectKind(false, null, _dir, share));
    }

    [Fact]
    public void Asset_MatchesTheReleaseFileNames()
    {
        Assert.Equal("Dropkeeper-0.2.0-setup-win-x64.exe", AppUpdater.AssetFor(InstallKind.WindowsInstaller, "0.2.0"));
        Assert.Equal("Dropkeeper-0.2.0-linux-x64", AppUpdater.AssetFor(InstallKind.LinuxScript, "0.2.0"));
        Assert.Null(AppUpdater.AssetFor(InstallKind.Manual, "0.2.0"));
    }

    [Fact]
    public void LocalBuild_NeverChecks() => Assert.Null(AppUpdater.CurrentVersion); // 0.0.0-dev
}
