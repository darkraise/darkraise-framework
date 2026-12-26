using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh.Channels;

// What the channels log, all of it at Debug: that one was opened or closed, that the server asked for one, and that a window
// was used up, which names the side that the other one waits for. No line holds a byte of the data.
[Experimental("DRREMOTE001")]
internal static class SshChannelLog
{
    public static void Opened(ISshPacketLink link, uint id, string type)
    {
        if (IsEnabled(link))
        {
            Write(link, $"Channel {id} to {link.Endpoint} is open. Its type is {type}.");
        }
    }

    public static void Closed(ISshPacketLink link, uint id, string type)
    {
        if (IsEnabled(link))
        {
            Write(link, $"Channel {id} to {link.Endpoint} is closed. Its type was {type}.");
        }
    }

    // Nobody here takes channels of this type. The type is the server's text.
    public static void Refused(ISshPacketLink link, ReadOnlySpan<byte> type)
    {
        if (IsEnabled(link))
        {
            Write(link, $"{link.Endpoint} asked for a channel of the type {RemoteText.EscapeShort(type)} and was refused.");
        }
    }

    // Somebody would, but there are too many already.
    public static void RefusedAsOneTooMany(ISshPacketLink link, string type)
    {
        if (IsEnabled(link))
        {
            Write(
                link,
                $"{link.Endpoint} asked for a channel of the type {type} and was refused, because {nameof(RemoteLimits.MaxChannels)} is {link.Limits.MaxChannels} and there are as many."
            );
        }
    }

    public static void OwnWindowUsedUp(ISshPacketLink link, uint id)
    {
        if (IsEnabled(link))
        {
            Write(link, $"Channel {id} to {link.Endpoint} waits for its reader: the server has used up the window.");
        }
    }

    public static void PeerWindowUsedUp(ISshPacketLink link, uint id)
    {
        if (IsEnabled(link))
        {
            Write(link, $"Channel {id} to {link.Endpoint} waits for the server: this side has used up the window.");
        }
    }

    private static bool IsEnabled(ISshPacketLink link) => RemoteDiagnostics.IsEnabled(link.Logger, LogLevel.Debug);

    private static void Write(ISshPacketLink link, FormattableString message) =>
        RemoteDiagnostics.Log(link.Logger, LogLevel.Debug, message.ToString(CultureInfo.InvariantCulture));
}
