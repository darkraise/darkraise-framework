using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Remote.Ssh.Transport;

// SSH_MSG_KEXINIT (RFC 4253 section 7.1): 16 random bytes, ten name-lists, whether a guessed key exchange packet follows, and a
// number reserved for the future, which is sent as 0 and not looked at.
[Experimental("DRREMOTE001")]
internal sealed class KexInit
{
    private const int CookieSize = 16;

    private KexInit(byte[] payload, KexLists lists, bool firstPacketFollows)
    {
        Payload = payload;
        Lists = lists;
        FirstPacketFollows = firstPacketFollows;
    }

    // The whole message from its number on, as the exchange hash takes it. It is kept as it was sent, so a name that Lists
    // leaves out is still in the hash.
    public ReadOnlyMemory<byte> Payload { get; }

    public KexLists Lists { get; }

    // The sender has guessed the method, and its first packet for it stands behind this message.
    public bool FirstPacketFollows { get; }

    public static KexInit Create(KexLists lists, bool firstPacketFollows = false)
    {
        // The cookie is new each time: it keeps either side from choosing the exchange hash alone.
        Span<byte> cookie = stackalloc byte[CookieSize];
        RandomNumberGenerator.Fill(cookie);
        using var message = new WireBuffer(1024);
        message.WriteByte(SshMessage.KexInit);
        message.WriteBytes(cookie);
        message.WriteNameList(lists.KeyExchanges);
        message.WriteNameList(lists.HostKeys);
        message.WriteNameList(lists.CiphersToServer);
        message.WriteNameList(lists.CiphersToClient);
        message.WriteNameList(lists.MacsToServer);
        message.WriteNameList(lists.MacsToClient);
        message.WriteNameList(lists.CompressionToServer);
        message.WriteNameList(lists.CompressionToClient);
        message.WriteNameList([]);
        message.WriteNameList([]);
        message.WriteBoolean(firstPacketFollows);
        message.WriteUInt32(0);
        return new KexInit(message.Span.ToArray(), lists, firstPacketFollows);
    }

    public static KexInit Read(ReadOnlySpan<byte> payload, RemoteLimits limits, RemoteEndpoint? endpoint = null)
    {
        int maxLength = limits.MaxNameListLength;
        var reader = new WireReader(payload, "KEXINIT", endpoint);
        _ = reader.ReadByte();
        _ = reader.ReadBytes(CookieSize);

        // The initializers run in the order of the text, which is the order on the wire.
        var lists = new KexLists
        {
            KeyExchanges = reader.ReadNameList(maxLength),
            HostKeys = reader.ReadNameList(maxLength),
            CiphersToServer = reader.ReadNameList(maxLength),
            CiphersToClient = reader.ReadNameList(maxLength),
            MacsToServer = reader.ReadNameList(maxLength),
            MacsToClient = reader.ReadNameList(maxLength),
            CompressionToServer = reader.ReadNameList(maxLength),
            CompressionToClient = reader.ReadNameList(maxLength),
        };
        _ = reader.ReadNameList(maxLength);
        _ = reader.ReadNameList(maxLength);
        bool firstPacketFollows = reader.ReadBoolean();
        _ = reader.ReadUInt32();
        reader.ExpectEnd();
        return new KexInit(payload.ToArray(), lists, firstPacketFollows);
    }
}
