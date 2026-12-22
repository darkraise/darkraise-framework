using System.Diagnostics;
using System.Globalization;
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

    [Fact]
    public void The_moduli_are_the_primes_of_rfc_3526()
    {
        foreach ((_, DiffieHellmanGroup group, int bits) in Groups)
        {
            Assert.Equal(bits / 8, group.ModulusSize);
            Assert.Equal(Rfc3526.Bytes(Rfc3526.Prime(bits), bits / 8), group.Modulus);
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

        long start = Stopwatch.GetTimestamp();
        group.PublicKey(privateKey, publicKey);
        Assert.True(group.TryAgree(privateKey, peerPublicKey, secret));
        double milliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        output.WriteLine(
            string.Create(CultureInfo.InvariantCulture, $"group {number}: {milliseconds:0.0} ms for a key and a secret")
        );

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
