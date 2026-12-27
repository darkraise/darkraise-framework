using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Darkraise.Remote;
using Darkraise.Remote.Cryptography;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

public sealed class DiffieHellmanExchangeTests
{
    // SSH_MSG_KEXDH_INIT and SSH_MSG_KEXDH_REPLY (RFC 4253 section 8).
    private const byte KexdhInit = 30;
    private const byte KexdhReply = 31;

    private static readonly RemoteEndpoint Endpoint = new("host.test", 22);

    // The group and the hash of each name: RFC 8268 section 3, and RFC 4253 section 8.1 for the one with SHA-1.
    [Theory]
    [InlineData(SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1, 2048, "SHA1", 20)]
    [InlineData(SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha256, 2048, "SHA256", 32)]
    [InlineData(SshKeyExchangeAlgorithm.DiffieHellmanGroup16Sha512, 4096, "SHA512", 64)]
    [InlineData(SshKeyExchangeAlgorithm.DiffieHellmanGroup18Sha512, 8192, "SHA512", 64)]
    public void Both_sides_reach_one_secret_one_hash_and_the_same_keys(
        SshKeyExchangeAlgorithm algorithm,
        int bits,
        string hash,
        int hashSize
    )
    {
        BigInteger prime = PrimeOf(bits);
        BigInteger serverExponent = 0xB0B5;
        using KeyExchangeMethod method = KeyExchangeMethod.Create(algorithm);
        BigInteger clientValue = Start(method);
        BigInteger serverValue = BigInteger.ModPow(2, serverExponent, prime);
        using var output = new WireBuffer();

        bool isDone = method.Receive(FiniteFieldServer.Reply(KexdhReply, serverValue), output, Endpoint);

        Assert.True(isDone);
        Assert.Equal(0, output.Length);
        Assert.True(clientValue > 1 && clientValue < prime - 1);
        Assert.Equal("the host key"u8, method.HostKey.ToArray());
        Assert.Equal("the signature"u8, method.Signature.ToArray());
        byte[] hashFields = [.. FiniteFieldServer.Mpint(clientValue), .. FiniteFieldServer.Mpint(serverValue)];
        Assert.Equal(hashFields, method.HashFields.ToArray());
        byte[] secret = FiniteFieldServer.Mpint(BigInteger.ModPow(clientValue, serverExponent, prime));
        Assert.Equal(secret, method.Secret.ToArray());
        FiniteFieldServer.RequireHashAndKeys(method, new HashAlgorithmName(hash), hashSize, hashFields, secret);
    }

    // RFC 4251 section 5 forbids a zero byte that a number does not need. A server that sends some all the same means the same
    // number, and hashes it as it should have written it.
    [Fact]
    public void A_server_value_counts_without_the_zero_bytes_in_front_of_it()
    {
        BigInteger prime = PrimeOf(2048);
        foreach (bool hasTopBit in new[] { true, false })
        {
            BigInteger serverValue = 4;
            while ((serverValue.GetBitLength() == 2048) != hasTopBit)
            {
                serverValue = serverValue * 2 % prime;
            }

            using KeyExchangeMethod method = KeyExchangeMethod.Create(SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha256);
            BigInteger clientValue = Start(method);
            byte[] padded = [0, 0, 0, .. FiniteFieldServer.Content(serverValue)];
            using var output = new WireBuffer();

            Assert.True(method.Receive(FiniteFieldServer.Reply(KexdhReply, padded), output, Endpoint));

            byte[] hashFields = [.. FiniteFieldServer.Mpint(clientValue), .. FiniteFieldServer.Mpint(serverValue)];
            Assert.Equal(hashFields, method.HashFields.ToArray());
        }
    }

    // K is an mpint: the zero bytes in front of it are dropped, and a top bit that is set gets one before it. The server's
    // exponent goes up by one until the secret has the length that is wanted.
    [Fact]
    public void A_secret_is_an_mpint_whatever_it_starts_with()
    {
        BigInteger prime = PrimeOf(2048);
        (long Least, long Most)[] lengths = [(2048, 2048), (2041, 2047), (2040, 2040), (1, 2039)];
        foreach ((long least, long most) in lengths)
        {
            using KeyExchangeMethod method = KeyExchangeMethod.Create(SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha256);
            BigInteger clientValue = Start(method);
            BigInteger serverValue = 2;
            BigInteger secret = clientValue;
            while (secret.GetBitLength() < least || secret.GetBitLength() > most)
            {
                serverValue = serverValue * 2 % prime;
                secret = secret * clientValue % prime;
            }

            using var output = new WireBuffer();
            Assert.True(method.Receive(FiniteFieldServer.Reply(KexdhReply, serverValue), output, Endpoint));

            Assert.Equal(FiniteFieldServer.Mpint(secret), method.Secret.ToArray());
        }
    }

    // RFC 8268 section 4: 1 < f < p - 1. A code of 3 is SSH_DISCONNECT_KEY_EXCHANGE_FAILED (RFC 4253 section 11.1), and 2 a
    // protocol error, which a negative number is.
    [Fact]
    public void A_server_value_that_is_no_number_of_the_group_ends_the_exchange()
    {
        BigInteger prime = PrimeOf(2048);
        (string Name, byte[] Value, int Code)[] rows =
        [
            ("0", [], 3),
            ("0 in a byte", [0], 3),
            ("1", [1], 3),
            ("1 behind zero bytes", [0, 0, 1], 3),
            ("p - 1", FiniteFieldServer.Content(prime - 1), 3),
            ("p", FiniteFieldServer.Content(prime), 3),
            ("p + 1", FiniteFieldServer.Content(prime + 1), 3),
            ("a number with a byte too many", FiniteFieldServer.Content((BigInteger.One << 2056) + 2), 3),
            ("a negative number", [0x80], 2),
        ];
        List<string> failing = [];
        foreach ((string name, byte[] value, int code) in rows)
        {
            using KeyExchangeMethod method = KeyExchangeMethod.Create(SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha256);
            _ = Start(method);
            using var output = new WireBuffer();

            Exception? error = Record.Exception(() =>
                method.Receive(FiniteFieldServer.Reply(KexdhReply, value), output, Endpoint)
            );

            if (error is not RemoteProtocolException refused || refused.CodeToSend != code || refused.Endpoint != Endpoint)
            {
                failing.Add($"{name}: {error?.Message ?? "taken"}");
            }

            Assert.True(method.HostKey.IsEmpty);
            Assert.Throws<InvalidOperationException>(() => method.Secret.Length);
        }

        Assert.True(failing.Count == 0, string.Join("\n", failing));
    }

    // 31 alone is this method's, once and behind its own message.
    [Fact]
    public void A_message_out_of_its_order_or_a_second_time_ends_the_exchange()
    {
        byte[] reply = FiniteFieldServer.Reply(KexdhReply, 4);
        using KeyExchangeMethod method = KeyExchangeMethod.Create(SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha256);
        using var output = new WireBuffer();

        FiniteFieldServer.RequireRefusal(method, reply, awaited: null);
        _ = Start(method);
        FiniteFieldServer.RequireRefusal(method, reply, awaited: KexdhReply);
        Assert.True(method.Receive(reply, output, Endpoint));
        FiniteFieldServer.RequireRefusal(method, reply, awaited: null);
    }

    [Fact]
    public void A_reply_that_was_refused_cannot_be_sent_again()
    {
        byte[] reply = FiniteFieldServer.Reply(KexdhReply, 4);
        using KeyExchangeMethod method = KeyExchangeMethod.Create(SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha256);
        _ = Start(method);
        using var output = new WireBuffer();

        Assert.Throws<RemoteProtocolException>(() => method.Receive(reply.AsSpan(..^1), output, Endpoint));

        Assert.Throws<RemoteProtocolException>(() => method.Receive(reply, output, Endpoint));
    }

    // The fields are the same behind both of its numbers: 31, and 33 after a group exchange.
    [Theory]
    [InlineData((byte)31)]
    [InlineData((byte)33)]
    public void A_reply_is_read_whole_or_not_at_all(byte number)
    {
        byte[] reply = FiniteFieldServer.Reply(number, [0, 0, 0x81, 7]);

        DiffieHellmanReply read = DiffieHellmanReply.Read(reply);

        Assert.Equal("the host key"u8, read.HostKey.ToArray());
        Assert.Equal(new byte[] { 0x81, 7 }, read.PublicValue.ToArray());
        Assert.Equal("the signature"u8, read.Signature.ToArray());
        for (int length = 0; length <= reply.Length; length++)
        {
            byte[] spoiled = length < reply.Length ? reply[..length] : [.. reply, 0];
            RemoteProtocolException refused = Assert.Throws<RemoteProtocolException>(() =>
            {
                _ = DiffieHellmanReply.Read(spoiled, Endpoint);
            });
            Assert.Equal(Endpoint, refused.Endpoint);
        }
    }

    [Fact]
    public void Every_exchange_has_a_key_of_its_own()
    {
        using KeyExchangeMethod first = KeyExchangeMethod.Create(SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha256);
        using KeyExchangeMethod second = KeyExchangeMethod.Create(SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha256);

        Assert.True(Start(first) != Start(second));
    }

    [Fact]
    public void Dispose_clears_the_exponent_and_the_secret_and_ends_the_use()
    {
        byte[] reply = FiniteFieldServer.Reply(KexdhReply, 4);
        using var output = new WireBuffer();
        var done = new DiffieHellmanExchange(DiffieHellmanGroup.Group14, HashAlgorithmName.SHA256);
        _ = Start(done);
        Assert.True(done.Receive(reply, output, Endpoint));
        byte[] exponent = FiniteFieldServer.ExponentOf(KeyOf(done));
        byte[] secret = FiniteFieldServer.SecretOf(done)!;
        foreach (byte[] array in new[] { exponent, secret })
        {
            // A pinned array, of which no collection makes a copy, counts as the oldest generation from the start.
            Assert.Equal(GC.MaxGeneration, GC.GetGeneration(array));
            Assert.True(array.AsSpan().ContainsAnyExcept((byte)0));
        }

        done.Dispose();
        done.Dispose();

        Assert.False(exponent.AsSpan().ContainsAnyExcept((byte)0));
        Assert.False(secret.AsSpan().ContainsAnyExcept((byte)0));
        Assert.Throws<InvalidOperationException>(() => done.Secret.Length);
        Assert.True(done.HashFields.IsEmpty);

        // A reply must not be answered with an exponent of zeros, whose secret is 1 for every server.
        var waiting = new DiffieHellmanExchange(DiffieHellmanGroup.Group14, HashAlgorithmName.SHA256);
        _ = Start(waiting);
        waiting.Dispose();
        Assert.Throws<ObjectDisposedException>(() => waiting.Receive(reply, output, Endpoint));
    }

    // Starts the exchange and returns e out of its first message, `byte 30, mpint e`.
    private static BigInteger Start(KeyExchangeMethod method)
    {
        using var output = new WireBuffer();
        method.Start(output);
        return FiniteFieldServer.ReadValue(KexdhInit, output.Span);
    }

    // The tests of the group hold its primes against RFC 3526.
    private static BigInteger PrimeOf(int bits)
    {
        DiffieHellmanGroup group = bits switch
        {
            2048 => DiffieHellmanGroup.Group14,
            4096 => DiffieHellmanGroup.Group16,
            _ => DiffieHellmanGroup.Group18,
        };
        BigInteger prime = FiniteFieldServer.Number(group.Modulus);
        Assert.Equal(bits, (int)prime.GetBitLength());
        return prime;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_key")]
    private static extern ref DiffieHellmanExchangeKey KeyOf(DiffieHellmanExchange method);
}
