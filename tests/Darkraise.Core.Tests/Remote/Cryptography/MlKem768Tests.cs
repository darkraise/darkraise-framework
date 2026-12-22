using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Tests.Remote.Cryptography;

public sealed class MlKem768Tests
{
    private const int N = MlKemNtt.N;
    private const int Q = MlKemNtt.Q;

    // FIPS 203 section 4.3: the roots are 17^BitReverse7(i), kept here with the factor 2^16.
    [Fact]
    public void The_roots_of_unity_are_those_of_fips_203()
    {
        Assert.Equal(N / 2, MlKemNtt.Zetas.Length);
        for (int i = 0; i < N / 2; i++)
        {
            int reversed = 0;
            for (int bit = 0; bit < 7; bit++)
            {
                reversed |= ((i >> bit) & 1) << (6 - bit);
            }

            int root = (int)(BigInteger.ModPow(17, reversed, Q) * 65536 % Q);
            Assert.Equal(root, Remainder(MlKemNtt.Zetas[i]));
            Assert.InRange(MlKemNtt.Zetas[i], -Q / 2, Q / 2);
        }
    }

    [Fact]
    public void Barrett_reduction_gives_the_smallest_remainder_of_every_coefficient()
    {
        for (int a = short.MinValue; a <= short.MaxValue; a++)
        {
            int reduced = MlKemNtt.BarrettReduce((short)a);
            if (Math.Abs(reduced) > Q / 2 || Remainder(reduced) != Remainder(a))
            {
                Assert.Fail($"{a} gave {reduced}");
            }
        }
    }

    [Fact]
    public void Montgomery_reduction_divides_by_two_to_the_sixteenth_over_its_whole_range()
    {
        const int Limit = (Q << 15) - 1;
        var random = new Random(203);
        int[] edges = [-Limit, -65537, -65536, -32769, -32768, -1, 0, 1, 32767, 32768, 65535, 65536, Limit];
        foreach (int a in edges.Concat(Enumerable.Range(0, 20_000).Select(_ => random.Next(-Limit, Limit + 1))))
        {
            int reduced = MlKemNtt.MontgomeryReduce(a);
            if (Math.Abs(reduced) >= Q || Remainder(reduced * 65536L) != Remainder(a))
            {
                Assert.Fail($"{a} gave {reduced}");
            }
        }
    }

    // FIPS 203 section 4.2.1, in exact arithmetic: round(2^d / q * x) mod 2^d, and round(q / 2^d * y).
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(10)]
    [InlineData(11)]
    public void Compression_rounds_exactly_for_every_coefficient(int d)
    {
        int scale = 1 << d;
        for (int x = 1 - Q; x < Q; x++)
        {
            short[] compressed = [(short)x];
            MlKemPoly.Compress(compressed, d);
            Assert.Equal(((2 * scale * Remainder(x)) + Q) / (2 * Q) % scale, compressed[0]);
        }

        for (int y = 0; y < scale; y++)
        {
            short[] decompressed = [(short)y];
            MlKemPoly.Decompress(decompressed, d);
            Assert.Equal(((2 * Q * y) + scale) / (2 * scale), decompressed[0]);
        }
    }

    [Fact]
    public void A_message_survives_noise_up_to_a_quarter_of_the_modulus()
    {
        var random = new Random(256);
        byte[] message = new byte[32];
        byte[] decoded = new byte[32];
        random.NextBytes(message);
        foreach (int noise in new[] { 0, 1, -1, 831, -832 })
        {
            short[] polynomial = Enumerable.Repeat((short)noise, N).ToArray();
            MlKemPoly.AddMessage(polynomial, message);
            MlKemPoly.ToMessage(polynomial, decoded);
            Assert.Equal(message, decoded);
        }
    }

    [Theory]
    [InlineData(4)]
    [InlineData(10)]
    [InlineData(12)]
    public void Decoding_undoes_encoding(int bits)
    {
        // A coefficient of a key may be negative, and is encoded as the remainder it stands for.
        var random = new Random(bits);
        short[] polynomial = Enumerable
            .Range(0, N)
            .Select(_ => (short)(bits == 12 ? random.Next(1 - Q, Q) : random.Next(1 << bits)))
            .ToArray();
        int[] expected = polynomial.Select(c => Remainder(c)).ToArray();
        byte[] bytes = new byte[N * bits / 8];
        MlKemPoly.Encode(polynomial, bits, bytes);

        // FIPS 203 algorithm 5 writes the bits of each coefficient in turn, low bit first.
        for (int i = 0; i < N * bits; i++)
        {
            Assert.Equal((expected[i / bits] >> (i % bits)) & 1, (bytes[i / 8] >> (i % 8)) & 1);
        }

        short[] decoded = new short[N];
        MlKemPoly.Decode(decoded, bits, bytes);
        Assert.Equal(expected, decoded.Select(c => (int)c));
    }

    // Equal coefficients grow the fastest: every layer of the inverse transform doubles the first of them. The largest one a
    // reduction leaves is q / 2, which the smaller fills reach after one, two and three layers.
    [Fact]
    public void Each_transform_undoes_the_other_without_an_overflow()
    {
        foreach (int fill in new[] { Q - 1, Q / 2, Q / 4, Q / 8, Q / 16 })
        {
            foreach (int sign in new[] { 1, -1 })
            {
                foreach (bool isAlternating in new[] { false, true })
                {
                    short[] original = Enumerable
                        .Range(0, N)
                        .Select(i => (short)(isAlternating && i % 2 == 1 ? -sign * fill : sign * fill))
                        .ToArray();
                    int[] expected = original.Select(c => Remainder(c * 65536L)).ToArray();

                    short[] forwardFirst = [.. original];
                    MlKemNtt.Forward(forwardFirst);
                    MlKemNtt.Reduce(forwardFirst);
                    MlKemNtt.Inverse(forwardFirst);
                    Assert.Equal(expected, forwardFirst.Select(c => Remainder(c)));
                    Assert.All(forwardFirst, c => Assert.InRange(c, 1 - Q, Q - 1));

                    short[] inverseFirst = [.. original];
                    MlKemNtt.Inverse(inverseFirst);
                    MlKemNtt.Forward(inverseFirst);
                    Assert.Equal(expected, inverseFirst.Select(c => Remainder(c)));
                }
            }
        }
    }

    [Fact]
    public void The_transform_multiplies_modulo_x_to_the_256_plus_one()
    {
        var random = new Random(4096);
        for (int round = 0; round < 8; round++)
        {
            // The first two factors are the largest and the smallest a transform takes.
            short[] f = Enumerable.Range(0, N).Select(_ => (short)(round == 0 ? Q - 1 : random.Next(1 - Q, Q))).ToArray();
            short[] g = Enumerable.Range(0, N).Select(_ => (short)(round == 0 ? 1 - Q : random.Next(1 - Q, Q))).ToArray();
            int[] expected = new int[N];
            for (int i = 0; i < N; i++)
            {
                for (int j = 0; j < N; j++)
                {
                    int sign = i + j < N ? 1 : -1;
                    expected[(i + j) % N] = Remainder(expected[(i + j) % N] + ((long)sign * f[i] * g[j]));
                }
            }

            MlKemNtt.Forward(f);
            MlKemNtt.Forward(g);
            MlKemNtt.Reduce(f);
            MlKemNtt.Reduce(g);
            int[] sums = new int[N];
            MlKemNtt.MultiplyAdd(sums, f, g);
            short[] product = new short[N];
            MlKemNtt.ReduceSums(product, sums);
            MlKemNtt.Inverse(product);
            Assert.Equal(expected, product.Select(c => Remainder(c)));
        }
    }

    [Fact]
    public void Every_acvp_key_generation() =>
        AssertEveryCase(
            "mlkem768-acvp.json",
            "keyGeneration",
            static vector =>
            {
                (byte[] ek, byte[] dk) = KeyGen(Bytes(vector, "d"), Bytes(vector, "z"));
                return Same(vector, "ek", ek) && Same(vector, "dk", dk);
            }
        );

    [Fact]
    public void Every_acvp_encapsulation() =>
        AssertEveryCase(
            "mlkem768-acvp.json",
            "encapsulation",
            static vector =>
            {
                byte[] ek = Bytes(vector, "ek");
                (byte[] c, byte[] k) = Encaps(ek, Bytes(vector, "m"));
                return MlKem768.IsValidEncapsulationKey(ek) && Same(vector, "c", c) && Same(vector, "k", k);
            }
        );

    // Half of the ciphertexts were altered, and k is then the implicit rejection.
    [Fact]
    public void Every_acvp_decapsulation() =>
        AssertEveryCase(
            "mlkem768-acvp.json",
            "decapsulation",
            static vector =>
            {
                byte[] dk = Bytes(vector, "dk");
                return MlKem768.IsValidDecapsulationKey(dk) && Same(vector, "k", Decaps(dk, Bytes(vector, "c")));
            }
        );

    [Fact]
    public void Every_acvp_encapsulation_key_check() =>
        AssertEveryCase(
            "mlkem768-acvp.json",
            "encapsulationKeyCheck",
            static vector => MlKem768.IsValidEncapsulationKey(Bytes(vector, "ek")) == vector.GetProperty("passed").GetBoolean()
        );

    [Fact]
    public void Every_acvp_decapsulation_key_check() =>
        AssertEveryCase(
            "mlkem768-acvp.json",
            "decapsulationKeyCheck",
            static vector => MlKem768.IsValidDecapsulationKey(Bytes(vector, "dk")) == vector.GetProperty("passed").GetBoolean()
        );

    [Fact]
    public void Every_wycheproof_key_generation() =>
        AssertEveryCase(
            "mlkem768-wycheproof.json",
            "keyGeneration",
            static vector =>
            {
                byte[] seed = Bytes(vector, "seed");
                (byte[] ek, byte[] dk) = KeyGen(seed[..MlKem768.SeedSize], seed[MlKem768.SeedSize..]);
                return IsValid(vector) && Same(vector, "ek", ek) && Same(vector, "dk", dk);
            }
        );

    // An invalid case has a key of the wrong length or one with a coefficient of q or more.
    [Fact]
    public void Every_wycheproof_encapsulation() =>
        AssertEveryCase(
            "mlkem768-wycheproof.json",
            "encapsulation",
            static vector =>
            {
                byte[] ek = Bytes(vector, "ek");
                if (!MlKem768.IsValidEncapsulationKey(ek))
                {
                    return !IsValid(vector);
                }

                (byte[] c, byte[] k) = Encaps(ek, Bytes(vector, "m"));
                return IsValid(vector) && Same(vector, "c", c) && Same(vector, "k", k);
            }
        );

    // An invalid case has a seed or a ciphertext of the wrong length.
    [Fact]
    public void Every_wycheproof_decapsulation() =>
        AssertEveryCase(
            "mlkem768-wycheproof.json",
            "decapsulation",
            static vector =>
            {
                byte[] seed = Bytes(vector, "seed");
                byte[] c = Bytes(vector, "c");
                if (seed.Length != 2 * MlKem768.SeedSize)
                {
                    int half = Math.Min(MlKem768.SeedSize, seed.Length);
                    return !IsValid(vector) && Record.Exception(() => KeyGen(seed[..half], seed[half..])) is ArgumentException;
                }

                (byte[] ek, byte[] dk) = KeyGen(seed[..MlKem768.SeedSize], seed[MlKem768.SeedSize..]);
                bool isExpectedKey = Same(vector, "ek", ek);
                return c.Length == MlKem768.CiphertextSize
                    ? isExpectedKey && IsValid(vector) && Same(vector, "k", Decaps(dk, c))
                    : isExpectedKey && !IsValid(vector) && Record.Exception(() => Decaps(dk, c)) is ArgumentException;
            }
        );

    // An invalid case has a key or a ciphertext of the wrong length, or a key that does not hold its own hash.
    [Fact]
    public void Every_wycheproof_decapsulation_with_an_expanded_key() =>
        AssertEveryCase(
            "mlkem768-wycheproof.json",
            "expandedDecapsulation",
            static vector =>
            {
                byte[] dk = Bytes(vector, "dk");
                byte[] c = Bytes(vector, "c");
                bool isAccepted = MlKem768.IsValidDecapsulationKey(dk) && c.Length == MlKem768.CiphertextSize;
                return isAccepted ? IsValid(vector) && Same(vector, "k", Decaps(dk, c)) : !IsValid(vector);
            }
        );

    [Fact]
    public void A_flipped_bit_in_a_ciphertext_gives_the_implicit_rejection()
    {
        (byte[] d, byte[] z, byte[] m) = (Seed(1), Seed(2), Seed(3));
        (byte[] ek, byte[] dk) = KeyGen(d, z);
        (byte[] c, byte[] k) = Encaps(ek, m);
        Assert.Equal(k, Decaps(dk, c));

        // Both ends of the compressed u (960 bytes) and of the compressed v, and some bits between them.
        foreach (int bit in new[] { 0, 7, 8, 4000, 7679, 7680, 8001, 8703 })
        {
            byte[] altered = [.. c];
            altered[bit / 8] ^= (byte)(1 << (bit % 8));
            byte[] rejection = new byte[MlKem768.SharedSecretSize];
            Keccak.Shake256([.. z, .. altered], rejection);
            Assert.NotEqual(k, rejection);
            Assert.Equal(rejection, Decaps(dk, altered));
        }
    }

    [Fact]
    public void An_encapsulation_key_with_a_coefficient_of_q_or_more_is_refused()
    {
        (byte[] ek, _) = KeyGen(Seed(1), Seed(2));
        Assert.True(MlKem768.IsValidEncapsulationKey(ek));
        Assert.False(MlKem768.IsValidEncapsulationKey(ek.AsSpan(1)));
        Assert.False(MlKem768.IsValidEncapsulationKey([.. ek, 0]));

        // Three bytes hold two coefficients of 12 bits, low bit first: here the first two of the key and the last two.
        foreach (int at in new[] { 0, 1149 })
        {
            foreach (bool isLast in new[] { false, true })
            {
                foreach (int value in new[] { Q - 1, Q, 4095 })
                {
                    byte[] altered = [.. ek];
                    int pair = altered[at] | (altered[at + 1] << 8) | (altered[at + 2] << 16);
                    pair = isLast ? (pair & 0xFFF) | (value << 12) : (pair & 0xFFF000) | value;
                    (altered[at], altered[at + 1], altered[at + 2]) = ((byte)pair, (byte)(pair >> 8), (byte)(pair >> 16));
                    Assert.Equal(value < Q, MlKem768.IsValidEncapsulationKey(altered));
                }
            }
        }
    }

    [Fact]
    public void A_span_of_another_length_is_refused()
    {
        byte[] seed = new byte[MlKem768.SeedSize];
        byte[] ek = new byte[MlKem768.EncapsulationKeySize];
        byte[] dk = new byte[MlKem768.DecapsulationKeySize];
        byte[] c = new byte[MlKem768.CiphertextSize];
        byte[] k = new byte[MlKem768.SharedSecretSize];
        byte[] none = [];

        // One byte more would fit every slice and copy, and give a result that belongs to no key.
        byte[] longEk = new byte[MlKem768.EncapsulationKeySize + 1];
        byte[] longDk = new byte[MlKem768.DecapsulationKeySize + 1];
        Assert.Throws<ArgumentException>(() => MlKem768.KeyGen(none, seed, ek, dk));
        Assert.Throws<ArgumentException>(() => MlKem768.KeyGen(seed, none, ek, dk));
        Assert.Throws<ArgumentException>(() => MlKem768.KeyGen(seed, seed, longEk, dk));
        Assert.Throws<ArgumentException>(() => MlKem768.KeyGen(seed, seed, ek, longDk));
        Assert.Throws<ArgumentException>(() => MlKem768.Encaps(longEk, seed, c, k));
        Assert.Throws<ArgumentException>(() => MlKem768.Encaps(ek, none, c, k));
        Assert.Throws<ArgumentException>(() => MlKem768.Encaps(ek, seed, ek, k));
        Assert.Throws<ArgumentException>(() => MlKem768.Encaps(ek, seed, c, none));
        Assert.Throws<ArgumentException>(() => MlKem768.Decaps(ek, c, k));
        Assert.Throws<ArgumentException>(() => MlKem768.Decaps(dk, none, k));
        Assert.Throws<ArgumentException>(() => MlKem768.Decaps(dk, c, none));
    }

    [Fact]
    public void The_kernel_equals_the_platform_from_seed_to_secret()
    {
        SkipWithoutPlatform();
        byte[] c = new byte[MlKem768.CiphertextSize];
        byte[] k = new byte[MlKem768.SharedSecretSize];
        for (int round = 0; round < 10; round++)
        {
            (byte[] d, byte[] z) = (Seed(2 * round), Seed((2 * round) + 1));
            (byte[] ek, byte[] dk) = KeyGen(d, z);
            using MLKem platform = MLKem.ImportPrivateSeed(MLKemAlgorithm.MLKem768, [.. d, .. z]);
            Assert.Equal(platform.ExportEncapsulationKey(), ek);
            Assert.Equal(platform.ExportDecapsulationKey(), dk);

            platform.Encapsulate(c, k);
            Assert.Equal(k, Decaps(dk, c));

            (byte[] ours, byte[] secret) = Encaps(ek, Seed(100 + round));
            Assert.Equal(secret, platform.Decapsulate(ours));

            ours[round * 100] ^= 1;
            Assert.Equal(platform.Decapsulate(ours), Decaps(dk, ours));
        }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Both_sides_of_an_exchange_get_one_secret(bool isKeyManaged, bool isPeerManaged)
    {
        if (!isKeyManaged || !isPeerManaged)
        {
            SkipWithoutPlatform();
        }

        byte[] c = new byte[MlKem768.CiphertextSize];
        byte[] peerSecret = new byte[MlKem768.SharedSecretSize];
        byte[] secret = new byte[MlKem768.SharedSecretSize];
        using MlKem768KeyPair pair = MlKem768KeyPair.Generate(isKeyManaged);
        Assert.True(MlKem768KeyPair.TryEncapsulate(pair.EncapsulationKey, c, peerSecret, isPeerManaged));
        Assert.True(pair.TryDecapsulate(c, secret));
        Assert.Equal(peerSecret, secret);

        // A second encapsulation to the same key has randomness of its own.
        byte[] another = new byte[MlKem768.SharedSecretSize];
        Assert.True(MlKem768KeyPair.TryEncapsulate(pair.EncapsulationKey, c, another, isPeerManaged));
        Assert.NotEqual(peerSecret, another);

        c[0] ^= 1;
        Assert.True(pair.TryDecapsulate(c, secret));
        Assert.NotEqual(another, secret);
    }

    [Fact]
    public void A_key_pair_of_the_systems_choice_completes_an_exchange()
    {
        byte[] c = new byte[MlKem768.CiphertextSize];
        byte[] peerSecret = new byte[MlKem768.SharedSecretSize];
        byte[] secret = new byte[MlKem768.SharedSecretSize];
        using MlKem768KeyPair pair = MlKem768KeyPair.Generate();
        using MlKem768KeyPair other = MlKem768KeyPair.Generate();
        Assert.Equal(MLKem.IsSupported, DecapsulationKeyOf(pair) is null);
        Assert.False(pair.EncapsulationKey.SequenceEqual(other.EncapsulationKey));
        Assert.True(MlKem768KeyPair.TryEncapsulate(pair.EncapsulationKey, c, peerSecret));
        Assert.True(pair.TryDecapsulate(c, secret));
        Assert.Equal(peerSecret, secret);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_key_pair_refuses_what_a_peer_sent_wrong(bool isManaged)
    {
        if (!isManaged)
        {
            SkipWithoutPlatform();
        }

        byte[] c = new byte[MlKem768.CiphertextSize];
        byte[] secret = new byte[MlKem768.SharedSecretSize];
        using MlKem768KeyPair pair = MlKem768KeyPair.Generate(isManaged);
        Assert.False(pair.TryDecapsulate(c.AsSpan(1), secret));
        Assert.False(pair.TryDecapsulate([.. c, 0], secret));
        Assert.False(pair.TryDecapsulate([], secret));

        byte[] ek = pair.EncapsulationKey.ToArray();
        Assert.Equal(MlKem768.EncapsulationKeySize, ek.Length);
        Assert.False(MlKem768KeyPair.TryEncapsulate(ek.AsSpan(1), c, secret, isManaged));
        Assert.False(MlKem768KeyPair.TryEncapsulate([.. ek, 0], c, secret, isManaged));
        (ek[0], ek[1]) = (0xFF, 0xFF);
        Assert.False(MlKem768KeyPair.TryEncapsulate(ek, c, secret, isManaged));
        Assert.Equal(new byte[MlKem768.CiphertextSize], c);
        Assert.Equal(new byte[MlKem768.SharedSecretSize], secret);

        // The caller's own buffers are its own mistake.
        ek = pair.EncapsulationKey.ToArray();
        Assert.Throws<ArgumentException>(() => pair.TryDecapsulate(c, new byte[MlKem768.SharedSecretSize - 1]));
        Assert.Throws<ArgumentException>(() => MlKem768KeyPair.TryEncapsulate(ek, c, new byte[33], isManaged));
        Assert.Throws<ArgumentException>(() => MlKem768KeyPair.TryEncapsulate(ek, new byte[1], secret, isManaged));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_disposed_key_pair_decapsulates_nothing(bool isManaged)
    {
        if (!isManaged)
        {
            SkipWithoutPlatform();
        }

        MlKem768KeyPair pair = MlKem768KeyPair.Generate(isManaged);
        byte[] ek = pair.EncapsulationKey.ToArray();
        MLKem? platform = PlatformOf(pair);
        pair.Dispose();
        pair.Dispose();
        Assert.Throws<ObjectDisposedException>(() =>
            pair.TryDecapsulate(new byte[MlKem768.CiphertextSize], new byte[MlKem768.SharedSecretSize])
        );
        Assert.Equal(ek, pair.EncapsulationKey.ToArray());

        // The platform's key object is disposed of, and the pair does not keep it alive.
        Assert.Null(PlatformOf(pair));
        if (platform is not null)
        {
            Assert.Throws<ObjectDisposedException>(() => platform.ExportEncapsulationKey());
        }
    }

    [Fact]
    public void Every_managed_key_has_seeds_of_its_own()
    {
        using MlKem768KeyPair pair = MlKem768KeyPair.Generate(managed: true);
        using MlKem768KeyPair other = MlKem768KeyPair.Generate(managed: true);
        Assert.False(pair.EncapsulationKey.SequenceEqual(other.EncapsulationKey));

        // The seed z of the implicit rejection is the end of the decapsulation key.
        Assert.NotEqual(DecapsulationKeyOf(pair)![^MlKem768.SeedSize..], DecapsulationKeyOf(other)![^MlKem768.SeedSize..]);
    }

    // A pinned array counts as the oldest generation from the start; one that a collection may move starts in the youngest.
    [Fact]
    public void The_managed_key_is_never_moved_and_Dispose_clears_it()
    {
        MlKem768KeyPair pair = MlKem768KeyPair.Generate(managed: true);
        byte[] key = DecapsulationKeyOf(pair)!;
        Assert.Equal(GC.MaxGeneration, GC.GetGeneration(key));
        Assert.True(MlKem768.IsValidDecapsulationKey(key));
        pair.Dispose();
        Assert.Equal(new byte[MlKem768.DecapsulationKeySize], key);
    }

    [Fact]
    public void The_kernel_allocates_nothing()
    {
        Assert.SkipWhen(
            typeof(MlKem768).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "an unoptimized build allocates to read a constant table"
        );
        byte[] seed = Seed(1);
        byte[] ek = new byte[MlKem768.EncapsulationKeySize];
        byte[] dk = new byte[MlKem768.DecapsulationKeySize];
        byte[] c = new byte[MlKem768.CiphertextSize];
        byte[] k = new byte[MlKem768.SharedSecretSize];
        long before = 0;
        for (int round = 0; round < 3; round++)
        {
            before = GC.GetAllocatedBytesForCurrentThread();
            MlKem768.KeyGen(seed, seed, ek, dk);
            Assert.True(MlKem768.IsValidEncapsulationKey(ek));
            MlKem768.Encaps(ek, seed, c, k);
            MlKem768.Decaps(dk, c, k);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_decapsulationKey")]
    private static extern ref byte[]? DecapsulationKeyOf(MlKem768KeyPair pair);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_platform")]
    private static extern ref MLKem? PlatformOf(MlKem768KeyPair pair);

    private static void SkipWithoutPlatform() =>
        Assert.SkipUnless(MLKem.IsSupported, "the platform has no ML-KEM to compare with");

    private static void AssertEveryCase(string file, string kind, Func<JsonElement, bool> holds)
    {
        using JsonDocument vectors = JsonDocument.Parse(
            File.ReadAllBytes(RepositoryFiles.Path("tests/assets/verification/remote-vectors/" + file))
        );
        JsonElement cases = vectors.RootElement.GetProperty(kind);
        List<string> failing = [];
        foreach (JsonElement vector in cases.EnumerateArray())
        {
            bool isHeld = false;
            Exception? error = Record.Exception(() => isHeld = holds(vector));
            if (!isHeld)
            {
                failing.Add($"{vector.GetProperty("id")}{(error is null ? "" : $" ({error.GetType().Name})")}");
            }
        }

        Assert.True(cases.GetArrayLength() > 0, "no case was read");
        Assert.True(failing.Count == 0, "failing cases: " + string.Join(", ", failing));
    }

    private static bool IsValid(JsonElement vector) => vector.GetProperty("result").GetString() == "valid";

    private static bool Same(JsonElement vector, string field, byte[] actual) =>
        Bytes(vector, field).AsSpan().SequenceEqual(actual);

    private static byte[] Bytes(JsonElement vector, string field) =>
        Convert.FromHexString(vector.GetProperty(field).GetString()!);

    private static byte[] Seed(int number)
    {
        byte[] seed = new byte[MlKem768.SeedSize];
        new Random(number).NextBytes(seed);
        return seed;
    }

    private static int Remainder(long value) => (int)(((value % Q) + Q) % Q);

    private static (byte[] EncapsulationKey, byte[] DecapsulationKey) KeyGen(byte[] d, byte[] z)
    {
        byte[] ek = new byte[MlKem768.EncapsulationKeySize];
        byte[] dk = new byte[MlKem768.DecapsulationKeySize];
        MlKem768.KeyGen(d, z, ek, dk);
        return (ek, dk);
    }

    private static (byte[] Ciphertext, byte[] SharedSecret) Encaps(byte[] ek, byte[] m)
    {
        byte[] c = new byte[MlKem768.CiphertextSize];
        byte[] k = new byte[MlKem768.SharedSecretSize];
        MlKem768.Encaps(ek, m, c, k);
        return (c, k);
    }

    private static byte[] Decaps(byte[] dk, byte[] c)
    {
        byte[] k = new byte[MlKem768.SharedSecretSize];
        MlKem768.Decaps(dk, c, k);
        return k;
    }
}
