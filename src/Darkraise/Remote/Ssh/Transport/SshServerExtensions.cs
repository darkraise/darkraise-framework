using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Transport;

// What a server announced in an EXT_INFO (RFC 8308). A later message replaces an earlier one as a whole, so this never changes.
[Experimental("DRREMOTE001")]
internal sealed record SshServerExtensions
{
    // Nothing was announced.
    public static SshServerExtensions None { get; } = new();

    // server-sig-algs: the algorithms a login key may sign with. Null when the server did not say, which means nothing: it may
    // still take them (RFC 8308 section 3.1).
    public IReadOnlyList<string>? SignatureAlgorithms { get; init; }

    // The message is its number, uint32 count, and so often `string name, string value`. A value may hold any bytes, and a name
    // that is not known here is passed over with its value. The count sizes nothing: each entry has to be there.
    public static SshServerExtensions Read(ReadOnlySpan<byte> payload, RemoteLimits limits, RemoteEndpoint? endpoint)
    {
        var reader = new WireReader(payload, "EXT_INFO", endpoint);
        _ = reader.ReadByte();
        string[]? signatureAlgorithms = null;
        for (uint left = reader.ReadUInt32(); left > 0; left--)
        {
            if (reader.ReadString().SequenceEqual("server-sig-algs"u8))
            {
                signatureAlgorithms = reader.ReadNameList(limits.MaxNameListLength);
            }
            else
            {
                _ = reader.ReadString();
            }
        }

        reader.ExpectEnd();
        return new SshServerExtensions { SignatureAlgorithms = signatureAlgorithms };
    }
}
