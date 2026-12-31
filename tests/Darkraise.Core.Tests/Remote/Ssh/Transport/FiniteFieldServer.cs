using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// The server's half of a finite-field exchange as RFC 4253 sections 7.2 and 8 and RFC 4419 section 3 write it down, over the
// platform's big numbers and hashes. It shares nothing with the methods that are held against it.
internal static class FiniteFieldServer
{
    private const int LongestKey = 64;

    private static readonly RemoteEndpoint Endpoint = new("host.test", 22);

    public static BigInteger Number(ReadOnlySpan<byte> bigEndian) => new(bigEndian, isUnsigned: true, isBigEndian: true);

    // What an mpint has behind its length (RFC 4251 section 5): two's complement with the most significant byte first, in as few
    // bytes as it takes, which is none for zero.
    public static byte[] Content(BigInteger number) => number.IsZero ? [] : number.ToByteArray(isBigEndian: true);

    public static byte[] Mpint(BigInteger number) => Prefixed(Content(number));

    public static byte[] Prefixed(ReadOnlySpan<byte> value)
    {
        byte[] bytes = new byte[4 + value.Length];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value.Length);
        value.CopyTo(bytes.AsSpan(4));
        return bytes;
    }

    // `string K_S, mpint f, string signature`.
    public static byte[] Reply(byte number, BigInteger serverValue) => Reply(number, Content(serverValue));

    public static byte[] Reply(byte number, byte[] serverValue) =>
        [number, .. Prefixed("the host key"u8), .. Prefixed(serverValue), .. Prefixed("the signature"u8)];

    // The number in a message of the client's that has nothing else, which is encoded as RFC 4251 asks.
    public static BigInteger ReadValue(byte number, ReadOnlySpan<byte> message)
    {
        BigInteger value = Number(message[5..]);
        byte[] expected = [number, .. Mpint(value)];
        Assert.Equal(expected, message.ToArray());
        return value;
    }

    // H is one hash over everything that was said. A key is HASH(K || H || letter || session id), here with H as the session id,
    // and goes on with HASH(K || H || all bytes so far); with SHA-1 the longest takes four of them.
    public static void RequireHashAndKeys(
        KeyExchangeMethod method,
        HashAlgorithmName hash,
        int hashSize,
        byte[] hashFields,
        byte[] secret
    )
    {
        byte[] clientLine = [.. "SSH-2.0-client"u8];
        byte[] serverLine = [.. "SSH-2.0-server"u8];
        byte[] clientKexInit = [.. Enumerable.Repeat((byte)20, 300)];
        byte[] serverKexInit = [.. Enumerable.Repeat((byte)21, 200)];
        byte[] everything =
        [
            .. Prefixed(clientLine),
            .. Prefixed(serverLine),
            .. Prefixed(clientKexInit),
            .. Prefixed(serverKexInit),
            .. Prefixed("the host key"u8),
            .. hashFields,
            .. secret,
        ];
        byte[] expected = CryptographicOperations.HashData(hash, everything);

        byte[] exchangeHash = ExchangeHash.Compute(
            method.Hash,
            clientLine,
            serverLine,
            clientKexInit,
            serverKexInit,
            method.HostKey.Span,
            method.HashFields,
            method.Secret
        );

        Assert.Equal(hash, method.Hash);
        Assert.Equal(hashSize, exchangeHash.Length);
        Assert.Equal(expected, exchangeHash);
        foreach (char letter in "ABCDEF")
        {
            byte[] input = [.. secret, .. expected, (byte)letter, .. expected];
            byte[] bytes = CryptographicOperations.HashData(hash, input);
            while (bytes.Length < LongestKey)
            {
                input = [.. secret, .. expected, .. bytes];
                bytes = [.. bytes, .. CryptographicOperations.HashData(hash, input)];
            }

            byte[] key = new byte[LongestKey];
            KeyDerivation.Derive(method.Hash, method.Secret, exchangeHash, exchangeHash, letter, key);
            Assert.Equal(bytes[..LongestKey], key);
        }
    }

    // Gives the method the message under every number of a key exchange but the awaited one, then with the number zero and then
    // without a number at all. Each is a breach of the protocol, and leaves nothing to be sent.
    public static void RequireRefusal(KeyExchangeMethod method, byte[] message, byte? awaited)
    {
        List<byte[]> messages =
        [
            [],
            [0, .. message[1..]],
        ];
        for (byte other = 30; other <= 49; other++)
        {
            if (other != awaited)
            {
                messages.Add([other, .. message[1..]]);
            }
        }

        List<string> failing = [];
        using var output = new WireBuffer();
        foreach (byte[] wrong in messages)
        {
            Exception? error = Record.Exception(() => method.Receive(wrong, output, Endpoint));
            if (error is not RemoteProtocolException { CodeToSend: 3 } refused || refused.Endpoint != Endpoint)
            {
                string name = wrong is [byte number, ..] ? $"{number}" : "no number";
                failing.Add($"{name}: {error?.Message ?? "taken"}");
            }
        }

        Assert.True(failing.Count == 0, string.Join("\n", failing));
        Assert.Equal(0, output.Length);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_privateKey")]
    public static extern ref byte[] ExponentOf(DiffieHellmanExchangeKey key);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_secret")]
    public static extern ref byte[]? SecretOf(KeyExchangeMethod method);
}
