using System.Numerics;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Tests.Remote.Cryptography;

// The oracle is BigInteger.ModPow, which has nothing in common with the kernel: it reduces by Barrett's method, where the
// kernel multiplies in Montgomery form. An exponent as long as the modulus of a group is too slow for it and is checked by
// Fermat's theorem.
public sealed class ModularExponentiationTests
{
    private readonly Random _random = new(3526);

    [Theory]
    [InlineData(2048, 2)]
    [InlineData(4096, 2)]
    [InlineData(8192, 1)]
    public void Agrees_with_the_platform_at_the_edges_of_a_group(int bits, int exponentSize)
    {
        BigInteger prime = Rfc3526.Prime(bits);
        BigInteger allOnes = PowerOfTwo(8 * exponentSize) - 1;
        (string Name, BigInteger Value)[] values =
        [
            ("0", 0),
            ("1", 1),
            ("p - 2", prime - 2),
            ("p - 1", prime - 1),
            ("p", prime),
            ("the highest bit", PowerOfTwo(bits - 1)),
            ("all ones", PowerOfTwo(bits) - 1),
        ];
        (string Name, BigInteger Value)[] exponents =
        [
            ("0", 0),
            ("1", 1),
            ("the highest bit", PowerOfTwo((8 * exponentSize) - 1)),
            ("all ones", allOnes),
            ("a random number", RandomNumber(8 * exponentSize)),
        ];

        List<string> failures = [];
        foreach ((string name, BigInteger value) in values)
        {
            Compare(failures, $"{name} to all ones", value, allOnes, exponentSize, prime);
        }

        foreach ((string name, BigInteger exponent) in exponents)
        {
            Compare(failures, $"a random number to {name}", RandomNumber(bits), exponent, exponentSize, prime);
        }

        Compare(failures, "0 to 0", 0, 0, exponentSize, prime);
        AssertNone(failures);
    }

    [Fact]
    public void An_exponent_as_long_as_the_modulus_obeys_fermats_theorem()
    {
        BigInteger prime = Rfc3526.Prime(2048);
        BigInteger value = RandomNumber(2040);

        Assert.Equal(BigInteger.One, Compute(value, prime - 1, 256, prime));
        Assert.Equal(BigInteger.One, Compute(value, prime - 2, 256, prime) * value % prime);
    }

    // The highest limb of a modulus may be full or hold a single bit. A sum passes 2^(64 * limbs) on the way only when the
    // modulus is close to that.
    [Fact]
    public void Agrees_with_the_platform_for_an_odd_modulus_of_any_shape()
    {
        List<string> failures = [];
        foreach (int bits in (int[])[1024, 1025, 1087, 1088, 1536, 2047, 3071, 5000, 8191])
        {
            (string Name, BigInteger Value)[] moduli =
            [
                ("random", PowerOfTwo(bits - 1) | RandomNumber(bits - 1) | 1),
                ("largest", PowerOfTwo(bits) - 1),
                ("smallest", PowerOfTwo(bits - 1) + 1),
            ];
            foreach ((string name, BigInteger modulus) in moduli)
            {
                int size = modulus.GetByteCount(isUnsigned: true);
                Compare(failures, $"the {name} modulus of {bits} bits", RandomNumber(8 * size), RandomNumber(16), 2, modulus);
            }
        }

        AssertNone(failures);
    }

    [Fact]
    public void Agrees_with_the_platform_for_a_long_exponent()
    {
        BigInteger modulus = PowerOfTwo(1023) | RandomNumber(1023) | 1;
        List<string> failures = [];
        Compare(failures, "all ones", RandomNumber(1024), PowerOfTwo(1024) - 1, 128, modulus);
        Compare(failures, "the highest bit", RandomNumber(1024), PowerOfTwo(1023), 128, modulus);
        Compare(failures, "a random number", RandomNumber(1024), RandomNumber(1032), 129, modulus);
        AssertNone(failures);
    }

    // Only a modulus with factors has such powers. The product then comes out as the modulus itself, which has to be taken
    // off once more.
    [Fact]
    public void A_power_the_modulus_divides_is_zero()
    {
        foreach (int bits in (int[])[520, 1024])
        {
            BigInteger root = PowerOfTwo(bits - 1) | RandomNumber(bits - 1) | 1;
            BigInteger modulus = root * root;

            Assert.Equal(root, Compute(root, 1, 1, modulus));
            Assert.Equal(BigInteger.Zero, Compute(root, 2, 1, modulus));
            Assert.Equal(BigInteger.Zero, Compute(root * 2, 255, 1, modulus));
        }
    }

    [Fact]
    public void The_value_may_be_short_and_the_result_fills_its_width()
    {
        byte[] modulus = Rfc3526.Bytes(Rfc3526.Prime(2048), 256);
        byte[] result = [.. Enumerable.Repeat((byte)0xAA, 256)];

        ModularExponentiation.Compute([3], [5], modulus, result);
        Assert.Equal(Rfc3526.Bytes(243, 256), result);

        ModularExponentiation.Compute([], [5], modulus, result);
        Assert.Equal(new byte[256], result);

        ModularExponentiation.Compute([3], [], modulus, result);
        Assert.Equal(Rfc3526.Bytes(1, 256), result);
    }

    [Fact]
    public void A_wrong_size_or_modulus_is_the_callers_fault()
    {
        byte[] modulus = Rfc3526.Bytes(Rfc3526.Prime(2048), 256);
        byte[] even = [.. modulus];
        even[^1]--;

        Assert.Equal("modulus", Refused(new byte[1], [], []));
        Assert.Equal("modulus", Refused(new byte[1], even, new byte[256]));
        Assert.Equal("modulus", Refused(new byte[1], [0, .. modulus], new byte[257]));
        Assert.Equal("modulus", Refused(new byte[1], Rfc3526.Bytes(PowerOfTwo(1023) - 1, 128), new byte[128]));
        Assert.Equal("modulus", Refused(new byte[1], Rfc3526.Bytes(PowerOfTwo(8192) + 1, 1025), new byte[1025]));
        Assert.Equal("value", Refused(new byte[257], modulus, new byte[256]));
        Assert.Equal("result", Refused(new byte[1], modulus, new byte[255]));
        Assert.Equal("result", Refused(new byte[1], modulus, new byte[257]));
    }

    private static string? Refused(byte[] value, byte[] modulus, byte[] result) =>
        Assert.Throws<ArgumentException>(() => ModularExponentiation.Compute(value, [1], modulus, result)).ParamName;

    private static void Compare(
        List<string> failures,
        string name,
        BigInteger value,
        BigInteger exponent,
        int exponentSize,
        BigInteger modulus
    )
    {
        if (Compute(value, exponent, exponentSize, modulus) != BigInteger.ModPow(value, exponent, modulus))
        {
            failures.Add(name);
        }
    }

    private static BigInteger Compute(BigInteger value, BigInteger exponent, int exponentSize, BigInteger modulus)
    {
        int size = modulus.GetByteCount(isUnsigned: true);
        byte[] result = new byte[size];
        ModularExponentiation.Compute(
            Rfc3526.Bytes(value, size),
            Rfc3526.Bytes(exponent, exponentSize),
            Rfc3526.Bytes(modulus, size),
            result
        );
        return Rfc3526.Number(result);
    }

    private static BigInteger PowerOfTwo(int exponent) => BigInteger.One << exponent;

    // A number of at most that many bits.
    private BigInteger RandomNumber(int bits)
    {
        byte[] bytes = new byte[(bits + 7) / 8];
        _random.NextBytes(bytes);
        return Rfc3526.Number(bytes) & (PowerOfTwo(bits) - 1);
    }

    private static void AssertNone(List<string> failures) => Assert.True(failures.Count == 0, string.Join("\n", failures));
}
