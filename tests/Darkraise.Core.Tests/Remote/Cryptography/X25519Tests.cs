using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Tests.Remote.Cryptography;

public sealed class X25519Tests
{
    private const string BasePoint = "0900000000000000000000000000000000000000000000000000000000000000";

    private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;

    // The second point has bit 255 set, which the function ignores.
    [Theory]
    [InlineData(
        "a546e36bf0527c9d3b16154b82465edd62144c0ac1fc5a18506a2244ba449ac4",
        "e6db6867583030db3594c1a424b15f7c726624ec26b3353b10a903a6d0ab1c4c",
        "c3da55379de9c6908e94ea4df28d084f32eccf03491c71f754b4075577a28552"
    )]
    [InlineData(
        "4b66e9d4d1b4673c5ad22691957d6af5c11b6421e0ea01d42ca4169e7918ba0d",
        "e5210f12786811d3f4b7959d0538ae2c31dbe7106fc03c3efc4cd549c715a493",
        "95cbde9476e8907d7aade45cb4b873f88b595a68799fa152e6f8f7647aac7957"
    )]
    public void The_vectors_of_rfc_7748_section_5_2(string scalar, string point, string expected)
    {
        byte[] result = new byte[X25519.KeySize];
        Assert.True(X25519.TryAgree(Hex(scalar), Hex(point), result));
        Assert.Equal(expected, Convert.ToHexStringLower(result));
    }

    // RFC 7748 section 5.2: the result becomes the next scalar and the scalar the next point, from the base point on.
    [Fact]
    public void The_iterated_vector_of_rfc_7748_after_one_and_after_a_thousand_rounds()
    {
        byte[] scalar = Hex(BasePoint);
        byte[] point = Hex(BasePoint);
        byte[] result = new byte[X25519.KeySize];
        for (int round = 1; round <= 1000; round++)
        {
            Assert.True(X25519.TryAgree(scalar, point, result));
            (point, scalar, result) = (scalar, result, point);
            if (round == 1)
            {
                Assert.Equal(
                    "422c8e7a6227d7bca1350b3e2bb7279f7897b87bb6854b783c60e80311ae3079",
                    Convert.ToHexStringLower(scalar)
                );
            }
        }

        Assert.Equal("684cf59ba83309552800ef566f2f4d3c1c3887c49360e3875f2eb94d99532c51", Convert.ToHexStringLower(scalar));
    }

    [Fact]
    public void The_key_exchange_of_rfc_7748_section_6_1()
    {
        byte[] alice = Hex("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a");
        byte[] bob = Hex("5dab087e624a8a4b79e17f8b83800ee66f3bb1292618b6fd1c2f8b27ff88e0eb");
        byte[] alicePublic = new byte[X25519.KeySize];
        byte[] bobPublic = new byte[X25519.KeySize];
        X25519.PublicKey(alice, alicePublic);
        X25519.PublicKey(bob, bobPublic);
        Assert.Equal("8520f0098930a754748b7ddcb43ef75a0dbf3a0d26381af4eba4a98eaa9b4e6a", Convert.ToHexStringLower(alicePublic));
        Assert.Equal("de9edb7d7b7dc1b4d35b61c2ece435373f8343c85b78674dadfc7e146f882b4f", Convert.ToHexStringLower(bobPublic));

        byte[] secret = new byte[X25519.KeySize];
        Assert.True(X25519.TryAgree(alice, bobPublic, secret));
        Assert.Equal("4a5d9d5ba4ce2de1728e3bf480350f25e07e21c947d19e3376f09b3c1e161742", Convert.ToHexStringLower(secret));
        Assert.True(X25519.TryAgree(bob, alicePublic, secret));
        Assert.Equal("4a5d9d5ba4ce2de1728e3bf480350f25e07e21c947d19e3376f09b3c1e161742", Convert.ToHexStringLower(secret));
    }

    // Wycheproof calls points of the twist, non-canonical values and points of small order "acceptable". RFC 7748 defines a
    // result for each, so the kernel gives it, and refuses the zero that a point of small order leads to.
    [Fact]
    public void Every_wycheproof_case()
    {
        List<string> failing = [];
        int agreed = 0;
        int refused = 0;
        using JsonDocument vectors = JsonDocument.Parse(
            File.ReadAllBytes(RepositoryFiles.Path("tests/assets/verification/remote-vectors/x25519.json"))
        );
        foreach (JsonElement vector in vectors.RootElement.GetProperty("cases").EnumerateArray())
        {
            byte[] expected = Hex(vector.GetProperty("shared").GetString()!);
            bool isZero = !expected.AsSpan().ContainsAnyExcept((byte)0);
            byte[] secret = Enumerable.Repeat((byte)0xA5, X25519.KeySize).ToArray();
            bool accepted = X25519.TryAgree(
                Hex(vector.GetProperty("private").GetString()!),
                Hex(vector.GetProperty("public").GetString()!),
                secret
            );
            if (accepted == isZero || !secret.AsSpan().SequenceEqual(expected))
            {
                failing.Add(vector.GetProperty("id").ToString());
            }

            _ = accepted ? agreed++ : refused++;
        }

        Assert.True(failing.Count == 0, "failing cases: " + string.Join(", ", failing));
        Assert.True(agreed > 0 && refused > 0, $"{agreed} cases agreed and {refused} were refused");
    }

    // The points whose order divides 8 on the curve or 4 on its twist, in every encoding they have below 2^255.
    [Fact]
    public void A_point_of_small_order_is_refused_and_the_output_cleared()
    {
        BigInteger[] points =
        [
            0,
            1,
            BigInteger.Parse(
                "325606250916557431795983626356110631294008115727848805560023387167927233504",
                CultureInfo.InvariantCulture
            ),
            BigInteger.Parse(
                "39382357235489614581723060781553021112529911719440698176882885853963445705823",
                CultureInfo.InvariantCulture
            ),
            P - 1,
            P,
            P + 1,
        ];
        byte[] privateKey = new byte[X25519.KeySize];
        X25519.GeneratePrivateKey(privateKey);
        foreach (BigInteger point in points)
        {
            string name = $"{point} under the private key {Convert.ToHexStringLower(privateKey)}";
            byte[] secret = Enumerable.Repeat((byte)0xA5, X25519.KeySize).ToArray();
            Assert.False(X25519.TryAgree(privateKey, Encode(point), secret), name);
            Assert.False(secret.AsSpan().ContainsAnyExcept((byte)0), name);
        }
    }

    [Fact]
    public void A_point_is_read_modulo_the_prime_and_without_its_top_bit()
    {
        byte[] privateKey = Hex("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a");
        byte[] publicKey = new byte[X25519.KeySize];
        X25519.PublicKey(privateKey, publicKey);

        byte[] withTheTopBit = Encode(9);
        withTheTopBit[31] |= 0x80;
        foreach (byte[] point in new[] { Encode(9), withTheTopBit, Encode(P + 9) })
        {
            byte[] secret = new byte[X25519.KeySize];
            Assert.True(X25519.TryAgree(privateKey, point, secret));
            Assert.Equal(publicKey, secret);
        }
    }

    [Fact]
    public void Two_generated_keys_differ_and_agree()
    {
        byte[] first = new byte[X25519.KeySize];
        byte[] second = new byte[X25519.KeySize];
        X25519.GeneratePrivateKey(first);
        X25519.GeneratePrivateKey(second);

        // Every part of a key is random: eight bytes of two keys are the same once in 2^64 runs.
        for (int at = 0; at < X25519.KeySize; at += 8)
        {
            Assert.NotEqual(first.AsSpan(at, 8).ToArray(), second.AsSpan(at, 8).ToArray());
        }

        byte[] firstPublic = new byte[X25519.KeySize];
        byte[] secondPublic = new byte[X25519.KeySize];
        X25519.PublicKey(first, firstPublic);
        X25519.PublicKey(second, secondPublic);
        byte[] firstSecret = new byte[X25519.KeySize];
        byte[] secondSecret = new byte[X25519.KeySize];
        Assert.True(X25519.TryAgree(first, secondPublic, firstSecret));
        Assert.True(X25519.TryAgree(second, firstPublic, secondSecret));
        Assert.True(
            firstSecret.AsSpan().SequenceEqual(secondSecret),
            $"{Convert.ToHexStringLower(first)} and {Convert.ToHexStringLower(second)} reach different secrets"
        );
        Assert.NotEqual(firstPublic, firstSecret);
    }

    [Fact]
    public void A_result_may_replace_an_input()
    {
        byte[] privateKey = Hex("a546e36bf0527c9d3b16154b82465edd62144c0ac1fc5a18506a2244ba449ac4");
        byte[] point = Hex("e6db6867583030db3594c1a424b15f7c726624ec26b3353b10a903a6d0ab1c4c");
        byte[] secret = new byte[X25519.KeySize];
        Assert.True(X25519.TryAgree(privateKey, point, secret));

        Assert.True(X25519.TryAgree(privateKey, point, point));
        Assert.Equal(secret, point);

        byte[] publicKey = new byte[X25519.KeySize];
        X25519.PublicKey(privateKey, publicKey);
        X25519.PublicKey(privateKey, privateKey);
        Assert.Equal(publicKey, privateKey);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    public void A_span_of_another_length_is_the_callers_fault(int length)
    {
        byte[] wrong = new byte[length];
        byte[] key = new byte[X25519.KeySize];
        Assert.Throws<ArgumentException>(() => X25519.GeneratePrivateKey(wrong));
        Assert.Throws<ArgumentException>(() => X25519.PublicKey(wrong, key));
        Assert.Throws<ArgumentException>(() => X25519.PublicKey(key, wrong));
        Assert.Throws<ArgumentException>(() => X25519.TryAgree(wrong, key, key));
        Assert.Throws<ArgumentException>(() => X25519.TryAgree(key, wrong, key));
        Assert.Throws<ArgumentException>(() => X25519.TryAgree(key, key, wrong));
    }

    // The state between two steps is carried. Its corners, where every limb is zero or the largest a carried element has, hold
    // the largest sums and differences a step makes of it. The formulas are those of RFC 7748 section 5.
    [Fact]
    public void A_step_of_the_ladder_is_exact_at_the_largest_limbs()
    {
        Field25519 largest = default;
        Span<uint> limbs = MemoryMarshal.CreateSpan(ref largest.L0, 10);
        for (int i = 0; i < limbs.Length; i++)
        {
            limbs[i] = (int.IsOddInteger(i) ? 1U << 25 : 1U << 26) + (1U << 13) - 1;
        }

        BigInteger x1 = Value(largest);
        for (int corner = 0; corner < 16; corner++)
        {
            var ladder = new X25519.Ladder
            {
                X2 = (corner & 1) != 0 ? largest : default,
                Z2 = (corner & 2) != 0 ? largest : default,
                X3 = (corner & 4) != 0 ? largest : default,
                Z3 = (corner & 8) != 0 ? largest : default,
            };
            BigInteger a = Value(ladder.X2) + Value(ladder.Z2);
            BigInteger b = Value(ladder.X2) - Value(ladder.Z2);
            BigInteger da = (Value(ladder.X3) - Value(ladder.Z3)) * a;
            BigInteger cb = (Value(ladder.X3) + Value(ladder.Z3)) * b;
            BigInteger e = (a * a) - (b * b);

            ladder.Step(largest);
            Assert.Equal(a * a * b * b % P, Value(ladder.X2));
            Assert.Equal(e * ((a * a) + (121665 * e)) % P, Value(ladder.Z2));
            Assert.Equal((da + cb) * (da + cb) % P, Value(ladder.X3));
            Assert.Equal(x1 * (da - cb) * (da - cb) % P, Value(ladder.Z3));
        }
    }

    private static BigInteger Value(in Field25519 a)
    {
        byte[] bytes = new byte[32];
        Field25519.ToBytes(a, bytes);
        return new BigInteger(bytes, isUnsigned: true);
    }

    private static byte[] Encode(BigInteger value)
    {
        byte[] bytes = new byte[32];
        Assert.True(value.TryWriteBytes(bytes, out _, isUnsigned: true));
        return bytes;
    }

    private static byte[] Hex(string hex) => Convert.FromHexString(hex);
}
