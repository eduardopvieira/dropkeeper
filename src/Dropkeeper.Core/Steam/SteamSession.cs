using System.Buffers.Text;
using System.Text.Json;
using Dropkeeper.Core.Storage;
using Microsoft.Extensions.Logging;
using SteamKit2;
using SteamKit2.Authentication;
using SteamKit2.Internal;

namespace Dropkeeper.Core.Steam;

internal enum ResumeOutcome { LoggedIn, DeleteAndNeedsLogin, Retry }

internal enum LogOffOutcome { Stop, BlockedAndReconnect, Reconnect }

internal enum QrPreparation { None, DropLoggedOnConnection }

/// <summary>
/// One SteamKit2 connection. A dedicated thread pumps the <see cref="CallbackManager"/>; every
/// callback (and so every event) runs on that thread. While a login is wanted, any disconnect is
/// followed by a reconnect after <see cref="Backoff"/>, except when another session replaced ours. The games played are not re-declared after
/// a reconnect: the Farmer does that.
/// </summary>
public sealed class SteamSession : ISteamSession
{
    private static readonly TimeSpan AccessTokenMargin = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RevokeTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Fixed, non-IP login ID. SteamKit's default is derived from the local address, the same one the
    /// user's own Steam client derives; two sessions with one ID kick each other (LogonSessionReplaced).
    /// </summary>
    private const uint LoginId = 0x44524B50; // "DRKP"

    private readonly ITokenStore _store;
    private readonly ILogger _log;
    /// <summary>
    /// TCP and WebSocket: many networks drop Steam's TCP port 27017, and WebSocket goes over 443 like the
    /// Steam client. Needs SteamKit2 4.0 or later: 3.5's WebSocket teardown always threw on Disconnect
    /// and left IsConnected stuck true (SteamRE/SteamKit#1656).
    /// </summary>
    private readonly SteamClient _client = new(SteamConfiguration.Create(c => c.WithProtocolTypes(ProtocolTypes.Tcp | ProtocolTypes.WebSocket)));
    private readonly CallbackManager _callbacks;
    private readonly SteamUser _user;
    private readonly SteamUnifiedMessages _unified;
    private readonly Backoff _backoff = new();
    private readonly SemaphoreSlim _tokenGate = new(1, 1);
    private readonly Thread _loop;

    private volatile bool _disposed;
    private volatile bool _wantOnline; // log on, and reconnect after any disconnect
    private volatile StoredLogin? _login;
    private volatile SessionStatus _status = SessionStatus.Disconnected;
    private TaskCompletionSource _connected = NewTcs();
    private TaskCompletionSource _disconnected = NewTcs();
    private TaskCompletionSource<bool> _loggedOn = NewTcs<bool>();
    private string? _accessToken;
    private DateTimeOffset _accessTokenRefreshAt;
    private bool _playingBlocked;
    private int _newItemsPending;
    private int _reconnectScheduled;

    public SteamSession(ITokenStore store, ILogger log)
    {
        _store = store;
        _log = log;
        _callbacks = new CallbackManager(_client);
        _user = _client.GetHandler<SteamUser>() ?? throw new InvalidOperationException("SteamUser handler missing.");
        _unified = _client.GetHandler<SteamUnifiedMessages>() ?? throw new InvalidOperationException("SteamUnifiedMessages handler missing.");

        var items = new ItemAnnouncementsHandler();
        items.NewItems += () => Interlocked.Exchange(ref _newItemsPending, 1); // raised on the loop thread below
        _client.AddHandler(items);

        _callbacks.Subscribe<SteamClient.ConnectedCallback>(OnConnected);
        _callbacks.Subscribe<SteamClient.DisconnectedCallback>(OnDisconnected);
        _callbacks.Subscribe<SteamUser.LoggedOnCallback>(OnLoggedOn);
        _callbacks.Subscribe<SteamUser.LoggedOffCallback>(OnLoggedOff);
        _callbacks.Subscribe<SteamUser.PlayingSessionStateCallback>(OnPlayingSessionState);

        _loop = new Thread(RunCallbacks) { IsBackground = true, Name = "Steam callbacks" };
        _loop.Start();
    }

    public SessionStatus Status => _status;

    /// <summary>The transports SteamKit may use.</summary>
    internal ProtocolTypes ClientProtocols => _client.Configuration.ProtocolTypes;

    /// <summary>
    /// True after an approved QR login could not be saved (keychain locked or missing): the app stays
    /// logged in for this run only, and shows a warning.
    /// </summary>
    public bool LoginSaveFailed { get; private set; }
    public ulong SteamId => _login?.SteamId ?? 0;
    public string? AccountName => _login?.AccountName;

    public event Action<SessionStatus>? StatusChanged;
    public event Action<bool>? PlayingBlockedChanged;
    public event Action? NewItemsReceived;

    /// <summary>What to do with a logon result. Rejected tokens are deleted; transient errors retry.</summary>
    internal static ResumeOutcome HandleLogOnResult(EResult result) => result switch
    {
        EResult.OK => ResumeOutcome.LoggedIn,
        EResult.InvalidPassword or EResult.AccessDenied or EResult.Expired or EResult.Revoked => ResumeOutcome.DeleteAndNeedsLogin,
        _ => ResumeOutcome.Retry,
    };

    /// <summary>
    /// What to do after Steam logs us off. A replaced session stops (reconnecting would kick the other
    /// session again, forever); the user playing elsewhere blocks farming and reconnects; anything else reconnects.
    /// </summary>
    internal static LogOffOutcome HandleLoggedOffResult(EResult result) => result switch
    {
        EResult.LogonSessionReplaced => LogOffOutcome.Stop,
        EResult.LoggedInElsewhere => LogOffOutcome.BlockedAndReconnect,
        _ => LogOffOutcome.Reconnect,
    };

    public async Task<bool> TryResumeAsync(CancellationToken ct)
    {
        if (Status == SessionStatus.LoggedIn) return true;
        var login = await _store.LoadAsync();
        if (login is null)
        {
            SetStatus(SessionStatus.NeedsLogin);
            return false;
        }
        RememberLogin(login);
        return await LogOnAsync(ct);
    }

    /// <summary>
    /// What to do before a QR login. A connection that is still logged on (e.g. only the web session
    /// expired) is dropped first: a second LogOn on a live logged-on connection may never be answered.
    /// </summary>
    internal static QrPreparation PrepareQr(bool connected, SessionStatus status) =>
        connected && status == SessionStatus.LoggedIn ? QrPreparation.DropLoggedOnConnection : QrPreparation.None;

    public async Task LoginWithQrAsync(Action<string> onChallengeUrl, CancellationToken ct)
    {
        // No reconnect (nor logon) with the old token while the QR runs. The stored token is kept
        // until the new login is saved.
        _wantOnline = false;
        _loggedOn.TrySetResult(false);
        if (PrepareQr(_client.IsConnected, Status) == QrPreparation.DropLoggedOnConnection)
            await DropConnectionAsync(ct);
        await EnsureConnectedAsync(ct);
        SetStatus(SessionStatus.NeedsLogin);
        var auth = await _client.Authentication.BeginAuthSessionViaQRAsync(new AuthSessionDetails
        {
            DeviceFriendlyName = "Dropkeeper",
            IsPersistentSession = true,
        });
        auth.ChallengeURLChanged = () => onChallengeUrl(auth.ChallengeURL);
        onChallengeUrl(auth.ChallengeURL);

        var result = await auth.PollingWaitForResultAsync(ct);
        RedactingLog.RegisterSecret(result.RefreshToken);
        RedactingLog.RegisterSecret(result.AccessToken);
        var login = new StoredLogin(result.AccountName, SteamIdFromJwt(result.RefreshToken), result.RefreshToken);
        RememberLogin(login);
        await TrySaveLoginAsync(login);
        _accessToken = null; // it belonged to the previous login
        _log.LogInformation("QR login approved for SteamID {SteamId}", login.SteamId);

        if (!await LogOnAsync(ct)) throw new InvalidOperationException("Steam rejected the new login.");
    }

    /// <summary>
    /// Saves a new login. A failing keychain must not fail an approved login: the session goes on
    /// without persistence and <see cref="LoginSaveFailed"/> tells the app to warn.
    /// </summary>
    internal async Task<bool> TrySaveLoginAsync(StoredLogin login)
    {
        try
        {
            await _store.SaveAsync(login);
            LoginSaveFailed = false;
            return true;
        }
        catch (Exception ex)
        {
            LoginSaveFailed = true;
            _log.LogWarning("Could not save the login; continuing without persistence: {Type}: {Message}", ex.GetType().Name, ex.Message);
            return false;
        }
    }

    public Task SetGamesPlayedAsync(IReadOnlyList<uint> appIds)
    {
        if (Status != SessionStatus.LoggedIn)
        {
            _log.LogInformation("Not logged in; games played not sent");
            return Task.CompletedTask;
        }
        var msg = new ClientMsgProtobuf<CMsgClientGamesPlayed>(EMsg.ClientGamesPlayedWithDataBlob);
        msg.Body.games_played.AddRange(appIds.Select(id => new CMsgClientGamesPlayed.GamePlayed { game_id = id }));
        _client.Send(msg);
        _log.LogInformation("Games played: [{AppIds}]", string.Join(", ", appIds));
        return Task.CompletedTask;
    }

    public async Task<string> GetAccessTokenAsync(bool forceRefresh, CancellationToken ct)
    {
        await _tokenGate.WaitAsync(ct);
        try
        {
            if (!forceRefresh && _accessToken is not null && DateTimeOffset.UtcNow < _accessTokenRefreshAt)
                return _accessToken;

            var login = _login ?? throw new InvalidOperationException("Not logged in to Steam.");
            var result = await _client.Authentication
                .GenerateAccessTokenForAppAsync(new SteamID(login.SteamId), login.RefreshToken, allowRenewal: true)
                .WaitAsync(ct);
            RedactingLog.RegisterSecret(result.AccessToken);

            if (!string.IsNullOrEmpty(result.RefreshToken) && result.RefreshToken != login.RefreshToken)
            {
                var renewed = login with { RefreshToken = result.RefreshToken };
                RememberLogin(renewed);
                if (await TrySaveLoginAsync(renewed)) _log.LogInformation("Refresh token renewed and saved");
            }

            _accessToken = result.AccessToken;
            _accessTokenRefreshAt = JwtExpiry(result.AccessToken) - AccessTokenMargin;
            return _accessToken;
        }
        finally
        {
            _tokenGate.Release();
        }
    }

    public async Task LogoutAsync()
    {
        _wantOnline = false;
        var login = _login;
        if (login is not null && Status == SessionStatus.LoggedIn)
        {
            try
            {
                var response = await _unified.CreateService<Authentication>()
                    .RevokeToken(new CAuthentication_Token_Revoke_Request
                    {
                        token = login.RefreshToken,
                        revoke_action = EAuthTokenRevokeAction.k_EAuthTokenRevokePermanent,
                    })
                    .ToTask()
                    .WaitAsync(RevokeTimeout);
                if (response.Result != EResult.OK) _log.LogWarning("Refresh token revoke returned {Result}", response.Result);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Refresh token revoke failed; deleting it locally anyway");
            }
        }

        await ForgetAndDeleteLoginAsync();
        SetPlayingBlocked(false);
        if (_client.IsConnected)
        {
            _user.LogOff();
            _client.Disconnect();
        }
        SetStatus(SessionStatus.NeedsLogin);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _wantOnline = false;
        _client.Disconnect();
        if (Thread.CurrentThread != _loop) await Task.Run(() => _loop.Join(TimeSpan.FromSeconds(5)));
        // _tokenGate is not disposed: a late RejectLoginAsync may still wait on it (no wait handle is allocated).
    }

    // ---- connection and logon ----

    private async Task EnsureConnectedAsync(CancellationToken ct)
    {
        if (_client.IsConnected) return;
        var connected = _connected;
        SetStatus(SessionStatus.Connecting);
        _client.Connect();
        await connected.Task.WaitAsync(ct);
    }

    /// <summary>Logs off and disconnects cleanly; with <c>_wantOnline</c> false no reconnect follows.</summary>
    private async Task DropConnectionAsync(CancellationToken ct)
    {
        _log.LogInformation("Logging off before a new QR login");
        var disconnected = _disconnected;
        SetPlayingBlocked(false);
        _user.LogOff();
        _client.Disconnect();
        try
        {
            await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        }
        catch (TimeoutException)
        {
            _log.LogWarning("No disconnect confirmation after logging off; continuing");
        }
    }

    private async Task<bool> LogOnAsync(CancellationToken ct)
    {
        var loggedOn = _loggedOn = NewTcs<bool>();
        _wantOnline = true;
        _backoff.Reset();
        SetStatus(SessionStatus.Connecting);
        if (_client.IsConnected) LogOn();
        else _client.Connect(); // OnConnected logs on

        try
        {
            return await loggedOn.Task.WaitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            _wantOnline = false;
            _client.Disconnect();
            throw;
        }
    }

    private void LogOn()
    {
        var login = _login;
        if (login is null) return;
        _user.LogOn(new SteamUser.LogOnDetails
        {
            Username = login.AccountName,
            AccessToken = login.RefreshToken,
            ShouldRememberPassword = true,
            LoginID = LoginId,
        });
    }

    private async Task ReconnectAfterAsync(TimeSpan delay)
    {
        await Task.Delay(delay);
        Interlocked.Exchange(ref _reconnectScheduled, 0);
        if (_disposed || !_wantOnline || _client.IsConnected) return;
        _client.Connect();
    }

    // ---- callbacks (loop thread) ----

    private void RunCallbacks()
    {
        while (!_disposed)
        {
            try
            {
                _callbacks.RunWaitCallbacks(TimeSpan.FromSeconds(1));
                if (Interlocked.Exchange(ref _newItemsPending, 0) == 1) Raise(() => NewItemsReceived?.Invoke(), nameof(NewItemsReceived));
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Steam callback failed");
            }
        }
    }

    private void OnConnected(SteamClient.ConnectedCallback cb)
    {
        _log.LogInformation("Connected to Steam");
        _connected.TrySetResult();
        if (_wantOnline) LogOn();
    }

    private void OnDisconnected(SteamClient.DisconnectedCallback cb)
    {
        Interlocked.Exchange(ref _connected, NewTcs()).TrySetException(new IOException("Disconnected from Steam."));
        Interlocked.Exchange(ref _disconnected, NewTcs()).TrySetResult();
        if (_disposed) return;
        if (!_wantOnline)
        {
            _log.LogInformation("Disconnected from Steam");
            SetStatus(_login is null ? SessionStatus.NeedsLogin : SessionStatus.Disconnected);
            return;
        }

        SetStatus(SessionStatus.Connecting);
        if (Interlocked.Exchange(ref _reconnectScheduled, 1) == 1) return;
        var delay = _backoff.Next();
        _log.LogInformation("Disconnected from Steam; reconnecting in {Delay}", delay);
        _ = ReconnectAfterAsync(delay);
    }

    private void OnLoggedOn(SteamUser.LoggedOnCallback cb) => ApplyLogOnResult(cb.Result);

    /// <summary>Callback body (loop thread); internal so tests can drive it without a connection.</summary>
    internal void ApplyLogOnResult(EResult result)
    {
        switch (HandleLogOnResult(result))
        {
            case ResumeOutcome.LoggedIn:
                _log.LogInformation("Logged on to Steam as SteamID {SteamId}", SteamId);
                _backoff.Reset();
                // A fresh logon starts unblocked: a block from before (LoggedInElsewhere) may never see its
                // PlayingSessionState(false). If a game is still open elsewhere, Steam says so again right away.
                SetPlayingBlocked(false);
                // Status is set before the awaiter resumes; the event is raised after, so a throwing subscriber can't hang it.
                var changed = ChangeStatus(SessionStatus.LoggedIn);
                _loggedOn.TrySetResult(true);
                if (changed) RaiseStatusChanged(SessionStatus.LoggedIn);
                break;
            case ResumeOutcome.DeleteAndNeedsLogin:
                _log.LogWarning("Steam rejected the stored login ({Result}); deleting it", result);
                _ = RejectLoginAsync(_loggedOn);
                _client.Disconnect();
                break;
            default:
                _log.LogWarning("Logon failed ({Result}); retrying", result);
                _client.Disconnect(); // OnDisconnected reconnects with backoff
                break;
        }
    }

    private async Task RejectLoginAsync(TaskCompletionSource<bool> loggedOn)
    {
        _wantOnline = false;
        try
        {
            await ForgetAndDeleteLoginAsync();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Could not delete the rejected login");
        }
        var changed = ChangeStatus(SessionStatus.NeedsLogin);
        loggedOn.TrySetResult(false);
        if (changed) RaiseStatusChanged(SessionStatus.NeedsLogin);
        SetPlayingBlocked(false);
    }

    /// <summary>
    /// Forgets and deletes the login under the token gate, so a refresh-token renewal in flight in
    /// <see cref="GetAccessTokenAsync"/> finishes (and saves) first and is then deleted, never written back.
    /// </summary>
    private async Task ForgetAndDeleteLoginAsync()
    {
        await _tokenGate.WaitAsync();
        try
        {
            ForgetLogin();
            await _store.DeleteAsync();
        }
        finally
        {
            _tokenGate.Release();
        }
    }

    private void OnLoggedOff(SteamUser.LoggedOffCallback cb) => ApplyLoggedOffResult(cb.Result);

    /// <summary>Callback body (loop thread); internal so tests can drive it without a connection.</summary>
    internal void ApplyLoggedOffResult(EResult result)
    {
        _log.LogWarning("Logged off by Steam ({Result})", result);
        switch (HandleLoggedOffResult(result))
        {
            case LogOffOutcome.Stop:
                // Keep the token; OnDisconnected reports Disconnected. The app may resume later via TryResumeAsync.
                _wantOnline = false;
                _client.Disconnect();
                break;
            case LogOffOutcome.BlockedAndReconnect:
                SetPlayingBlocked(true);
                if (_wantOnline) _client.Disconnect(); // OnDisconnected reconnects with backoff
                break;
            default:
                if (_wantOnline) _client.Disconnect(); // OnDisconnected reconnects with backoff
                break;
        }
    }

    private void OnPlayingSessionState(SteamUser.PlayingSessionStateCallback cb) => SetPlayingBlocked(cb.PlayingBlocked);

    // ---- state ----

    private void SetStatus(SessionStatus status)
    {
        if (ChangeStatus(status)) RaiseStatusChanged(status);
    }

    private bool ChangeStatus(SessionStatus status)
    {
        if (_status == status) return false;
        _status = status;
        return true;
    }

    private void RaiseStatusChanged(SessionStatus status) => Raise(() => StatusChanged?.Invoke(status), nameof(StatusChanged));

    private void SetPlayingBlocked(bool blocked)
    {
        if (_playingBlocked == blocked) return;
        _playingBlocked = blocked;
        Raise(() => PlayingBlockedChanged?.Invoke(blocked), nameof(PlayingBlockedChanged));
    }

    /// <summary>Subscriber exceptions are logged, never propagated into session logic.</summary>
    private void Raise(Action raise, string eventName)
    {
        try
        {
            raise();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "{Event} subscriber failed", eventName);
        }
    }

    private void RememberLogin(StoredLogin login)
    {
        RedactingLog.RegisterSecret(login.RefreshToken);
        _login = login;
    }

    private void ForgetLogin()
    {
        _login = null;
        _accessToken = null;
    }

    // ---- helpers ----

    private static TaskCompletionSource NewTcs() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static TaskCompletionSource<T> NewTcs<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static ulong SteamIdFromJwt(string jwt) =>
        ulong.Parse(JwtPayload(jwt).GetProperty("sub").GetString() ?? throw new FormatException("JWT without sub."));

    /// <summary>Token expiry from the JWT <c>exp</c> claim; one hour from now if it cannot be read.</summary>
    private static DateTimeOffset JwtExpiry(string jwt)
    {
        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(JwtPayload(jwt).GetProperty("exp").GetInt64());
        }
        catch (Exception ex) when (ex is FormatException or KeyNotFoundException or InvalidOperationException or JsonException or IndexOutOfRangeException)
        {
            return DateTimeOffset.UtcNow.AddHours(1);
        }
    }

    private static JsonElement JwtPayload(string jwt)
    {
        var payload = jwt.Split('.')[1];
        using var doc = JsonDocument.Parse(Base64Url.DecodeFromChars(payload));
        return doc.RootElement.Clone();
    }
}
