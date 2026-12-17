using SteamKit2;
using SteamKit2.Internal;

namespace Dropkeeper.Core.Steam;

/// <summary>Raises <see cref="NewItems"/> when Steam announces new inventory items (e.g. a card drop).</summary>
public sealed class ItemAnnouncementsHandler : ClientMsgHandler
{
    /// <summary>Raised on SteamKit's network thread.</summary>
    public event Action? NewItems;

    public override void HandleMsg(IPacketMsg packetMsg)
    {
        if (packetMsg.MsgType != EMsg.ClientItemAnnouncements) return;
        var msg = new ClientMsgProtobuf<CMsgClientItemAnnouncements>(packetMsg);
        if (msg.Body.count_new_items > 0) NewItems?.Invoke();
    }
}
