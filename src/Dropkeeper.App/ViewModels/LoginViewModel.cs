using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dropkeeper.App.Resources;
using Dropkeeper.Core.Steam;
using Dropkeeper.Core.Storage;
using QRCoder;

namespace Dropkeeper.App.ViewModels;

/// <summary>QR login. The QR is exposed as PNG bytes; the view converts them to a bitmap.</summary>
public sealed partial class LoginViewModel : ObservableObject
{
    private readonly ISteamSession _session;
    private SynchronizationContext? _ui;

    public LoginViewModel(ISteamSession session, ITokenStore store)
    {
        _session = session;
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

    public bool PersistenceWarning { get; }

    [RelayCommand]
    private async Task StartAsync(CancellationToken ct)
    {
        _ui = SynchronizationContext.Current;
        CanRetry = false;
        QrPng = null;
        StatusText = Strings.LoginPreparing;
        try
        {
            // The challenge URL holds a login secret: it is only turned into a QR, never shown or logged.
            await _session.LoginWithQrAsync(url => OnUi(() =>
            {
                QrPng = RenderQr(url);
                StatusText = Strings.LoginWaiting;
            }), ct);
            StatusText = Strings.LoginSucceeded;
            LoggedIn?.Invoke();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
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
