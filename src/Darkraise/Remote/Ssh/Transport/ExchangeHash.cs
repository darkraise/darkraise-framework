using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Remote.Ssh.Transport;

// H, the hash of everything the two sides said in an exchange (RFC 4253 section 8, RFC 5656 section 4). The server signs it, so
// nobody on the path can change what was offered, and the first one of a connection names the session.
[Experimental("DRREMOTE001")]
internal static class ExchangeHash
{
    // The lines are the bytes that crossed the wire, without their line ends, and the KEXINITs the whole messages. The hash
    // fields and the secret come from the method, encoded already.
    public static byte[] Compute(
        HashAlgorithmName hash,
        ReadOnlySpan<byte> clientLine,
        ReadOnlySpan<byte> serverLine,
        ReadOnlySpan<byte> clientKexInit,
        ReadOnlySpan<byte> serverKexInit,
        ReadOnlySpan<byte> hostKey,
        ReadOnlySpan<byte> hashFields,
        ReadOnlySpan<byte> secret
    )
    {
        using IncrementalHash hasher = IncrementalHash.CreateHash(hash);
        AppendString(hasher, clientLine);
        AppendString(hasher, serverLine);
        AppendString(hasher, clientKexInit);
        AppendString(hasher, serverKexInit);
        AppendString(hasher, hostKey);
        hasher.AppendData(hashFields);
        hasher.AppendData(secret);
        return hasher.GetHashAndReset();
    }

    private static void AppendString(IncrementalHash hasher, ReadOnlySpan<byte> value)
    {
        Span<byte> length = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteInt32BigEndian(length, value.Length);
        hasher.AppendData(length);
        hasher.AppendData(value);
    }
}
