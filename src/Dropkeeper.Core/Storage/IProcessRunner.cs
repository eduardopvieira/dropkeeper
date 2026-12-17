namespace Dropkeeper.Core.Storage;

public interface IProcessRunner
{
    /// <summary>
    /// Runs a process; throws if it cannot be started. Secrets go only through <paramref name="stdin"/>.
    /// Cancelling <paramref name="ct"/> kills the process (and its children) and throws.
    /// </summary>
    Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(
        string file, IReadOnlyList<string> args, string? stdin, CancellationToken ct = default);
}
