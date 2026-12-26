using System.Diagnostics;
using System.Numerics;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Tests.Remote.Cryptography;

public sealed class DiffieHellmanGroupTests(ITestOutputHelper output)
{
    private static readonly (int Number, DiffieHellmanGroup Group, int Bits)[] Groups =
    [
        (14, DiffieHellmanGroup.Group14, 2048),
        (16, DiffieHellmanGroup.Group16, 4096),
        (18, DiffieHellmanGroup.Group18, 8192),
    ];

    private readonly Random _random = new(4419);

    [Fact]
    public void The_groups_are_those_of_rfc_3526()
    {
        foreach ((_, DiffieHellmanGroup group, int bits) in Groups)
        {
            Assert.Equal(bits / 8, group.ModulusSize);
            Assert.Equal(Rfc3526.Bytes(Rfc3526.Prime(bits), bits / 8), group.Modulus);
            Assert.Equal(new byte[] { 2 }, group.Generator);
        }
    }

    // NIST SP 800-56A, table 25, gives the groups 112, 152 and 200 bits of strength, and an exponent needs twice that. RFC
    // 3526 rates group 18 up to 310 bits, enough for a 256-bit key, so its exponent has the 512 bits such a key needs.
    [Fact]
    public void A_private_key_is_random_and_twice_as_long_as_the_group_is_strong()
    {
        (DiffieHellmanGroup Group, int LeastBits)[] rows =
        [
            (DiffieHellmanGroup.Group14, 224),
            (DiffieHellmanGroup.Group16, 304),
            (DiffieHellmanGroup.Group18, 512),
        ];
        foreach ((DiffieHellmanGroup group, int leastBits) in rows)
        {
            Assert.InRange(8 * group.PrivateKeySize, leastBits, 8 * group.ModulusSize);

            byte[] first = new byte[group.PrivateKeySize];
            byte[] second = new byte[group.PrivateKeySize];
            group.GeneratePrivateKey(first);
            group.GeneratePrivateKey(second);
            Assert.NotEqual(first, second);
            Assert.NotEqual(new byte[8], first[..8]);
            Assert.NotEqual(new byte[8], first[^8..]);
        }
    }

    // The peer is the platform, whose private key is short because it is slow.
    [Theory]
    [InlineData(14)]
    [InlineData(16)]
    [InlineData(18)]
    public void Both_sides_of_an_exchange_agree(int number)
    {
        (_, DiffieHellmanGroup group, int bits) = Groups.Single(row => row.Number == number);
        BigInteger prime = Rfc3526.Prime(bits);
        BigInteger peerPrivateKey = 0xB0B5;
        byte[] peerPublicKey = Rfc3526.Bytes(BigInteger.ModPow(2, peerPrivateKey, prime), group.ModulusSize);
        byte[] privateKey = new byte[group.PrivateKeySize];
        byte[] publicKey = new byte[group.ModulusSize];
        byte[] secret = new byte[group.ModulusSize];
        group.GeneratePrivateKey(privateKey);

        group.PublicKey(privateKey, publicKey);
        Assert.True(group.TryAgree(privateKey, peerPublicKey, secret));

        BigInteger peerSecret = BigInteger.ModPow(Rfc3526.Number(publicKey), peerPrivateKey, prime);
        Assert.True(peerSecret == Rfc3526.Number(secret), Named(privateKey));
    }

    [Fact]
    public void Our_own_two_sides_agree_and_the_public_key_is_a_power_of_2()
    {
        DiffieHellmanGroup group = DiffieHellmanGroup.Group14;
        byte[] privateKey = new byte[group.PrivateKeySize];
        byte[] publicKey = new byte[group.ModulusSize];
        byte[] secret = new byte[group.ModulusSize];
        byte[] peerPrivateKey = new byte[group.PrivateKeySize];
        byte[] peerPublicKey = new byte[group.ModulusSize];
        byte[] peerSecret = new byte[group.ModulusSize];
        group.GeneratePrivateKey(privateKey);
        group.GeneratePrivateKey(peerPrivateKey);

        group.PublicKey(privateKey, publicKey);
        group.PublicKey(peerPrivateKey, peerPublicKey);
        Assert.True(group.TryAgree(privateKey, peerPublicKey, secret));
        Assert.True(group.TryAgree(peerPrivateKey, publicKey, peerSecret));

        Assert.True(secret.AsSpan().SequenceEqual(peerSecret), Named(privateKey, peerPrivateKey));
        BigInteger power = BigInteger.ModPow(2, Rfc3526.Number(privateKey), Rfc3526.Prime(2048));
        Assert.True(power == Rfc3526.Number(publicKey), Named(privateKey));
    }

    // RFC 8268 section 4: 1 < y < p - 1.
    [Fact]
    public void A_peer_key_outside_the_range_is_refused_and_leaves_no_secret()
    {
        List<string> failures = [];
        foreach ((int number, DiffieHellmanGroup group, int bits) in Groups)
        {
            int size = group.ModulusSize;
            BigInteger prime = Rfc3526.Prime(bits);
            BigInteger beyond = BigInteger.One << bits;
            (string Name, byte[] Key)[] keys =
            [
                ("no byte", []),
                ("0 in one byte", [0]),
                ("0", new byte[size]),
                ("0 in too many bytes", new byte[size + 9]),
                ("1 in one byte", [1]),
                ("1", Rfc3526.Bytes(1, size)),
                ("1 in too many bytes", Rfc3526.Bytes(1, size + 9)),
                ("p - 1", Rfc3526.Bytes(prime - 1, size)),
                ("p - 1 in too many bytes", Rfc3526.Bytes(prime - 1, size + 9)),
                ("p", Rfc3526.Bytes(prime, size)),
                ("p + 1", Rfc3526.Bytes(prime + 1, size)),
                ("p + 2", Rfc3526.Bytes(prime + 2, size)),
                ("all ones", Rfc3526.Bytes(beyond - 1, size)),
                ("2 with a byte before it", Rfc3526.Bytes(beyond + 2, size + 1)),
            ];
            byte[] privateKey = new byte[group.PrivateKeySize];
            group.GeneratePrivateKey(privateKey);
            foreach ((string name, byte[] key) in keys)
            {
                byte[] secret = [.. Enumerable.Repeat((byte)0xAA, size)];
                if (group.TryAgree(privateKey, key, secret) || secret.AsSpan().ContainsAnyExcept((byte)0))
                {
                    failures.Add($"group {number}: {name}");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    // An SSH mpint has no leading zero byte, or a single one when its highest bit is set.
    [Fact]
    public void A_peer_key_in_the_range_is_a_number_whatever_its_length()
    {
        DiffieHellmanGroup group = DiffieHellmanGroup.Group14;
        BigInteger prime = Rfc3526.Prime(2048);
        byte[] privateKey = new byte[group.PrivateKeySize];
        byte[] secret = new byte[group.ModulusSize];
        group.GeneratePrivateKey(privateKey);
        BigInteger exponent = Rfc3526.Number(privateKey);
        BigInteger power = BigInteger.ModPow(2, exponent, prime);

        // The largest key is -2, whose powers are those of 2 with a sign that the exponent's parity gives.
        (BigInteger Key, BigInteger Secret, int[] Sizes)[] rows =
        [
            (2, power, [1, 257]),
            (256, BigInteger.ModPow(power, 8, prime), [2]),
            (prime - 2, exponent.IsEven ? power : prime - power, [256, 257]),
        ];
        foreach ((BigInteger key, BigInteger expected, int[] sizes) in rows)
        {
            foreach (int size in sizes)
            {
                secret.AsSpan().Clear();
                Assert.True(group.TryAgree(privateKey, Rfc3526.Bytes(key, size), secret));
                Assert.True(expected == Rfc3526.Number(secret), Named(privateKey));
            }
        }
    }

    // The bounds are OpenSSH's DH_GRP_MIN and DH_GRP_MAX. Bits are counted from the highest one that is set, whatever stands
    // before it.
    [Fact]
    public void A_modulus_from_a_server_is_odd_and_has_2048_to_8192_bits()
    {
        (string Name, byte[] Modulus, bool IsTaken)[] rows =
        [
            ("no byte", [], false),
            ("0", new byte[256], false),
            ("1", [1], false),
            ("the largest of 2,047 bits", Rfc3526.Bytes(PowerOfTwo(2047) - 1, 256), false),
            ("the largest of 2,047 bits after zero bytes", Rfc3526.Bytes(PowerOfTwo(2047) - 1, 300), false),
            ("the smallest of 2,048 bits", Rfc3526.Bytes(PowerOfTwo(2047) + 1, 256), true),
            ("the smallest of 2,048 bits after a zero byte", Rfc3526.Bytes(PowerOfTwo(2047) + 1, 257), true),
            ("a prime of 4,096 bits", Rfc3526.Bytes(Rfc3526.Prime(4096), 512), true),
            ("the largest of 8,192 bits", Rfc3526.Bytes(PowerOfTwo(8192) - 1, 1024), true),
            ("the largest of 8,192 bits after zero bytes", Rfc3526.Bytes(PowerOfTwo(8192) - 1, 1100), true),
            ("the smallest of 8,193 bits", Rfc3526.Bytes(PowerOfTwo(8192) + 1, 1025), false),
            ("one of 72,000 bits", Rfc3526.Bytes(PowerOfTwo(72_000) - 1, 9000), false),
            ("an even one of 2,048 bits", Rfc3526.Bytes(PowerOfTwo(2047), 256), false),
            ("an even one of 8,192 bits", Rfc3526.Bytes(PowerOfTwo(8192) - 2, 1024), false),
        ];

        List<string> failures = [];
        foreach ((string name, byte[] modulus, bool isTaken) in rows)
        {
            bool isMade = DiffieHellmanGroup.TryCreate(modulus, [2], out DiffieHellmanGroup? group);
            if (isMade != isTaken || (group is not null) != isTaken)
            {
                failures.Add(name);
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void A_generator_from_a_server_is_above_1_and_below_the_modulus_less_1()
    {
        BigInteger modulus = PowerOfTwo(2047) + 1;
        (string Name, byte[] Generator, bool IsTaken)[] rows =
        [
            ("no byte", [], false),
            ("0 in one byte", [0], false),
            ("0", new byte[256], false),
            ("1 in one byte", [1], false),
            ("1 after zero bytes", Rfc3526.Bytes(1, 300), false),
            ("2", [2], true),
            ("2 after zero bytes", Rfc3526.Bytes(2, 300), true),
            ("256", [1, 0], true),
            ("p - 2", Rfc3526.Bytes(modulus - 2, 256), true),
            ("p - 2 after a zero byte", Rfc3526.Bytes(modulus - 2, 257), true),
            ("p - 1", Rfc3526.Bytes(modulus - 1, 256), false),
            ("p - 1 after a zero byte", Rfc3526.Bytes(modulus - 1, 257), false),
            ("p", Rfc3526.Bytes(modulus, 256), false),
            ("p + 2", Rfc3526.Bytes(modulus + 2, 256), false),
            ("2 with a byte before it", Rfc3526.Bytes(PowerOfTwo(2048) + 2, 257), false),
        ];

        List<string> failures = [];
        foreach ((string name, byte[] generator, bool isTaken) in rows)
        {
            bool isMade = DiffieHellmanGroup.TryCreate(Rfc3526.Bytes(modulus, 256), generator, out DiffieHellmanGroup? group);
            if (isMade != isTaken || (group is not null) != isTaken)
            {
                failures.Add(name);
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    // The two numbers come in a buffer of the connection, which the next packet fills. A private key is as long as the
    // modulus, because the prime of a server need not be a safe one (RFC 4419 section 7).
    [Fact]
    public void A_group_from_a_server_keeps_a_copy_of_its_numbers_without_the_zero_bytes()
    {
        foreach (int bits in (int[])[2049, 3071])
        {
            int size = (bits + 7) / 8;
            BigInteger modulus = PowerOfTwo(bits - 1) | RandomNumber(bits - 1) | 1;
            BigInteger generator = PowerOfTwo(199) | RandomNumber(199);
            byte[] sentModulus = Rfc3526.Bytes(modulus, size + 1);
            byte[] sentGenerator = Rfc3526.Bytes(generator, 40);

            Assert.True(DiffieHellmanGroup.TryCreate(sentModulus, sentGenerator, out DiffieHellmanGroup? group));
            sentModulus.AsSpan().Fill(0xAA);
            sentGenerator.AsSpan().Fill(0xAA);

            Assert.Equal(size, group.ModulusSize);
            Assert.Equal(size, group.PrivateKeySize);
            Assert.Equal(Rfc3526.Bytes(modulus, size), group.Modulus);
            Assert.Equal(Rfc3526.Bytes(generator, 25), group.Generator);

            byte[] publicKey = new byte[size];
            group.PublicKey(Rfc3526.Bytes(0xB0B5, size), publicKey);
            Assert.Equal(Rfc3526.Bytes(BigInteger.ModPow(generator, 0xB0B5, modulus), size), publicKey);
        }
    }

    [Fact]
    public void A_private_key_for_the_group_of_a_server_is_random_in_its_whole_length()
    {
        DiffieHellmanGroup group = FromServer(PowerOfTwo(2047) + 1);
        byte[] first = new byte[256];
        byte[] second = new byte[256];
        group.GeneratePrivateKey(first);
        group.GeneratePrivateKey(second);

        Assert.NotEqual(first, second);
        Assert.NotEqual(new byte[8], first[..8]);
        Assert.NotEqual(new byte[8], first[^8..]);
    }

    // An exchange takes two such powers, and a server can ask for them before anybody has vouched for it. The time is for whoever
    // reads the output of the native run, where it is longest. It has no bound here, for it says as much about the machine.
    [Theory]
    [InlineData(3072)]
    [InlineData(8192)]
    public void How_long_a_power_with_a_full_exponent_takes_is_said(int bits)
    {
        BigInteger modulus = PowerOfTwo(bits) - PowerOfTwo(bits / 2) - 1;
        Assert.True(DiffieHellmanGroup.TryCreate(Rfc3526.Bytes(modulus, bits / 8), [2], out DiffieHellmanGroup? group));
        byte[] privateKey = new byte[group.PrivateKeySize];
        byte[] publicKey = new byte[group.ModulusSize];
        group.GeneratePrivateKey(privateKey);

        var watch = Stopwatch.StartNew();
        group.PublicKey(privateKey, publicKey);
        output.WriteLine($"A power with an exponent of {8 * privateKey.Length} bits took {watch.ElapsedMilliseconds} ms.");

        Assert.Equal(bits, 8 * privateKey.Length);
        BigInteger power = Rfc3526.Number(publicKey);
        Assert.True(power > 1 && power < modulus - 1, Named(privateKey));
    }

    [Fact]
    public void A_group_from_a_server_gives_the_test_data_of_rfc_5114()
    {
        byte[] modulus = Convert.FromHexString(Rfc5114.Modulus);
        Assert.True(
            DiffieHellmanGroup.TryCreate(modulus, Convert.FromHexString(Rfc5114.Generator), out DiffieHellmanGroup? group)
        );

        (string PrivateKey, string PublicKey, string PeerPublicKey)[] sides =
        [
            (Rfc5114.PrivateKeyA, Rfc5114.PublicKeyA, Rfc5114.PublicKeyB),
            (Rfc5114.PrivateKeyB, Rfc5114.PublicKeyB, Rfc5114.PublicKeyA),
        ];
        foreach ((string privateKey, string publicKey, string peerPublicKey) in sides)
        {
            byte[] exponent = Rfc3526.Bytes(Rfc3526.Number(Convert.FromHexString(privateKey)), group.PrivateKeySize);
            byte[] output = new byte[group.ModulusSize];
            group.PublicKey(exponent, output);
            Assert.Equal(Convert.FromHexString(publicKey), output);

            Assert.True(group.TryAgree(exponent, Convert.FromHexString(peerPublicKey), output));
            Assert.Equal(Convert.FromHexString(Rfc5114.Secret), output);
        }
    }

    // RFC 4419 section 3: 1 < K < p - 1. The peer's key is in its own range in every row, so the secret alone tells. The
    // moduli are made for it and need not be primes. A number a has the order 3 modulo a^2 + a + 1 and the order 4 modulo
    // a^2 + 1, where its square is p - 1; modulo a^2 its square is 0.
    [Fact]
    public void A_secret_that_was_known_in_advance_is_refused_and_cleared()
    {
        // Of 1,024 bits, and large enough for a square of 2,048.
        BigInteger even = PowerOfTwo(1023) | PowerOfTwo(1022) | (RandomNumber(1021) << 1);
        BigInteger odd = even + 1;
        BigInteger ofOrder3 = (odd * odd) + odd + 1;
        BigInteger ofOrder4 = (even * even) + 1;
        BigInteger square = odd * odd;

        // As long as the modulus and a multiple of 12, so the number added to it is the remainder for both orders.
        BigInteger times12 = PowerOfTwo(2047) | RandomNumber(2047);
        times12 -= times12 % 12;
        (string Name, BigInteger Modulus, BigInteger PeerKey, BigInteger PrivateKey, BigInteger? Secret)[] rows =
        [
            ("order 3: 1", ofOrder3, odd, times12, null),
            ("order 3: a", ofOrder3, odd, times12 + 1, odd),
            ("order 3: a^2", ofOrder3, odd, times12 + 2, ofOrder3 - odd - 1),
            ("order 4: 1", ofOrder4, even, times12, null),
            ("order 4: a", ofOrder4, even, times12 + 1, even),
            ("order 4: p - 1", ofOrder4, even, times12 + 2, null),
            ("order 4: p - a", ofOrder4, even, times12 + 3, ofOrder4 - even),
            ("a square: a", square, odd, 1, odd),
            ("a square: 0 at once", square, odd, 2, null),
            ("a square: 0", square, odd, times12, null),
        ];

        List<string> failures = [];
        foreach ((string name, BigInteger modulus, BigInteger peerKey, BigInteger privateKey, BigInteger? expected) in rows)
        {
            byte[] secret = [.. Enumerable.Repeat((byte)0xAA, 256)];
            bool isAgreed = FromServer(modulus).TryAgree(Rfc3526.Bytes(privateKey, 256), Rfc3526.Bytes(peerKey, 128), secret);
            if (isAgreed != expected.HasValue || Rfc3526.Number(secret) != (expected ?? 0))
            {
                failures.Add(name);
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    // With 1 as the private key the secret is the peer's key. The modulus has every bit set, so p - 1 has all but the lowest.
    [Fact]
    public void A_secret_one_bit_away_from_a_refused_one_is_kept()
    {
        BigInteger modulus = PowerOfTwo(2048) - 1;
        DiffieHellmanGroup group = FromServer(modulus);
        byte[] privateKey = Rfc3526.Bytes(1, 256);
        byte[] secret = new byte[256];
        foreach (int bit in (int[])[1, 1024, 2047])
        {
            BigInteger flipped = PowerOfTwo(bit);
            BigInteger[] keys = [flipped, flipped + 1, modulus - 1 - flipped];
            foreach (BigInteger key in keys)
            {
                byte[] peerKey = Rfc3526.Bytes(key, 256);
                Assert.True(group.TryAgree(privateKey, peerKey, secret), $"bit {bit}: {Convert.ToHexString(peerKey)}");
                Assert.Equal(peerKey, secret);
            }
        }
    }

    // With 1 as the private key the secret would be the peer's key less p, so checking the secret alone lets p + 2 through.
    [Fact]
    public void A_peer_key_outside_the_range_is_refused_in_the_group_of_a_server_too()
    {
        BigInteger modulus = PowerOfTwo(2047) + 1;
        DiffieHellmanGroup group = FromServer(modulus);
        byte[] privateKey = Rfc3526.Bytes(1, 256);
        (string Name, byte[] Key, bool IsTaken)[] rows =
        [
            ("no byte", [], false),
            ("0", new byte[256], false),
            ("1", [1], false),
            ("2", [2], true),
            ("p - 2", Rfc3526.Bytes(modulus - 2, 256), true),
            ("p - 2 after a zero byte", Rfc3526.Bytes(modulus - 2, 257), true),
            ("p - 1", Rfc3526.Bytes(modulus - 1, 256), false),
            ("p", Rfc3526.Bytes(modulus, 256), false),
            ("p + 1", Rfc3526.Bytes(modulus + 1, 256), false),
            ("p + 2", Rfc3526.Bytes(modulus + 2, 256), false),
            ("2 with a byte before it", Rfc3526.Bytes(PowerOfTwo(2048) + 2, 257), false),
        ];

        List<string> failures = [];
        foreach ((string name, byte[] key, bool isTaken) in rows)
        {
            byte[] secret = [.. Enumerable.Repeat((byte)0xAA, 256)];
            bool isAgreed = group.TryAgree(privateKey, key, secret);
            BigInteger expected = isTaken ? Rfc3526.Number(key) : 0;
            if (isAgreed != isTaken || Rfc3526.Number(secret) != expected)
            {
                failures.Add(name);
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void A_buffer_of_another_size_is_the_callers_fault()
    {
        DiffieHellmanGroup group = DiffieHellmanGroup.Group14;
        byte[] privateKey = new byte[group.PrivateKeySize];
        byte[] publicKey = Rfc3526.Bytes(2, group.ModulusSize);
        byte[] secret = new byte[group.ModulusSize];

        foreach (int size in (int[])[0, group.PrivateKeySize - 1, group.PrivateKeySize + 1])
        {
            Assert.Equal("privateKey", Refused(() => group.GeneratePrivateKey(new byte[size])));
            Assert.Equal("privateKey", Refused(() => group.PublicKey(new byte[size], publicKey)));
            Assert.Equal("privateKey", Refused(() => group.TryAgree(new byte[size], publicKey, secret)));
        }

        foreach (int size in (int[])[0, group.ModulusSize - 1, group.ModulusSize + 1])
        {
            Assert.Equal("publicKey", Refused(() => group.PublicKey(privateKey, new byte[size])));
            Assert.Equal("sharedSecret", Refused(() => group.TryAgree(privateKey, publicKey, new byte[size])));
        }
    }

    private static DiffieHellmanGroup FromServer(BigInteger modulus)
    {
        byte[] sent = Rfc3526.Bytes(modulus, modulus.GetByteCount(isUnsigned: true));
        Assert.True(DiffieHellmanGroup.TryCreate(sent, [2], out DiffieHellmanGroup? group));
        return group;
    }

    private static BigInteger PowerOfTwo(int exponent) => BigInteger.One << exponent;

    // A number of at most that many bits.
    private BigInteger RandomNumber(int bits)
    {
        byte[] bytes = new byte[(bits + 7) / 8];
        _random.NextBytes(bytes);
        return Rfc3526.Number(bytes) & (PowerOfTwo(bits) - 1);
    }

    private static string? Refused(Action call) => Assert.Throws<ArgumentException>(call).ParamName;

    // The private keys are random, so a failure has to name them to be repeatable.
    private static string Named(params byte[][] privateKeys) =>
        "wrong for the private key " + string.Join(" and ", privateKeys.Select(key => Convert.ToHexString(key)));
}

// The primes of RFC 3526 computed from the formula it gives for each, so that no digit of the product's constants is taken
// on trust.
internal static class Rfc3526
{
    // p = 2^n - 2^(n - 64) - 1 + 2^64 * (floor(2^(n - 130) * pi) + c)
    public static BigInteger Prime(int bits)
    {
        int constant = bits switch
        {
            2048 => 124476,
            4096 => 240904,
            8192 => 4743158,
            _ => throw new ArgumentOutOfRangeException(nameof(bits)),
        };
        BigInteger middle = Pi(bits - 130) + constant;
        return (BigInteger.One << bits) - (BigInteger.One << (bits - 64)) - 1 + (middle << 64);
    }

    public static BigInteger Number(ReadOnlySpan<byte> bytes) => new(bytes, isUnsigned: true, isBigEndian: true);

    public static byte[] Bytes(BigInteger number, int size)
    {
        byte[] bytes = new byte[size];
        int count = number.GetByteCount(isUnsigned: true);
        Assert.True(number.TryWriteBytes(bytes.AsSpan(size - count), out _, isUnsigned: true, isBigEndian: true));
        return bytes;
    }

    // floor(2^shift * pi) by Machin's formula: pi = 16 arctan(1/5) - 4 arctan(1/239).
    private static BigInteger Pi(int shift)
    {
        const int guard = 64;
        BigInteger one = BigInteger.One << (shift + guard);
        return ((16 * ArcTangentOfInverse(5, one)) - (4 * ArcTangentOfInverse(239, one))) >> guard;
    }

    private static BigInteger ArcTangentOfInverse(int x, BigInteger one)
    {
        BigInteger term = one / x;
        BigInteger sum = term;
        for (int n = 3; !term.IsZero; n += 2)
        {
            term /= -x * x;
            sum += term / n;
        }

        return sum;
    }
}

// The 2,048-bit group with a 256-bit prime order subgroup of RFC 5114 section 2.3 and its test data of appendix A.3: published
// numbers for a generator that is not 2, but as long as the modulus.
internal static class Rfc5114
{
    public const string Modulus =
        "87A8E61DB4B6663CFFBBD19C651959998CEEF608660DD0F25D2CEED4435E3B00E00DF8F1D61957D4FAF7DF4561B2AA30"
        + "16C3D91134096FAA3BF4296D830E9A7C209E0C6497517ABD5A8A9D306BCF67ED91F9E6725B4758C022E0B1EF4275BF7B"
        + "6C5BFC11D45F9088B941F54EB1E59BB8BC39A0BF12307F5C4FDB70C581B23F76B63ACAE1CAA6B7902D52526735488A0E"
        + "F13C6D9A51BFA4AB3AD8347796524D8EF6A167B5A41825D967E144E5140564251CCACB83E6B486F6B3CA3F7971506026"
        + "C0B857F689962856DED4010ABD0BE621C3A3960A54E710C375F26375D7014103A4B54330C198AF126116D2276E11715F"
        + "693877FAD7EF09CADB094AE91E1A1597";

    public const string Generator =
        "3FB32C9B73134D0B2E77506660EDBD484CA7B18F21EF205407F4793A1A0BA12510DBC15077BE463FFF4FED4AAC0BB555"
        + "BE3A6C1B0C6B47B1BC3773BF7E8C6F62901228F8C28CBB18A55AE31341000A650196F931C77A57F2DDF463E5E9EC144B"
        + "777DE62AAAB8A8628AC376D282D6ED3864E67982428EBC831D14348F6F2F9193B5045AF2767164E1DFC967C1FB3F2E55"
        + "A4BD1BFFE83B9C80D052B985D182EA0ADB2A3B7313D3FE14C8484B1E052588B9B7D2BBD2DF016199ECD06E1557CD0915"
        + "B3353BBB64E0EC377FD028370DF92B52C7891428CDC67EB6184B523D1DB246C32F63078490F00EF8D647D148D4795451"
        + "5E2327CFEF98C582664B4C0F6CC41659";

    public const string PrivateKeyA = "0881382CDB87660C6DC13E614938D5B9C8B2F248581CC5E31B35454397FCE50E";

    public const string PublicKeyA =
        "2E9380C8323AF97545BC4941DEB0EC3742C62FE0ECE824A6ABDBE66C59BEE0242911BFB967235CEBA35AE13E4EC752BE"
        + "630B92DC4BDE2847A9C62CB8152745421FB7EB60A63C0FE9159FCCE726CE7CD8523D7450667EF840E4919121EB5F01C8"
        + "C9B0D3D648A93BFB75689E8244AC134AF544711CE79A02DCC34226684780DDDCB498594106C37F5BC79856487AF5AB02"
        + "2A2E5E42F09897C1A85A11EA0212AF04D9B4CEBC937C3C1A3E15A8A0342E337615C84E7FE3B8B9B87FB1E73A15AF12A3"
        + "0D746E06DFC34F290D797CE51AA13AA785BF6658AFF5E4B093003CBEAF665B3C2E113A3A4E905269341DC0711426685F"
        + "4EF37E868A8126FF3F2279B57CA67E29";

    public const string PrivateKeyB = "7D62A7E3EF36DE617B13D1AFB82C780D83A23BD4EE6705645121F371F546A53D";

    public const string PublicKeyB =
        "575F0351BD2B1B817448BDF87A6C362C1E289D3903A30B9832C5741FA250363E7ACBC7F77F3DACBC1F131ADD8E03367E"
        + "FF8FBBB3E1C5784424809B25AFE4D2262A1A6FD2FAB64105CA30A674E07F7809852088632FC049233791AD4EDD083A97"
        + "8B883EE618BC5E0DD047415F2D95E683CF14826B5FBE10D3CE41C6C120C78AB20008C698BF7F0BCAB9D7F407BED0F43A"
        + "FB2970F57F8D12043963E66DDD320D599AD9936C8F44137C08B180EC5E985CEBE186F3D549677E80607331EE17AF3380"
        + "A725B0782317D7DD43F59D7AF9568A9BB63A84D365F92244ED120988219302F42924C7CA90B89D24F71B0AB697823D7D"
        + "EB1AFF5B0E8E4A45D49F7F53757E1913";

    public const string Secret =
        "86C70BF8D0BB81BB01078A17219CB7D27203DB2A19C877F1D1F19FD7D77EF22546A68F005AD52DC84553B78FC60330BE"
        + "51EA7C0672CAC1515E4B35C047B9A551B88F39DC26DA14A09EF74774D47C762DD177F9ED5BC2F11E52C879BD95098504"
        + "CD9EECD8A8F9B3EFBD1F008AC5853097D9D1837F2B18F77CD7BE01AF80A7C7B5EA3CA54CC02D0C116FEE3F95BB873993"
        + "85875D7E86747E676E728938ACBFF7098E05BE4DCFB24052B83AEFFB14783F029ADBDE7F53FAE92084224090E007CEE9"
        + "4D4BF2BACE9FFD4B57D2AF7C724D0CAA19BF0501F6F17B4AA10F425E3EA76080B4B9D6B3CEFEA115B2CEB8789BB8A3B0"
        + "EA87FEBE63B6C8F846EC6DB0C26C5D7C";
}
