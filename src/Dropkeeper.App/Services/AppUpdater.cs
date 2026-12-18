using System.Diagnostics;
using System.Reflection;
using Dropkeeper.Core.Updates;
using Microsoft.Extensions.Logging;

namespace Dropkeeper.App.Services;

/// <summary>How this copy got here, which decides how it updates.</summary>
public enum InstallKind
{
    /// <summary>The Windows installer: run the new installer silently; it restarts the app.</summary>
    WindowsInstaller,
    /// <summary>install.sh on Linux: swap the binary in place and start it again.</summary>
    LinuxScript,
    /// <summary>A portable or hand-placed copy: only open the release page.</summary>
    Manual,
}

/// <summary>Checks GitHub for a newer release and installs it the way this copy was installed.</summary>
public sealed class AppUpdater(ILogger log) : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(10) };

    /// <summary>This build's version; null for local builds (0.0.0-dev), which never look for updates.</summary>
    public static Version? CurrentVersion { get; } = ReadVersion();

    public InstallKind Kind { get; } = DetectKind(
        OperatingSystem.IsWindows(), Environment.ProcessPath, AppContext.BaseDirectory, LinuxDataHome());

    private static Version? ReadVersion()
    {
        var text = typeof(AppUpdater).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return text is null || text.Contains("-dev", StringComparison.Ordinal) ? null : UpdateChecker.ParseVersion(text);
    }

    private static string LinuxDataHome()
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        return !string.IsNullOrWhiteSpace(xdg) && Path.IsPathRooted(xdg)
            ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
    }

    /// <summary>
    /// The installer leaves its uninstaller (unins000.exe) beside the exe; install.sh puts the binary at
    /// $XDG_DATA_HOME/dropkeeper/dropkeeper. Anything else is a copy placed by hand.
    /// </summary>
    internal static InstallKind DetectKind(bool windows, string? processPath, string baseDirectory, string linuxDataHome)
    {
        if (windows)
            return File.Exists(Path.Combine(baseDirectory, "unins000.exe")) ? InstallKind.WindowsInstaller : InstallKind.Manual;
        var scripted = Path.Combine(linuxDataHome, "dropkeeper", "dropkeeper");
        return processPath is not null && string.Equals(Path.GetFullPath(processPath), scripted, StringComparison.Ordinal)
            ? InstallKind.LinuxScript
            : InstallKind.Manual;
    }

    internal static string? AssetFor(InstallKind kind, string version) => kind switch
    {
        InstallKind.WindowsInstaller => $"Dropkeeper-{version}-setup-win-x64.exe",
        InstallKind.LinuxScript => $"Dropkeeper-{version}-linux-x64",
        _ => null,
    };

    public Task<AvailableUpdate?> CheckAsync(CancellationToken ct) =>
        CurrentVersion is { } current
            ? new UpdateChecker(_http, UpdateChecker.DefaultRepository).CheckAsync(current, v => AssetFor(Kind, v), ct)
            : Task.FromResult<AvailableUpdate?>(null);

    /// <summary>
    /// Installs <paramref name="update"/>. True: the new version is on its way and this process must exit now.
    /// False: there was nothing to install here, so the release page was opened instead.
    /// </summary>
    public async Task<bool> ApplyAsync(AvailableUpdate update, CancellationToken ct)
    {
        if (update.AssetUrl is null || Kind == InstallKind.Manual)
        {
            OpenInBrowser(update.PageUrl);
            return false;
        }

        if (Kind == InstallKind.WindowsInstaller)
        {
            var dir = Directory.CreateTempSubdirectory("dropkeeper-update").FullName;
            var setup = Path.Combine(dir, update.AssetName!);
            await UpdateDownloader.DownloadAsync(_http, update, setup, ct);
            log.LogInformation("Update {Version}: starting the installer", update.Version);
            // /RELAUNCH: the installer opens Dropkeeper again when it is done (see dropkeeper.iss).
            Process.Start(new ProcessStartInfo(setup, "/SILENT /SUPPRESSMSGBOXES /NORESTART /RELAUNCH") { UseShellExecute = true });
            return true;
        }

        var binary = Environment.ProcessPath!;
        var staged = binary + ".new";
        await UpdateDownloader.DownloadAsync(_http, update, staged, ct);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(staged, (UnixFileMode)0b111_101_101); // 755
        File.Move(staged, binary, overwrite: true); // the running process keeps the old file open
        log.LogInformation("Update {Version}: binary replaced, restarting", update.Version);
        // Starts the new binary once this process is gone, so the single-instance check lets it through.
        Process.Start(new ProcessStartInfo("/bin/sh")
        {
            ArgumentList =
            {
                "-c", "while kill -0 \"$1\" 2>/dev/null; do sleep 0.5; done; exec \"$2\" >/dev/null 2>&1",
                "dropkeeper-restart", Environment.ProcessId.ToString(), binary,
            },
            UseShellExecute = false,
        });
        return true;
    }

    public static void OpenInBrowser(string url)
    {
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            else Process.Start(new ProcessStartInfo("xdg-open") { ArgumentList = { url }, UseShellExecute = false });
        }
        catch (Exception)
        {
            // No browser: nothing else to do; the page is also linked from the README.
        }
    }

    public void Dispose() => _http.Dispose();
}
