using System.Diagnostics;
using System.Text;

namespace Dropkeeper.Core.Storage;

/// <summary>
/// Runs a process without a shell. Throws if the binary cannot be started.
/// Never logs output or places it in exception messages: stdout may hold secrets.
/// </summary>
public sealed class ProcessRunner : IProcessRunner
{
    public async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(
        string file, IReadOnlyList<string> args, string? stdin, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(file)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException($"Could not start {file}.");

        var outTask = process.StandardOutput.ReadToEndAsync();
        var errTask = process.StandardError.ReadToEndAsync();

        try
        {
            if (stdin is not null) await process.StandardInput.WriteAsync(stdin);
        }
        catch (IOException) { /* process exited before reading stdin; the exit code tells the story */ }
        finally
        {
            try { process.StandardInput.Close(); } catch (IOException) { }
        }

        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { /* already exited */ }
            throw;
        }
        return (process.ExitCode, await outTask, await errTask);
    }
}
