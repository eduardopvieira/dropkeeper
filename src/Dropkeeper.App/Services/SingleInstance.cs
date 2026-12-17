using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace Dropkeeper.App.Services;

/// <summary>
/// One Dropkeeper per user: the first process holds <c>dropkeeper.lock</c> in the data directory open
/// with <see cref="FileShare.None"/> (a sharing lock on Windows, <c>flock</c> on Linux; released by the OS
/// if the process dies). A later launch connects to a local named pipe (a Unix domain socket on Linux,
/// current user only) to ask the first one to show its window, then exits. Nothing listens on the network.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const byte ShowByte = 1;

    private readonly FileStream _lock;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();
    private readonly Lock _gate = new();
    private Action? _onShow;
    private bool _pendingShow;

    private SingleInstance(FileStream lockFile, string pipeName)
    {
        _lock = lockFile;
        _pipeName = pipeName;
        _ = ListenAsync(_cts.Token);
    }

    /// <summary>True when a show request arrived before <see cref="SetShowHandler"/>.</summary>
    internal bool HasPendingShow { get { lock (_gate) return _pendingShow; } }

    /// <summary>Takes the lock and starts listening; null when another instance holds it.</summary>
    public static SingleInstance? TryAcquire(string dataDir)
    {
        FileStream lockFile;
        try
        {
            lockFile = new FileStream(
                Path.Combine(dataDir, "dropkeeper.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
        return new SingleInstance(lockFile, PipeName(dataDir));
    }

    /// <summary>
    /// Asks the running instance to show its window. True only once the listener acknowledged the request;
    /// a connection that lands on a listener being recycled (refused, or dropped unread) is retried until
    /// <paramref name="timeout"/>. False if nobody acknowledged in time.
    /// </summary>
    public static async Task<bool> SignalAsync(string dataDir, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        var pipeName = PipeName(dataDir);
        while (true)
        {
            try
            {
                await using var client = new NamedPipeClientStream(
                    ".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await client.ConnectAsync(cts.Token);
                await client.WriteAsync(new[] { ShowByte }, cts.Token);
                await client.FlushAsync(cts.Token);
                var ack = new byte[1];
                if (await client.ReadAsync(ack, cts.Token) == 1 && ack[0] == ShowByte) return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception e) when (e is IOException or TimeoutException)
            {
                // Refused or dropped while the listener recycles its pipe: try again below.
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
            try { await Task.Delay(50, cts.Token); }
            catch (OperationCanceledException) { return false; }
        }
    }

    /// <summary>Called on the listener thread for every show request (and once now if one is pending).</summary>
    public void SetShowHandler(Action onShow)
    {
        bool pending;
        lock (_gate)
        {
            _onShow = onShow;
            pending = _pendingShow;
            _pendingShow = false;
        }
        if (pending) onShow();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _lock.Dispose();
    }

    /// <summary>Per data directory (so per user and per test), short enough for a Unix socket path.</summary>
    private static string PipeName(string dataDir)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(dataDir)));
        return "dropkeeper-" + Convert.ToHexStringLower(hash)[..16];
    }

    private async Task ListenAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    _pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(ct);
                using var read = CancellationTokenSource.CreateLinkedTokenSource(ct);
                read.CancelAfter(TimeSpan.FromSeconds(2)); // a silent client must not stall the listener
                var buffer = new byte[1];
                if (await server.ReadAsync(buffer, read.Token) == 1 && buffer[0] == ShowByte)
                {
                    RequestShow();
                    // Acknowledge only after the request is recorded, so the client knows it was not lost.
                    await server.WriteAsync(buffer, read.Token);
                    await server.FlushAsync(read.Token);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                // A broken client or a transient pipe error: listen again shortly.
                try { await Task.Delay(TimeSpan.FromSeconds(1), ct); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    private void RequestShow()
    {
        Action? handler;
        lock (_gate)
        {
            handler = _onShow;
            if (handler is null) _pendingShow = true;
        }
        handler?.Invoke();
    }
}
