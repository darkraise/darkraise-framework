using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Text;

namespace Darkraise.Remote.Ssh.Forwarding;

// The server's side of SOCKS5 (RFC 1928), for a program that connected to a dynamic forward. It takes a CONNECT without a
// login and answers everything else itself. Every read asks for exactly the bytes a message still lacks, because behind the
// request stands what the program already sends to its target.
[Experimental("DRREMOTE001")]
internal static class Socks5Handshake
{
    public const int ReplyLength = 10;

    private const byte Version = 0x05;

    // Of the methods in section 3: to go without a login, and the answer to a client that does not offer that.
    private const byte NoLogin = 0x00;
    private const byte NoneAcceptable = 0xFF;

    private const byte Connect = 0x01;
    private const byte Bind = 0x02;
    private const byte UdpAssociate = 0x03;

    private const byte Ipv4 = 0x01;
    private const byte Name = 0x03;
    private const byte Ipv6 = 0x04;

    private const byte GeneralFailure = 0x01;
    private const byte CommandNotSupported = 0x07;
    private const byte AddressTypeNotSupported = 0x08;

    // The version, the command, a zero and the type of the address.
    private const int HeadLength = 4;
    private const int PortLength = sizeof(ushort);
    private const int MaxShownLength = 32;

    // Returns the target of the CONNECT, whose reply is then the caller's. It throws an SshForwardException for a program that
    // sent something else, once that has its answer, and an EndOfStreamException for one that left before its request was
    // whole.
    public static async Task<SshForwardAddress> ReadRequestAsync(Stream client, CancellationToken cancellationToken)
    {
        // The longest read is a name of 255 bytes with the port behind it.
        byte[] buffer = new byte[byte.MaxValue + PortLength];
        try
        {
            await ReadMethodsAsync(client, buffer, cancellationToken).ConfigureAwait(false);
            return await ReadConnectAsync(client, buffer, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException e) when (e is not (RemoteException or EndOfStreamException))
        {
            // A program that resets its connection has left as well.
            throw new EndOfStreamException("The program reset its connection before its request was whole.", e);
        }
    }

    // The reply to a CONNECT: 0 for a connection that is open. It names no address, for only BIND and UDP have a use for one.
    public static void WriteReply(Span<byte> tenBytes, byte code)
    {
        tenBytes = tenBytes[..ReplyLength];
        tenBytes.Clear();
        tenBytes[0] = Version;
        tenBytes[1] = code;
        tenBytes[3] = Ipv4;
    }

    private static async Task ReadMethodsAsync(Stream client, byte[] buffer, CancellationToken cancellationToken)
    {
        await client.ReadExactlyAsync(buffer.AsMemory(0, 1), cancellationToken).ConfigureAwait(false);
        if (buffer[0] != Version)
        {
            // It gets no answer: what speaks another protocol would not understand one of this.
            throw Unusable(DescribeStart(buffer[0]));
        }

        await client.ReadExactlyAsync(buffer.AsMemory(0, 1), cancellationToken).ConfigureAwait(false);
        int count = buffer[0];
        await client.ReadExactlyAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
        if (!buffer.AsSpan(0, count).Contains(NoLogin))
        {
            string methods = RemoteText.Escape(Convert.ToHexString(buffer.AsSpan(0, count)), MaxShownLength);
            byte[] refusal = [Version, NoneAcceptable];
            throw await RefuseAsync(
                    client,
                    refusal,
                    count == 0 ? "it names no login method" : $"it insists on a login, by one of the methods {methods}",
                    cancellationToken
                )
                .ConfigureAwait(false);
        }

        byte[] answer = [Version, NoLogin];
        await client.WriteAsync(answer, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<SshForwardAddress> ReadConnectAsync(
        Stream client,
        byte[] buffer,
        CancellationToken cancellationToken
    )
    {
        await client.ReadExactlyAsync(buffer.AsMemory(0, HeadLength), cancellationToken).ConfigureAwait(false);
        byte command = buffer[1];
        byte type = buffer[3];
        if (buffer[0] != Version || buffer[2] != 0)
        {
            string head = Convert.ToHexString(buffer.AsSpan(0, HeadLength));
            throw await RefuseAsync(client, Reply(GeneralFailure), $"its head {head} is malformed", cancellationToken)
                .ConfigureAwait(false);
        }

        int length;
        switch (type)
        {
            case Ipv4:
                length = 4;
                break;
            case Ipv6:
                length = 16;
                break;
            case Name:
                await client.ReadExactlyAsync(buffer.AsMemory(0, 1), cancellationToken).ConfigureAwait(false);
                length = buffer[0];
                break;
            default:
                throw await RefuseAsync(
                        client,
                        Reply(AddressTypeNotSupported),
                        string.Create(CultureInfo.InvariantCulture, $"its target has the unknown address type 0x{type:X2}"),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
        }

        // The request is read to its end before it is refused: a connection that is closed with bytes unread is reset, and a
        // reset can overtake the answer.
        await client.ReadExactlyAsync(buffer.AsMemory(0, length + PortLength), cancellationToken).ConfigureAwait(false);
        if (command != Connect)
        {
            throw await RefuseAsync(client, Reply(CommandNotSupported), DescribeCommand(command), cancellationToken)
                .ConfigureAwait(false);
        }

        int port = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(length));
        if (ReadTarget(type, buffer.AsSpan(0, length), port, out string fault) is not { } target)
        {
            throw await RefuseAsync(client, Reply(GeneralFailure), fault, cancellationToken).ConfigureAwait(false);
        }

        return target;
    }

    // Null, and what is wrong with it, for a target that no forward can connect to.
    private static SshForwardAddress? ReadTarget(byte type, ReadOnlySpan<byte> address, int port, out string fault)
    {
        if (port == 0)
        {
            fault = "the port of its target is 0";
            return null;
        }

        // A byte beyond US-ASCII becomes a question mark, which no host holds.
        string host = type == Name ? Encoding.ASCII.GetString(address) : new IPAddress(address).ToString();
        try
        {
            fault = "";
            return SshForwardAddress.Tcp(host, port);
        }
        catch (ArgumentException)
        {
            fault = $"its target \"{RemoteText.EscapeShort(address)}\" is neither a host name nor an address";
            return null;
        }
    }

    // Sends the answer and returns what to throw.
    private static async Task<SshForwardException> RefuseAsync(
        Stream client,
        byte[] answer,
        string what,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await client.WriteAsync(answer, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException e) when (e is not RemoteException)
        {
            // The program left without its answer, which makes no difference to what it sent.
        }

        return Unusable(what);
    }

    private static byte[] Reply(byte code)
    {
        byte[] reply = new byte[ReplyLength];
        WriteReply(reply, code);
        return reply;
    }

    private static SshForwardException Unusable(string what) =>
        new($"A program sent the forward no usable SOCKS5 request: {what}.", SshForwardError.UnusableRequest, isTransient: false);

    private static string DescribeStart(byte first)
    {
        string habit = first switch
        {
            0x04 => ", as SOCKS4 does",
            >= (byte)'A' and <= (byte)'Z' => ", as HTTP does",
            _ => "",
        };
        return string.Create(CultureInfo.InvariantCulture, $"it starts with the byte 0x{first:X2}{habit}");
    }

    private static string DescribeCommand(byte command) =>
        command switch
        {
            Bind => "it asks for BIND, and only CONNECT is served",
            UdpAssociate => "it asks for UDP ASSOCIATE, and only CONNECT is served",
            _ => string.Create(CultureInfo.InvariantCulture, $"it asks for the unknown command 0x{command:X2}"),
        };
}
