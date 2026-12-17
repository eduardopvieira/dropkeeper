using Dropkeeper.Core.Farming;
using Dropkeeper.Core.Steam;

namespace Dropkeeper.App.Services;

public enum LoginStart { None, Qr, AskUser }

/// <summary>Whether the login window starts the QR by itself, asks the user first, or just waits.</summary>
public static class LoginPolicy
{
    /// <summary>
    /// A forced login (logout, startup failure) and a CM session that itself needs a login start the QR.
    /// When only the web session expired while the CM session is still logged in, the QR (which drops that
    /// live connection) waits for the user's "Entrar de novo". Nothing starts while a resume is in flight.
    /// </summary>
    public static LoginStart Decide(bool forceQr, bool resuming, SessionStatus session, FarmerStatus? farmer)
    {
        if (forceQr) return LoginStart.Qr;
        if (resuming) return LoginStart.None;
        if (session == SessionStatus.NeedsLogin) return LoginStart.Qr;
        if (farmer != FarmerStatus.NeedsLogin) return LoginStart.None;
        return session == SessionStatus.LoggedIn ? LoginStart.AskUser : LoginStart.Qr;
    }
}
