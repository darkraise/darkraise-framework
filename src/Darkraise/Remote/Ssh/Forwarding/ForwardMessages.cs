using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;

namespace Darkraise.Remote.Ssh.Forwarding;

// What a server sends about the forwards it listens for: the fields of the channels it opens for them (RFC 4254 section 7.2,
// and section 2.4 of OpenSSH's PROTOCOL for sockets), and its answer to a request for port 0 (section 7.1).
[Experimental("DRREMOTE001")]
internal static class ForwardMessages
{
    // The address and the port should be those that the request for the forward named. The address is the server's text as it
    // came, for the caller to compare: escape it before it is shown. The originator is what the server says of the program that
    // connected there: it is only shown, so it is escaped here and not judged.
    public static (string Address, int Port, string Originator) ReadTcpIp(ReadOnlySpan<byte> extra, RemoteEndpoint? endpoint)
    {
        const string What = "The forwarded-tcpip channel";
        var reader = new WireReader(extra, What, endpoint);
        string address = reader.ReadText();
        uint port = reader.ReadUInt32();
        string originator = RemoteText.EscapeShort(reader.ReadString());
        uint originatorPort = reader.ReadUInt32();
        reader.ExpectEnd();
        return (address, RequirePort(port, What, endpoint), Join(originator, originatorPort));
    }

    // The path of the socket, the server's text as it came. The string behind it is reserved for its owner and its mode.
    public static string ReadStreamLocal(ReadOnlySpan<byte> extra, RemoteEndpoint? endpoint)
    {
        var reader = new WireReader(extra, "The forwarded-streamlocal channel", endpoint);
        string path = reader.ReadText();
        _ = reader.ReadString();
        reader.ExpectEnd();
        return path;
    }

    // The port that the server chose.
    public static int ReadPort(ReadOnlySpan<byte> reply, RemoteEndpoint? endpoint)
    {
        const string What = "The answer to tcpip-forward";
        var reader = new WireReader(reply, What, endpoint);
        uint port = reader.ReadUInt32();
        reader.ExpectEnd();
        return port == 0
            ? throw new RemoteProtocolException($"{What} is malformed: it names no port.", endpoint)
            : RequirePort(port, What, endpoint);
    }

    private static int RequirePort(uint port, string what, RemoteEndpoint? endpoint) =>
        port <= IPEndPoint.MaxPort
            ? (int)port
            : throw new RemoteProtocolException(
                string.Create(CultureInfo.InvariantCulture, $"{what} is malformed: {port} is no port."),
                endpoint
            );

    private static string Join(string address, uint port) =>
        address.Contains(':')
            ? string.Create(CultureInfo.InvariantCulture, $"[{address}]:{port}")
            : string.Create(CultureInfo.InvariantCulture, $"{address}:{port}");
}
