using Dropkeeper.App.Services;
using Dropkeeper.Core.Storage;
using Xunit;

namespace Dropkeeper.Tests.App;

public class WindowsNotifierTests
{
    private sealed class RecordingRunner(Func<CancellationToken, Task>? behavior = null) : IProcessRunner
    {
        public string? File { get; private set; }
        public IReadOnlyList<string> Args { get; private set; } = [];
        public string? Stdin { get; private set; }
        public bool Cancelled { get; private set; }

        public async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(
            string file, IReadOnlyList<string> args, string? stdin, CancellationToken ct = default)
        {
            File = file;
            Args = args;
            Stdin = stdin;
            try
            {
                if (behavior is not null) await behavior(ct);
            }
            catch (OperationCanceledException)
            {
                Cancelled = true;
                throw;
            }
            return (0, "", "");
        }
    }

    [Fact]
    public async Task Show_RunsSystemPowerShellByFullPath_ScriptOnStdin()
    {
        var runner = new RecordingRunner();

        await new WindowsNotifier(runner).ShowAsync("Dropkeeper", "Todas as cartas");

        Assert.Equal(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), runner.File);
        Assert.Equal(["-NoProfile", "-NonInteractive", "-Command", "-"], runner.Args);
        Assert.DoesNotContain(runner.Args, a => a.Contains("Bypass", StringComparison.OrdinalIgnoreCase) || a.Contains("Encoded", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("ToastNotificationManager", runner.Stdin);
    }

    [Fact]
    public async Task Show_TextTravelsAsBase64Only()
    {
        var runner = new RecordingRunner();
        const string evil = "'; Remove-Item C:\\ -Recurse; '\n$(calc)";

        await new WindowsNotifier(runner).ShowAsync(evil, evil);

        Assert.DoesNotContain("Remove-Item", runner.Stdin);
        Assert.Contains(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(evil)), runner.Stdin);
    }

    [Fact]
    public async Task Show_StuckProcess_CancelledAtTimeout_NeverThrows()
    {
        var runner = new RecordingRunner(ct => Task.Delay(Timeout.Infinite, ct));

        await new WindowsNotifier(runner, TimeSpan.FromMilliseconds(100)).ShowAsync("a", "b")
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.True(runner.Cancelled);
    }

    [Fact]
    public async Task Show_RunnerThrows_NeverThrows()
    {
        var runner = new RecordingRunner(_ => throw new System.ComponentModel.Win32Exception(2, "missing"));

        await new WindowsNotifier(runner).ShowAsync("a", "b");
    }

    [Fact]
    public void DefaultTimeout_Is10Seconds() => Assert.Equal(TimeSpan.FromSeconds(10), WindowsNotifier.DefaultTimeout);

    /// <summary>Real Windows PowerShell (CI windows-latest): the stdin script runs and decodes the Base64 text.</summary>
    [Fact]
    public async Task RealPowerShell_ReadsScriptFromStdin_DecodesText()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows PowerShell only");
        var stdin = WindowsNotifier.BuildStdin("Dropkeeper", "ok '; $(x)");
        // Same prologue the notifier sends; the toast lines are swapped for an echo.
        var prologue = stdin[..stdin.IndexOf("[void][Windows.UI", StringComparison.Ordinal)];
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(30));

        var (exit, stdout, _) = await new ProcessRunner().RunAsync(
            WindowsNotifier.PowerShellPath, WindowsNotifier.Arguments,
            prologue + "[Console]::Out.Write($title + '|' + $text)\n", cts.Token);

        Assert.Equal(0, exit);
        Assert.Contains("Dropkeeper|ok '; $(x)", stdout);
    }
}
