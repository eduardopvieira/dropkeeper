using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using Dropkeeper.Core.Storage;
using Microsoft.Extensions.Logging;

namespace Dropkeeper.Core.Steam;

/// <summary>
/// File logger that never writes secrets: every registered secret and every JWT-looking
/// <c>eyJ…</c> substring is replaced with <c>***</c>. Writes <c>dropkeeper.log</c> in
/// <see cref="AppPaths.LogDir"/>, rotating at 1 MB and keeping 5 files.
/// </summary>
public sealed partial class RedactingLog : ILogger
{
    private const string Mask = "***";
    private const string FileName = "dropkeeper.log";
    private const long MaxFileBytes = 1024 * 1024;
    private const int MaxFiles = 5;

    private static readonly ConcurrentDictionary<string, byte> Secrets = new();
    private static readonly Lock FileLock = new();

    private readonly string _dir;

    public RedactingLog(string? logDir = null) => _dir = logDir ?? AppPaths.LogDir;

    [GeneratedRegex(@"eyJ[A-Za-z0-9_\-]*(?:\.[A-Za-z0-9_\-]*){0,2}")]
    private static partial Regex JwtRegex();

    /// <summary>Registers a value that must never appear in any log (tokens, cookie values).</summary>
    public static void RegisterSecret(string? secret)
    {
        if (!string.IsNullOrEmpty(secret)) Secrets.TryAdd(secret, 0);
    }

    public static string Redact(string text)
    {
        foreach (var secret in Secrets.Keys)
            text = text.Replace(secret, Mask, StringComparison.Ordinal);
        return JwtRegex().Replace(text, Mask);
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel)) return;
        var line = new StringBuilder()
            .Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz")).Append(' ')
            .Append(logLevel.ToString().ToUpperInvariant()).Append(' ')
            .Append(formatter(state, exception));
        if (exception is not null) line.AppendLine().Append(exception);
        Write(Redact(line.ToString()) + Environment.NewLine);
    }

    private void Write(string text)
    {
        lock (FileLock)
        {
            try
            {
                Directory.CreateDirectory(_dir);
                var path = Path.Combine(_dir, FileName);
                if (File.Exists(path) && new FileInfo(path).Length + Encoding.UTF8.GetByteCount(text) > MaxFileBytes)
                    Rotate(path);
                File.AppendAllText(path, text, Encoding.UTF8);
            }
            catch (IOException)
            {
                // Logging must never take the app down.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>dropkeeper.log → .1 → .2 → … → .4; the oldest is dropped.</summary>
    private static void Rotate(string path)
    {
        File.Delete($"{path}.{MaxFiles - 1}");
        for (var i = MaxFiles - 2; i >= 1; i--)
            if (File.Exists($"{path}.{i}")) File.Move($"{path}.{i}", $"{path}.{i + 1}");
        File.Move(path, $"{path}.1");
    }
}
