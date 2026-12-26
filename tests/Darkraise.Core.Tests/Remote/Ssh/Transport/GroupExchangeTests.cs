using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Darkraise.Remote;
using Darkraise.Remote.Cryptography;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// The numbers of the messages are those of RFC 4419 section 5. The moduli are odd numbers of a wanted size and no known primes,
// for both sides reach one secret under any modulus.
public sealed class GroupExchangeTests
{
    private const byte Group = 31;
    private const byte GroupInit = 32;
    private const byte GroupReply = 33;

    private static readonly RemoteEndpoint Endpoint = new("host.test", 22);

    // `byte 34, uint32 min, uint32 n, uint32 max`: 2,048, 3,072 and 8,192.
    [Fact]
    public void The_request_names_the_least_the_wanted_and_the_most_bits()
    {
        using KeyExchangeMethod method = KeyExchangeMethod.Create(SshKeyExchangeAlgorithm.DiffieHellmanGroupExchangeSha256);
        using var output = new WireBuffer();

        method.Start(output);

        Assert.Equal("220000080000000C0000002000", Convert.ToHexString(output.Span));
    }

    // Some servers have one group of 2,048 bits and name it whatever they are asked for.
    [Theory]
    [InlineData(2048, 2)]
    [InlineData(3072, 5)]
    public void Both_sides_reach_one_secret_one_hash_and_the_same_keys(int bits, int generator)
    {
        BigInteger modulus = ModulusOf(bits);
        BigInteger serverExponent = 0xB0B5;
        BigInteger serverValue = BigInteger.ModPow(generator, serverExponent, modulus);
        using KeyExchangeMethod method = Start();
        using var output = new WireBuffer();

        Assert.False(method.Receive(GroupOf(modulus, generator), output, Endpoint));

        BigInteger clientValue = FiniteFieldServer.ReadValue(GroupInit, output.Span);
        Assert.True(clientValue > 1 && clientValue < modulus - 1);
        Assert.Throws<InvalidOperationException>(() => method.Secret.Length);
        output.Reset();

        Assert.True(method.Receive(FiniteFieldServer.Reply(GroupReply, serverValue), output, Endpoint));

        Assert.Equal(0, output.Length);
        Assert.Equal("the host key"u8, method.HostKey.ToArray());
        Assert.Equal("the signature"u8, method.Signature.ToArray());
        byte[] hashFields = HashFields(modulus, generator, clientValue, serverValue);
        Assert.Equal(hashFields, method.HashFields.ToArray());
        byte[] secret = FiniteFieldServer.Mpint(BigInteger.ModPow(clientValue, serverExponent, modulus));
        Assert.Equal(secret, method.Secret.ToArray());
        FiniteFieldServer.RequireHashAndKeys(method, HashAlgorithmName.SHA256, 32, hashFields, secret);
    }

    // The server signs what it should have written, so the hash takes each number as RFC 4251 section 5 encodes it.
    [Fact]
    public void The_numbers_of_the_server_count_without_the_zero_bytes_in_front_of_them()
    {
        BigInteger modulus = ModulusOf(2048);
        byte[] group =
        [
            Group,
            .. FiniteFieldServer.Prefixed([0, 0, .. FiniteFieldServer.Content(modulus)]),
            .. FiniteFieldServer.Prefixed([0, 0, 0, 5]),
        ];
        using KeyExchangeMethod method = Start();
        using var output = new WireBuffer();

        Assert.False(method.Receive(group, output, Endpoint));
        BigInteger clientValue = FiniteFieldServer.ReadValue(GroupInit, output.Span);
        Assert.True(method.Receive(FiniteFieldServer.Reply(GroupReply, [0, 0, 25]), output, Endpoint));

        Assert.Equal(HashFields(modulus, 5, clientValue, 25), method.HashFields.ToArray());
    }

    // The modulus is odd and has as many bits as were asked for, and 1 < g < p - 1.
    [Fact]
    public void A_group_is_taken_within_its_bounds()
    {
        BigInteger least = (BigInteger.One << 2047) + 1;
        BigInteger most = (BigInteger.One << 8192) - 1;
        (string Name, BigInteger Modulus, BigInteger Generator, int Bits, bool IsTaken)[] rows =
        [
            ("the smallest", least, 2, 2048, true),
            ("the largest", most, 2, 8192, true),
            ("a bit too few", least - 2, 2, 2047, false),
            ("a bit too many", most + 2, 2, 8193, false),
            ("an even one", least + 1, 2, 2048, false),
            ("nothing", 0, 2, 0, false),
            ("the generator 0", least, 0, 2048, false),
            ("the generator 1", least, 1, 2048, false),
            ("the generator p - 2", least, least - 2, 2048, true),
            ("the generator p - 1", least, least - 1, 2048, false),
            ("the generator p", least, least, 2048, false),
            ("the generator p + 1", least, least + 1, 2048, false),
            ("a generator that is longer than p", least, BigInteger.One << 2048, 2048, false),
        ];
        List<string> failing = [];
        foreach ((string name, BigInteger modulus, BigInteger generator, int bits, bool isTaken) in rows)
        {
            byte[] message = GroupOf(modulus, generator);
            DiffieHellmanGroup? group = null;
            Exception? error = Record.Exception(() =>
            {
                group = GroupExchange.ReadGroup(message, Endpoint);
            });

            // A private key as long as the modulus: a server that has picked a prime for it could work out a short one from e
            // (RFC 4419 section 7).
            bool isRight = isTaken
                ? group is not null
                    && group.ModulusSize == bits / 8
                    && group.PrivateKeySize == bits / 8
                    && FiniteFieldServer.Number(group.Modulus) == modulus
                    && FiniteFieldServer.Number(group.Generator) == generator
                : error is RemoteProtocolException { CodeToSend: 3 } refused
                    && refused.Endpoint == Endpoint
                    && refused.Message.Contains($" {bits} bits", StringComparison.Ordinal)
                    && refused.Message.Contains("2048 to 8192 bits", StringComparison.Ordinal);
            if (!isRight)
            {
                failing.Add($"{name}: {error?.Message ?? "taken"}");
            }
        }

        Assert.True(failing.Count == 0, string.Join("\n", failing));
    }

    [Fact]
    public void A_group_is_read_whole_or_not_at_all()
    {
        byte[] message = GroupOf(ModulusOf(2048), 2);
        List<byte[]> wrong =
        [
            [.. message, 0],
        ];
        for (int length = 0; length < message.Length; length++)
        {
            wrong.Add(message[..length]);
        }

        // Negative numbers: the modulus without the zero byte that its top bit needs, and a generator of -128.
        byte[] modulus = FiniteFieldServer.Content(ModulusOf(2048));
        byte[] signed = FiniteFieldServer.Prefixed(modulus.AsSpan(1));
        wrong.Add([Group, .. signed, .. FiniteFieldServer.Mpint(2)]);
        wrong.Add([Group, .. FiniteFieldServer.Prefixed(modulus), .. FiniteFieldServer.Prefixed([0x80])]);

        Assert.All(
            wrong,
            bytes =>
            {
                RemoteProtocolException refused = Assert.Throws<RemoteProtocolException>(() =>
                    GroupExchange.ReadGroup(bytes, Endpoint)
                );
                Assert.Equal(Endpoint, refused.Endpoint);
            }
        );
    }

    [Fact]
    public void A_group_that_was_refused_leaves_nothing_to_send_and_cannot_be_replaced()
    {
        using KeyExchangeMethod method = Start();
        using var output = new WireBuffer();

        Assert.Throws<RemoteProtocolException>(() => method.Receive(GroupOf(ModulusOf(2047), 2), output, Endpoint));
        Assert.Throws<RemoteProtocolException>(() => method.Receive(GroupOf(ModulusOf(2048), 2), output, Endpoint));

        Assert.Equal(0, output.Length);
    }

    // The server has two messages here, each with a turn of its own: 31 names the group, and only 33 ends the exchange.
    [Fact]
    public void A_message_out_of_its_order_or_a_second_time_ends_the_exchange()
    {
        byte[] group = GroupOf(ModulusOf(2048), 2);
        byte[] reply = FiniteFieldServer.Reply(GroupReply, 4);
        using KeyExchangeMethod method = KeyExchangeMethod.Create(SshKeyExchangeAlgorithm.DiffieHellmanGroupExchangeSha256);
        using var output = new WireBuffer();

        RequireRefusal(null);
        method.Start(output);
        RequireRefusal(Group);
        Assert.False(method.Receive(group, output, Endpoint));
        RequireRefusal(GroupReply);
        Assert.True(method.Receive(reply, output, Endpoint));
        RequireRefusal(null);

        void RequireRefusal(byte? awaited)
        {
            FiniteFieldServer.RequireRefusal(method, group, awaited);
            FiniteFieldServer.RequireRefusal(method, reply, awaited);
        }
    }

    // RFC 4419 section 3: neither f nor K may be a number that somebody else knows. A modulus of the server's may have numbers
    // whose powers are few. Here p is the square of a and f is a, so that every power of f from the second on is 0.
    [Fact]
    public void A_server_value_that_gives_the_secret_away_ends_the_exchange()
    {
        BigInteger modulus = ModulusOf(2048);
        BigInteger root = (BigInteger.One << 1024) - 1;
        (string Name, BigInteger Modulus, BigInteger Value)[] rows =
        [
            ("0", modulus, 0),
            ("1", modulus, 1),
            ("p - 1", modulus, modulus - 1),
            ("p", modulus, modulus),
            ("a root of 0", root * root, root),
        ];
        List<string> failing = [];
        foreach ((string name, BigInteger p, BigInteger value) in rows)
        {
            using KeyExchangeMethod method = Start();
            using var output = new WireBuffer();
            Assert.False(method.Receive(GroupOf(p, 2), output, Endpoint));

            Exception? error = Record.Exception(() =>
                method.Receive(FiniteFieldServer.Reply(GroupReply, value), output, Endpoint)
            );

            if (error is not RemoteProtocolException { CodeToSend: 3 } refused || refused.Endpoint != Endpoint)
            {
                failing.Add($"{name}: {error?.Message ?? "taken"}");
            }

            Assert.True(method.HostKey.IsEmpty);
            Assert.Throws<InvalidOperationException>(() => method.Secret.Length);
        }

        Assert.True(failing.Count == 0, string.Join("\n", failing));
    }

    [Fact]
    public void Every_exchange_has_a_key_of_its_own()
    {
        byte[] group = GroupOf(ModulusOf(2048), 2);
        using KeyExchangeMethod first = Start();
        using KeyExchangeMethod second = Start();
        using var firstOutput = new WireBuffer();
        using var secondOutput = new WireBuffer();

        Assert.False(first.Receive(group, firstOutput, Endpoint));
        Assert.False(second.Receive(group, secondOutput, Endpoint));

        Assert.NotEqual(firstOutput.Span.ToArray(), secondOutput.Span.ToArray());
    }

    [Fact]
    public void Dispose_clears_the_exponent_and_the_secret_and_ends_the_use()
    {
        byte[] group = GroupOf(ModulusOf(2048), 2);
        byte[] reply = FiniteFieldServer.Reply(GroupReply, 4);
        using var output = new WireBuffer();
        GroupExchange done = Start();
        Assert.False(done.Receive(group, output, Endpoint));
        Assert.True(done.Receive(reply, output, Endpoint));
        GroupExchange named = Start();
        Assert.False(named.Receive(group, output, Endpoint));
        GroupExchange started = Start();
        byte[] exponent = FiniteFieldServer.ExponentOf(KeyOf(done)!);
        byte[] otherExponent = FiniteFieldServer.ExponentOf(KeyOf(named)!);
        byte[] secret = FiniteFieldServer.SecretOf(done)!;
        byte[][] arrays = [exponent, otherExponent, secret];
        foreach (byte[] array in arrays)
        {
            // A pinned array, of which no collection makes a copy, counts as the oldest generation from the start.
            Assert.Equal(GC.MaxGeneration, GC.GetGeneration(array));
            Assert.True(array.AsSpan().ContainsAnyExcept((byte)0));
        }

        // All of the exponent is random, and it has as many bytes as the modulus.
        Assert.Equal(256, exponent.Length);
        Assert.NotEqual(new byte[16], exponent[..16]);
        Assert.NotEqual(new byte[16], exponent[^16..]);

        done.Dispose();
        done.Dispose();
        named.Dispose();
        started.Dispose();

        Assert.All(arrays, array => Assert.False(array.AsSpan().ContainsAnyExcept((byte)0)));
        Assert.Throws<InvalidOperationException>(() => done.Secret.Length);
        Assert.True(done.HashFields.IsEmpty);

        // Neither is a reply answered with an exponent of zeros, nor is a key made that nobody would clear.
        Assert.Throws<ObjectDisposedException>(() => named.Receive(reply, output, Endpoint));
        Assert.Throws<ObjectDisposedException>(() => started.Receive(group, output, Endpoint));
        Assert.Null(KeyOf(started));
    }

    // An exchange that has asked for a group.
    private static GroupExchange Start()
    {
        var method = new GroupExchange(HashAlgorithmName.SHA256);
        using var output = new WireBuffer();
        method.Start(output);
        return method;
    }

    // An odd number of so many bits.
    private static BigInteger ModulusOf(int bits) => (BigInteger.One << bits) - (BigInteger.One << (bits / 2)) - 1;

    // `mpint p, mpint g`.
    private static byte[] GroupOf(BigInteger modulus, BigInteger generator) =>
        [Group, .. FiniteFieldServer.Mpint(modulus), .. FiniteFieldServer.Mpint(generator)];

    // `uint32 min, uint32 n, uint32 max, mpint p, mpint g, mpint e, mpint f`.
    private static byte[] HashFields(BigInteger modulus, BigInteger generator, BigInteger clientValue, BigInteger serverValue) =>
        [
            .. Convert.FromHexString("0000080000000C0000002000"),
            .. FiniteFieldServer.Mpint(modulus),
            .. FiniteFieldServer.Mpint(generator),
            .. FiniteFieldServer.Mpint(clientValue),
            .. FiniteFieldServer.Mpint(serverValue),
        ];

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_key")]
    private static extern ref DiffieHellmanExchangeKey? KeyOf(GroupExchange method);
}
