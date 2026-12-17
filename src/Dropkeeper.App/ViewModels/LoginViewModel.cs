using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dropkeeper.App.Resources;
using Dropkeeper.Core.Steam;
using Dropkeeper.Core.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QRCoder;

namespace Dropkeeper.App.ViewModels;

/// <summary>QR login. The QR is exposed as PNG bytes; the view converts them to a bitmap.</summary>
public sealed partial class LoginViewModel : ObservableObject
{
    private readonly ISteamSession _session;
    private readonly ILogger _log;
    private SynchronizationContext? _ui;

    public LoginViewModel(ISteamSession session, ITokenStore store, ILogger? log = null)
    {
        _session = session;
        _log = log ?? NullLogger.Instance;
        PersistenceWarning = !store.IsPersistent;
        StatusText = Strings.LoginPreparing;
    }

    /// <summary>Raised on the UI thread once Steam accepted the QR login.</summary>
    public event Action? LoggedIn;

    [ObservableProperty]
    public partial byte[]? QrPng { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; }

    /// <summary>True after a failed attempt, so the view offers to try again.</summary>
    [ObservableProperty]
    public partial bool CanRetry { get; set; }

    /// <summary>
    /// True while the app waits for the user's "Entrar de novo": only the web session expired and the CM
    /// session is still logged in, so the QR (which drops that connection) does not start by itself.
    /// </summary>
    [ObservableProperty]
    public partial bool CanRelogin { get; set; }

    /// <summary>Shows the "Entrar de novo" button instead of starting the QR.</summary>
    public void OfferRelogin()
    {
        if (StartCommand.IsRunning) return;
        QrPng = null;
        CanRetry = false;
        CanRelogin = true;
        StatusText = Strings.LoginWebExpired;
    }

    public bool PersistenceWarning { get; }

    [RelayCommand]
    private async Task StartAsync(CancellationToken ct)
    {
        _ui = SynchronizationContext.Current;
        CanRetry = false;
        CanRelogin = false;
        QrPng = null;
        StatusText = Strings.LoginPreparing;
        _log.LogInformation("QR login started");
        try
        {
            // The challenge URL holds a login secret: it is only turned into a QR, never shown or logged.
            await _session.LoginWithQrAsync(url => OnUi(() =>
            {
                QrPng = RenderQr(url);
                StatusText = Strings.LoginWaiting;
            }), ct);
            StatusText = Strings.LoginSucceeded;
            _log.LogInformation("QR login succeeded");
            LoggedIn?.Invoke();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _log.LogInformation("QR login cancelled");
        }
        catch (Exception ex)
        {
            _log.LogWarning("QR login failed: {Type}: {Message}", ex.GetType().Name, ex.Message);
            // Expired QR, refused approval or network loss: the user starts over.
            QrPng = null;
            StatusText = Strings.LoginFailed;
            CanRetry = true;
        }
    }

    private static byte[] RenderQr(string url)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.L);
        return new PngByteQRCode(data).GetGraphic(8);
    }

    /// <summary>The session calls back on its own thread; bound properties change on the UI thread.</summary>
    private void OnUi(Action action)
    {
        if (_ui is null || SynchronizationContext.Current == _ui) action();
        else _ui.Post(_ => action(), null);
    }
}
