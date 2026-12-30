using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Tests.Remote.Cryptography;

public sealed class Ed25519Tests
{
    private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;

    // The order of the base point.
    private static readonly BigInteger L =
        BigInteger.Pow(2, 252) + BigInteger.Parse("27742317777372353535851937790883648493", CultureInfo.InvariantCulture);

    private sealed record Vector(string Name, string Seed, string PublicKey, string Message, string Signature);

    // RFC 8032 section 7.1.
    private static readonly Vector[] Vectors =
    [
        new(
            "TEST 1",
            "9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60",
            "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a",
            "",
            "e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24"
                + "655141438e7a100b"
        ),
        new(
            "TEST 2",
            "4ccd089b28ff96da9db6c346ec114e0f5b8a319f35aba624da8cf6ed4fb8a6fb",
            "3d4017c3e843895a92b70aa74d1b7ebc9c982ccf2ec4968cc0cd55f12af4660c",
            "72",
            "92a009a9f0d4cab8720e820b5f642540a2b27b5416503f8fb3762223ebdb69da085ac1e43e15996e458f3613d0f11d8c387b2eaeb4302aee"
                + "b00d291612bb0c00"
        ),
        new(
            "TEST 3",
            "c5aa8df43f9f837bedb7442f31dcb7b166d38535076f094b85ce3a2e0b4458f7",
            "fc51cd8e6218a1a38da47ed00230f0580816ed13ba3303ac5deb911548908025",
            "af82",
            "6291d657deec24024827e69c3abe01a30ce548a284743a445e3680d7db5ac3ac18ff9b538d16f290ae67f760984dc6594a7c15e9716ed28d"
                + "c027beceea1ec40a"
        ),
        new(
            "TEST 1024",
            "f5e5767cf153319517630f226876b86c8160cc583bc013744c6bf255f5cc0ee5",
            "278117fc144c72340f67d0f2316e8386ceffbf2b2428c9c51fef7c597f1d426e",
            "08b8b2b733424243760fe426a4b54908632110a66c2f6591eabd3345e3e4eb98fa6e264bf09efe12ee50f8f54e9f77b1e355f6c50544e23f"
                + "b1433ddf73be84d879de7c0046dc4996d9e773f4bc9efe5738829adb26c81b37c93a1b270b20329d658675fc6ea534e0810a4432826bf58c"
                + "941efb65d57a338bbd2e26640f89ffbc1a858efcb8550ee3a5e1998bd177e93a7363c344fe6b199ee5d02e82d522c4feba15452f80288a82"
                + "1a579116ec6dad2b3b310da903401aa62100ab5d1a36553e06203b33890cc9b832f79ef80560ccb9a39ce767967ed628c6ad573cb116dbef"
                + "efd75499da96bd68a8a97b928a8bbc103b6621fcde2beca1231d206be6cd9ec7aff6f6c94fcd7204ed3455c68c83f4a41da4af2b74ef5c53"
                + "f1d8ac70bdcb7ed185ce81bd84359d44254d95629e9855a94a7c1958d1f8ada5d0532ed8a5aa3fb2d17ba70eb6248e594e1a2297acbbb39d"
                + "502f1a8c6eb6f1ce22b3de1a1f40cc24554119a831a9aad6079cad88425de6bde1a9187ebb6092cf67bf2b13fd65f27088d78b7e883c8759"
                + "d2c4f5c65adb7553878ad575f9fad878e80a0c9ba63bcbcc2732e69485bbc9c90bfbd62481d9089beccf80cfe2df16a2cf65bd92dd597b07"
                + "07e0917af48bbb75fed413d238f5555a7a569d80c3414a8d0859dc65a46128bab27af87a71314f318c782b23ebfe808b82b0ce26401d2e22"
                + "f04d83d1255dc51addd3b75a2b1ae0784504df543af8969be3ea7082ff7fc9888c144da2af58429ec96031dbcad3dad9af0dcbaaaf268cb8"
                + "fcffead94f3c7ca495e056a9b47acdb751fb73e666c6c655ade8297297d07ad1ba5e43f1bca32301651339e22904cc8c42f58c30c04aafdb"
                + "038dda0847dd988dcda6f3bfd15c4b4c4525004aa06eeff8ca61783aacec57fb3d1f92b0fe2fd1a85f6724517b65e614ad6808d6f6ee34df"
                + "f7310fdc82aebfd904b01e1dc54b2927094b2db68d6f903b68401adebf5a7e08d78ff4ef5d63653a65040cf9bfd4aca7984a74d371459867"
                + "80fc0b16ac451649de6188a7dbdf191f64b5fc5e2ab47b57f7f7276cd419c17a3ca8e1b939ae49e488acba6b965610b5480109c8b17b80e1"
                + "b7b750dfc7598d5d5011fd2dcc5600a32ef5b52a1ecc820e308aa342721aac0943bf6686b64b2579376504ccc493d97e6aed3fb0f9cd71a4"
                + "3dd497f01f17c0e2cb3797aa2a2f256656168e6c496afc5fb93246f6b1116398a346f1a641f3b041e989f7914f90cc2c7fff357876e506b5"
                + "0d334ba77c225bc307ba537152f3f1610e4eafe595f6d9d90d11faa933a15ef1369546868a7f3a45a96768d40fd9d03412c091c6315cf4fd"
                + "e7cb68606937380db2eaaa707b4c4185c32eddcdd306705e4dc1ffc872eeee475a64dfac86aba41c0618983f8741c5ef68d3a101e8a3b8ca"
                + "c60c905c15fc910840b94c00a0b9d0",
            "0aab4c900501b3e24d7cdf4663326a3a87df5e4843b2cbdb67cbf6e460fec350aa5371b1508f9f4528ecea23c436d94b5e8fcd4f681e30a6"
                + "ac00a9704a188a03"
        ),
        new(
            "TEST SHA(abc)",
            "833fe62409237b9d62ec77587520911e9a759cec1d19755b7da901b96dca3d42",
            "ec172b93ad5e563bf4932c70e1245034c35467ef2efd4d64ebf819683467e2bf",
            "ddaf35a193617abacc417349ae20413112e6fa4e89a97ea20a9eeee64b55d39a2192992a274fc1a836ba3c23a3feebbd454d4423643ce80e"
                + "2a9ac94fa54ca49f",
            "dc2a4459e7369633a52b1bf277839a00201009a3efbf3ecb69bea2186c26b58909351fc9ac90b3ecfdfbc7c66431e0303dca179c138ac17a"
                + "d9bef1177331a704"
        ),
    ];

    [Fact]
    public void The_vectors_of_rfc_8032_section_7_1()
    {
        foreach (Vector vector in Vectors)
        {
            byte[] seed = Hex(vector.Seed);
            byte[] message = Hex(vector.Message);
            byte[] publicKey = new byte[Ed25519.PublicKeySize];
            Ed25519.PublicKey(seed, publicKey);
            byte[] signature = new byte[Ed25519.SignatureSize];
            Ed25519.Sign(seed, publicKey, message, signature);

            Assert.Equal((vector.Name, vector.PublicKey), (vector.Name, Convert.ToHexStringLower(publicKey)));
            Assert.Equal((vector.Name, vector.Signature), (vector.Name, Convert.ToHexStringLower(signature)));
            Assert.True(Ed25519.Verify(publicKey, message, signature), vector.Name);
        }
    }

    // Wycheproof calls a signature under a key of small or mixed order "acceptable". Those it holds satisfy the equation without
    // the cofactor too, and OpenSSH accepts such keys, so the kernel does. A signature of another length never reaches it.
    [Fact]
    public void Every_wycheproof_case()
    {
        List<string> failing = [];
        int accepted = 0;
        int refused = 0;
        using JsonDocument vectors = JsonDocument.Parse(
            File.ReadAllBytes(RepositoryFiles.Path("tests/assets/verification/remote-vectors/ed25519.json"))
        );
        foreach (JsonElement vector in vectors.RootElement.GetProperty("cases").EnumerateArray())
        {
            byte[] publicKey = Hex(vector.GetProperty("publicKey").GetString()!);
            byte[] message = Hex(vector.GetProperty("message").GetString()!);
            byte[] signature = Hex(vector.GetProperty("signature").GetString()!);
            bool isExpected = vector.GetProperty("result").GetString() != "invalid";
            bool isAccepted = false;
            if (signature.Length == Ed25519.SignatureSize)
            {
                isAccepted = Ed25519.Verify(publicKey, message, signature);
            }
            else
            {
                Assert.Throws<ArgumentException>(() => Ed25519.Verify(publicKey, message, signature));
            }

            if (isAccepted != isExpected)
            {
                failing.Add(vector.GetProperty("id").ToString());
            }

            _ = isAccepted ? accepted++ : refused++;
        }

        Assert.True(failing.Count == 0, "failing cases: " + string.Join(", ", failing));
        Assert.True(accepted > 0 && refused > 0, $"{accepted} cases were accepted and {refused} refused");
    }

    [Fact]
    public void A_change_to_any_part_is_refused()
    {
        Vector vector = Vectors[2];
        byte[] publicKey = Hex(vector.PublicKey);
        byte[] message = Hex(vector.Message);
        byte[] signature = Hex(vector.Signature);
        Assert.True(Ed25519.Verify(publicKey, message, signature));

        foreach (byte[] part in new[] { publicKey, message, signature })
        {
            for (int i = 0; i < part.Length; i++)
            {
                part[i] ^= 1;
                Assert.False(Ed25519.Verify(publicKey, message, signature), $"byte {i} of {part.Length}");
                part[i] ^= 1;
            }
        }

        Assert.False(Ed25519.Verify(publicKey, [], signature));
        Assert.False(Ed25519.Verify(publicKey, [.. message, 0], signature));
        Assert.True(Ed25519.Verify(publicKey, message, signature));
    }

    // S + L gives the same point as S, so the equation holds for it, and only the check of the range makes a signature unique.
    [Fact]
    public void A_scalar_that_is_not_below_the_order_is_refused()
    {
        foreach (Vector vector in Vectors)
        {
            byte[] signature = Hex(vector.Signature);
            var s = new BigInteger(signature.AsSpan(32), isUnsigned: true);
            for (BigInteger alias = s + L; alias < BigInteger.Pow(2, 256); alias += L)
            {
                Encode(alias).CopyTo(signature, 32);
                Assert.False(Ed25519.Verify(Hex(vector.PublicKey), Hex(vector.Message), signature), $"{vector.Name}: {alias}");
            }
        }
    }

    // Under the identity as a key, S * B is the right R for every message, so the signature with S = 1 and R = B verifies
    // whenever the key is taken for the identity. RFC 8032 section 5.1.3 allows it one encoding: y = 1 is below the prime and,
    // because x is zero, without the sign bit.
    [Fact]
    public void A_public_key_has_one_encoding()
    {
        byte[] forgery = [.. Encode(4 * BigInteger.ModPow(5, P - 2, P) % P), .. Encode(1)];
        byte[] negative = Encode(1);
        negative[31] |= 0x80;
        byte[] unreduced = Encode(P + 1);
        byte[] unreducedAndNegative = Encode(P + 1);
        unreducedAndNegative[31] |= 0x80;

        Assert.True(Ed25519.Verify(Encode(1), "any"u8, forgery));
        Assert.False(Ed25519.Verify(negative, "any"u8, forgery), "x = 0 with the sign bit");
        Assert.False(Ed25519.Verify(unreduced, "any"u8, forgery), "y = p + 1");
        Assert.False(Ed25519.Verify(unreducedAndNegative, "any"u8, forgery), "y = p + 1 with the sign bit");
    }

    [Fact]
    public void Bytes_that_encode_no_point_are_refused()
    {
        foreach (BigInteger y in new[] { 2, 7, 8, P, P + 1, P + 3, P + 18 })
        {
            Assert.False(Ed25519Point.TryDecode(Encode(y), out _), $"y = {y}");
        }

        // The two points with x = 0 are read without the sign bit and refused with it; every other y has both signs.
        foreach (BigInteger y in new[] { 0, 1, 3, P - 1 })
        {
            byte[] bytes = Encode(y);
            Assert.True(Ed25519Point.TryDecode(bytes, out Ed25519Point point), $"y = {y}");
            Assert.Equal(bytes, Encoding(point));

            bytes[31] |= 0x80;
            bool isNegativeAPoint = y != 1 && y != P - 1;
            Assert.Equal(isNegativeAPoint, Ed25519Point.TryDecode(bytes, out point));
            if (isNegativeAPoint)
            {
                Assert.Equal(bytes, Encoding(point));
            }
        }
    }

    [Fact]
    public void A_signature_may_replace_its_inputs()
    {
        Vector vector = Vectors[4];
        byte[] seed = Hex(vector.Seed);
        byte[] publicKey = Hex(vector.PublicKey);
        byte[] messageThenSignature = Hex(vector.Message);
        Ed25519.Sign(seed, publicKey, messageThenSignature, messageThenSignature);
        Assert.Equal(vector.Signature, Convert.ToHexStringLower(messageThenSignature));

        byte[] keysThenSignature = [.. publicKey, .. seed];
        Ed25519.Sign(keysThenSignature.AsSpan(32), keysThenSignature.AsSpan(0, 32), Hex(vector.Message), keysThenSignature);
        Assert.Equal(vector.Signature, Convert.ToHexStringLower(keysThenSignature));

        Ed25519.PublicKey(seed, seed);
        Assert.Equal(publicKey, seed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    [InlineData(63)]
    [InlineData(65)]
    public void A_span_of_another_length_is_the_callers_fault(int length)
    {
        byte[] wrong = new byte[length];
        byte[] key = new byte[Ed25519.PublicKeySize];
        byte[] signature = new byte[Ed25519.SignatureSize];
        Assert.Throws<ArgumentException>(() => Ed25519.PublicKey(wrong, key));
        Assert.Throws<ArgumentException>(() => Ed25519.PublicKey(key, wrong));
        Assert.Throws<ArgumentException>(() => Ed25519.Sign(wrong, key, [], signature));
        Assert.Throws<ArgumentException>(() => Ed25519.Sign(key, wrong, [], signature));
        Assert.Throws<ArgumentException>(() => Ed25519.Sign(key, key, [], wrong));
        Assert.Throws<ArgumentException>(() => Ed25519.Verify(wrong, [], signature));
        Assert.Throws<ArgumentException>(() => Ed25519.Verify(key, [], wrong));
    }

    [Fact]
    public void Scalars_reduce_as_the_integers_do()
    {
        BigInteger bound = BigInteger.Pow(2, 512);
        List<BigInteger> values = [0, 1, L - 1, L, L + 1, (2 * L) - 1, 2 * L, (3 * L) - 1, 3 * L, bound - 1];

        // The largest multiple of L that fits, whose quotient is the hardest to estimate, and its neighbours.
        BigInteger multiple = (bound - 1) / L * L;
        values.AddRange([multiple - 1, multiple, multiple + 1, multiple - L, BigInteger.Pow(2, 288) - 1, BigInteger.Pow(2, 288)]);
        values.AddRange(Pseudorandom(64, 200));

        Span<uint> reduced = stackalloc uint[Ed25519Scalar.LimbCount];
        foreach (BigInteger value in values)
        {
            byte[] hash = new byte[64];
            Assert.True(value.TryWriteBytes(hash, out _, isUnsigned: true));
            Ed25519Scalar.Reduce(hash, reduced);
            Assert.Equal(value % L, Value(reduced));
        }
    }

    [Fact]
    public void A_product_and_a_sum_reduce_as_the_integers_do()
    {
        // A clamped scalar is not reduced, and the largest value eight limbs hold is the largest the function takes.
        BigInteger[] values =
        [
            0,
            1,
            L - 1,
            BigInteger.Pow(2, 254),
            BigInteger.Pow(2, 255) - 8,
            BigInteger.Pow(2, 256) - 1,
            .. Pseudorandom(32, 3),
        ];
        Span<uint> result = stackalloc uint[Ed25519Scalar.LimbCount];
        foreach (BigInteger a in values)
        {
            foreach (BigInteger b in values)
            {
                foreach (BigInteger c in values)
                {
                    Ed25519Scalar.MultiplyAdd(Limbs(a), Limbs(b), Limbs(c), result);
                    Assert.Equal(((a * b) + c) % L, Value(result));
                }
            }
        }
    }

    [Fact]
    public void Only_a_scalar_below_the_order_is_reduced()
    {
        foreach (BigInteger value in new[] { 0, 1, L - 1, L - BigInteger.Pow(2, 32), BigInteger.Pow(2, 252) - 1 })
        {
            Assert.True(Ed25519Scalar.IsReduced(Limbs(value)), $"{value}");
        }

        foreach (
            BigInteger value in new[] { L, L + 1, L + BigInteger.Pow(2, 32), BigInteger.Pow(2, 253), BigInteger.Pow(2, 256) - 1 }
        )
        {
            Assert.False(Ed25519Scalar.IsReduced(Limbs(value)), $"{value}");
        }
    }

    [Fact]
    public void Signed_bits_add_up_to_the_scalar()
    {
        Span<uint> bits = stackalloc uint[Ed25519Scalar.LimbCount];
        foreach (BigInteger scalar in Scalars())
        {
            Ed25519Scalar.ToSignedBits(Limbs(scalar), bits);

            // The sum of 2^i over the set bits less that over the clear ones.
            BigInteger set = Value(bits);
            BigInteger clear = BigInteger.Pow(2, 256) - 1 - set;
            Assert.Equal(BigInteger.Zero, (set - clear - scalar) % L);
        }
    }

    [Fact]
    public void Non_adjacent_digits_add_up_to_the_scalar()
    {
        Span<sbyte> digits = stackalloc sbyte[256];
        foreach (BigInteger scalar in Scalars().Where(scalar => scalar < L))
        {
            Ed25519Scalar.ToNonAdjacentForm(Limbs(scalar), digits);
            BigInteger sum = BigInteger.Zero;
            int next = 0;
            for (int i = 0; i < digits.Length; i++)
            {
                if (digits[i] == 0)
                {
                    continue;
                }

                Assert.True(int.IsOddInteger(digits[i]) && Math.Abs(digits[i]) < 16, $"digit {digits[i]}");
                Assert.True(i >= next, $"{scalar} has a digit at {i} and one less than five places below it");
                next = i + 5;
                sum += digits[i] * BigInteger.Pow(2, i);
            }

            Assert.Equal(scalar, sum);
        }
    }

    // The two multiplications share the addition and nothing else: neither the digits nor the table.
    [Fact]
    public void Both_multiplications_of_the_base_point_agree()
    {
        foreach (BigInteger scalar in Scalars())
        {
            Ed25519Point.MultiplyBase(Limbs(scalar), out Ed25519Point constantTime);
            Ed25519Point.SubtractMultiple(Limbs(scalar % L), Limbs(0), constantTime, out Ed25519Point variableTime);
            Assert.Equal(Encoding(variableTime), Encoding(constantTime));
        }
    }

    [Fact]
    public void Known_multiples_of_the_base_point()
    {
        byte[] basePoint = Encode(4 * BigInteger.ModPow(5, P - 2, P) % P);
        byte[] negated = [.. basePoint];
        negated[31] |= 0x80;
        byte[] identity = Encode(1);
        (BigInteger Scalar, byte[] Expected)[] multiples =
        [
            (0, identity),
            (1, basePoint),
            (L - 1, negated),
            (L, identity),
            (L + 1, basePoint),
        ];
        foreach ((BigInteger scalar, byte[] expected) in multiples)
        {
            Ed25519Point.MultiplyBase(Limbs(scalar), out Ed25519Point product);
            Assert.Equal(expected, Encoding(product));
        }

        // s * B - k * P with B for P, where an addition meets equal points and opposite ones.
        Assert.True(Ed25519Point.TryDecode(basePoint, out Ed25519Point point));
        (BigInteger S, BigInteger K)[] pairs = [(0, 0), (0, 1), (1, 1), (1, L - 1), (2, L - 1), (L - 3, 5), (15, 15), (31, 1)];
        foreach ((BigInteger s, BigInteger k) in pairs)
        {
            Ed25519Point.SubtractMultiple(Limbs(s), Limbs(k), point, out Ed25519Point difference);
            Ed25519Point.MultiplyBase(Limbs((s - k + L) % L), out Ed25519Point expected);
            Assert.Equal(Encoding(expected), Encoding(difference));
        }
    }

    // The coordinates of a nonce's multiple tell more of the nonce than the point does, those a formula left behind too.
    [Fact]
    public void Clearing_a_point_leaves_nothing_of_it()
    {
        Ed25519Point.MultiplyBase(Limbs(L - 2), out Ed25519Point point);
        point.Encode(new byte[Ed25519Point.EncodedSize]);
        Assert.NotEqual(Encoding(Ed25519Point.Identity), Encoding(point));

        point.Clear();
        Assert.False(MemoryMarshal.AsBytes(new ReadOnlySpan<Ed25519Point>(in point)).ContainsAnyExcept((byte)0));
    }

    // How many times a carried element's limbs those of E, F, G and H reach, and those of an addend's Y + X, Y - X, 2Z and 2dT.
    private static readonly uint[] PointBounds = [4, 5, 3, 2];
    private static readonly uint[] AddendBounds = [3, 3, 2, 1];

    // The formulas of RFC 8032 section 5.1.4 at the corners, where every limb is zero or at its bound: they hold for any field
    // elements, a point or not, and what they give is within the bounds again.
    [Fact]
    public void A_doubling_and_an_addition_are_exact_at_the_largest_limbs()
    {
        for (int corner = 0; corner < 256; corner++)
        {
            Ed25519Point point = default;
            Span<Field25519> factors = MemoryMarshal.CreateSpan(ref point.E, 4);
            Ed25519Point.Addend addend = default;
            Span<Field25519> parts = MemoryMarshal.CreateSpan(ref addend.YPlusX, 4);
            for (int i = 0; i < 4; i++)
            {
                factors[i] = Filled((corner >> i & 1) != 0 ? PointBounds[i] : 0);
                parts[i] = Filled((corner >> (4 + i) & 1) != 0 ? AddendBounds[i] : 0);
            }

            BigInteger x = Value(point.E) * Value(point.F);
            BigInteger y = Value(point.G) * Value(point.H);
            BigInteger z = Value(point.F) * Value(point.G);
            BigInteger t = Value(point.E) * Value(point.H);

            BigInteger a = (y - x) * Value(addend.YMinusX);
            BigInteger b = (y + x) * Value(addend.YPlusX);
            BigInteger c = t * Value(addend.T2D);
            BigInteger d = z * Value(addend.Z2);
            Ed25519Point sum = point;
            Ed25519Point.Addend operand = addend;
            sum.Add(ref operand, 0);
            AssertFactors([b - a, d - c, d + c, b + a], sum, $"the sum at corner {corner}");

            // The opposite of the addend has Y + X and Y - X swapped and -T for T.
            a = (y - x) * Value(addend.YPlusX);
            b = (y + x) * Value(addend.YMinusX);
            Ed25519Point difference = point;
            operand = addend;
            difference.Add(ref operand, 1);
            AssertFactors([b - a, d + c, d - c, b + a], difference, $"the difference at corner {corner}");

            Ed25519Point twice = point;
            twice.Double();
            BigInteger h = (x * x) + (y * y);
            BigInteger g = (x * x) - (y * y);
            AssertFactors([h - ((x + y) * (x + y)), (2 * z * z) + g, g, h], twice, $"the double at corner {corner}");
        }
    }

    private static void AssertFactors(ReadOnlySpan<BigInteger> expected, Ed25519Point point, string name)
    {
        Span<Field25519> factors = MemoryMarshal.CreateSpan(ref point.E, 4);
        for (int i = 0; i < 4; i++)
        {
            Assert.True(((Value(factors[i]) - expected[i]) % P).IsZero, $"{name}: factor {i}");
            Field25519 bound = Filled(PointBounds[i]);
            Span<uint> limbs = MemoryMarshal.CreateSpan(ref factors[i].L0, 10);
            Span<uint> largest = MemoryMarshal.CreateSpan(ref bound.L0, 10);
            for (int limb = 0; limb < limbs.Length; limb++)
            {
                Assert.True(limbs[limb] <= largest[limb], $"{name}: limb {limb} of factor {i}");
            }
        }
    }

    private static Field25519 Filled(uint times)
    {
        Field25519 a = default;
        Span<uint> limbs = MemoryMarshal.CreateSpan(ref a.L0, 10);
        for (int i = 0; i < limbs.Length; i++)
        {
            limbs[i] = times * ((int.IsOddInteger(i) ? 1U << 25 : 1U << 26) + (1U << 13) - 1);
        }

        return a;
    }

    // Scalars at the ends of the range and pseudorandom ones, those a clamped seed gives among them.
    private static IEnumerable<BigInteger> Scalars() =>
        [
            0,
            1,
            2,
            31,
            32,
            L - 1,
            L,
            L + 1,
            (L - 1) / 2,
            BigInteger.Pow(2, 252) - 1,
            BigInteger.Pow(2, 252),
            BigInteger.Pow(2, 254),
            BigInteger.Pow(2, 255) - 8,
            BigInteger.Pow(2, 256) - 1,
            .. Pseudorandom(32, 20),
            .. Pseudorandom(32, 20).Select(value => value % L),
        ];

    private static IEnumerable<BigInteger> Pseudorandom(int length, int count)
    {
        var random = new Random(8032);
        byte[] bytes = new byte[length];
        for (int i = 0; i < count; i++)
        {
            random.NextBytes(bytes);
            yield return new BigInteger(bytes, isUnsigned: true);
        }
    }

    private static byte[] Encoding(Ed25519Point point)
    {
        byte[] bytes = new byte[Ed25519.PublicKeySize];
        point.Encode(bytes);
        return bytes;
    }

    private static BigInteger Value(in Field25519 a)
    {
        byte[] bytes = new byte[32];
        Field25519.ToBytes(a, bytes);
        return new BigInteger(bytes, isUnsigned: true);
    }

    private static BigInteger Value(ReadOnlySpan<uint> limbs)
    {
        BigInteger value = BigInteger.Zero;
        for (int i = limbs.Length - 1; i >= 0; i--)
        {
            value = (value << 32) + limbs[i];
        }

        return value;
    }

    private static uint[] Limbs(BigInteger value)
    {
        uint[] limbs = new uint[Ed25519Scalar.LimbCount];
        for (int i = 0; i < limbs.Length; i++)
        {
            limbs[i] = (uint)(value >> (32 * i) & uint.MaxValue);
        }

        return limbs;
    }

    private static byte[] Encode(BigInteger value)
    {
        byte[] bytes = new byte[32];
        Assert.True(value.TryWriteBytes(bytes, out _, isUnsigned: true));
        return bytes;
    }

    private static byte[] Hex(string hex) => Convert.FromHexString(hex);
}
