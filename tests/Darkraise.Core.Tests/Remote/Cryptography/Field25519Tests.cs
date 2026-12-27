using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Tests.Remote.Cryptography;

// The field against BigInteger. An element has many limb forms and an overflow shows at the largest limbs alone, so the
// bounds Field25519 states are tested with every limb at its bound: the terms of a column are never negative, and what
// fits there fits for every smaller limb.
public sealed class Field25519Tests
{
    // A carried element's largest limbs, and how many times larger the limbs of a factor may be.
    private const uint LargestEvenLimb = (1U << 26) + (1U << 13) - 1;
    private const uint LargestOddLimb = (1U << 25) + (1U << 13) - 1;
    private const uint LargestFactor = 5;

    private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;

    // The place of each limb's lowest bit.
    private static readonly int[] Places = [0, 26, 51, 77, 102, 128, 153, 179, 204, 230];

    private delegate void Unary(in Field25519 a, out Field25519 r);

    private delegate void Binary(in Field25519 a, in Field25519 b, out Field25519 r);

    private static readonly (string Name, Binary Operation, Func<BigInteger, BigInteger, BigInteger> Expected)[] Binaries =
    [
        ("Add", Field25519.Add, (a, b) => a + b),
        ("Sub", Field25519.Sub, (a, b) => a - b),
        ("Mul", Field25519.Mul, (a, b) => a * b),
    ];

    // The members of one operand that take a factor at its largest. Zero has no inverse, and Invert gives zero for it.
    private static readonly (string Name, Unary Operation, Func<BigInteger, BigInteger> Expected)[] Unaries =
    [
        ("Square", Field25519.Square, a => a * a),
        (
            "SquareTimes 7",
            (in Field25519 a, out Field25519 r) => Field25519.SquareTimes(a, 7, out r),
            a => BigInteger.ModPow(a, 128, P)
        ),
        ("Mul121665", Field25519.Mul121665, a => 121665 * a),
        ("Invert", Field25519.Invert, a => BigInteger.ModPow(a, P - 2, P)),
        ("PowP58", Field25519.PowP58, a => BigInteger.ModPow(a, (P - 5) / 8, P)),
    ];

    private readonly List<string> _failures = [];

    [Fact]
    public void Every_operation_agrees_with_the_integers_modulo_the_prime()
    {
        List<BigInteger> values = Values();
        foreach (BigInteger a in values)
        {
            Field25519 x = Element(a);
            foreach (BigInteger b in values)
            {
                Field25519 y = Element(b);
                foreach ((string name, Binary operation, Func<BigInteger, BigInteger, BigInteger> expected) in Binaries)
                {
                    operation(x, y, out Field25519 result);
                    Expect(name, expected(a, b), result, a, b);
                }
            }

            foreach ((string name, Unary operation, Func<BigInteger, BigInteger> expected) in Unaries)
            {
                operation(x, out Field25519 result);
                ExpectCarried(name, expected(a), result, a);
            }

            Field25519.Neg(x, out Field25519 negative);
            ExpectCarried("Neg", -a, negative, a);
        }

        AssertNoFailures();
    }

    [Fact]
    public void An_encoding_is_canonical_whatever_was_read()
    {
        foreach (BigInteger a in Values())
        {
            Field25519 x = Element(a);
            ExpectCarried("FromBytes", a, x, a);
            Assert.Equal((a % P).IsZero ? 1U : 0U, Field25519.IsZero(x));
            Assert.Equal((a % P).IsEven ? 0U : 1U, Field25519.IsNegative(x));

            byte[] withTheTopBit = Encode(a);
            withTheTopBit[31] |= 0x80;
            Field25519.FromBytes(withTheTopBit, out Field25519 y);
            Assert.Equal(Limbs(ref x).ToArray(), Limbs(ref y).ToArray());
        }

        AssertNoFailures();
    }

    [Fact]
    public void A_swap_and_a_move_follow_their_bit()
    {
        Field25519 a = Element(P - 2);
        Field25519 b = Element(12345);
        uint[] first = Limbs(ref a).ToArray();
        uint[] second = Limbs(ref b).ToArray();

        Field25519.CSwap(ref a, ref b, 0);
        Field25519.CMove(ref a, b, 0);
        Assert.Equal(first, Limbs(ref a).ToArray());
        Assert.Equal(second, Limbs(ref b).ToArray());

        Field25519.CSwap(ref a, ref b, 1);
        Assert.Equal(second, Limbs(ref a).ToArray());
        Assert.Equal(first, Limbs(ref b).ToArray());

        Field25519.CMove(ref a, b, 1);
        Assert.Equal(first, Limbs(ref a).ToArray());
        Assert.Equal(first, Limbs(ref b).ToArray());
    }

    [Fact]
    public void Clearing_an_element_leaves_nothing_of_it()
    {
        Field25519 a = Filled(1);
        Field25519.Clear(ref a);
        Assert.Equal(new uint[Places.Length], Limbs(ref a).ToArray());
    }

    // The curves write most results over an operand.
    [Fact]
    public void A_result_may_replace_an_operand()
    {
        BigInteger a = P / 3;
        BigInteger b = P / 7;
        foreach ((string name, Binary operation, _) in Binaries)
        {
            Field25519 x = Element(a);
            Field25519 y = Element(b);
            operation(x, y, out Field25519 expected);

            operation(x, y, out x);
            Assert.True(Limbs(ref expected).SequenceEqual(Limbs(ref x)), $"{name} over its first operand");

            x = Element(a);
            operation(x, y, out y);
            Assert.True(Limbs(ref expected).SequenceEqual(Limbs(ref y)), $"{name} over its second operand");
        }

        foreach ((string name, Unary operation, _) in Unaries.Append(("Neg", Field25519.Neg, value => -value)))
        {
            Field25519 x = Element(a);
            operation(x, out Field25519 expected);
            operation(x, out x);
            Assert.True(Limbs(ref expected).SequenceEqual(Limbs(ref x)), $"{name} over its operand");
        }
    }

    // The proof that no column of a product passes 64 bits, and that the carry which comes back into the first limb leaves
    // the second one within a carried element's bound. It follows the definition of the product and not the code.
    [Fact]
    public void The_columns_of_the_largest_product_fit_64_bits()
    {
        BigInteger carry = BigInteger.Zero;
        for (int column = 0; column < 10; column++)
        {
            BigInteger sum = carry;
            for (int i = 0; i < 10; i++)
            {
                int j = (column - i + 10) % 10;
                BigInteger term = (BigInteger)LargestLimb(i) * LargestLimb(j) * LargestFactor * LargestFactor;
                sum += term * (int.IsOddInteger(i) && int.IsOddInteger(j) ? 2 : 1) * (i + j >= 10 ? 19 : 1);
            }

            Assert.InRange(sum, BigInteger.Zero, ulong.MaxValue);
            carry = sum >> (int.IsOddInteger(column) ? 25 : 26);
        }

        BigInteger intoTheSecondLimb = ((1U << 26) - 1 + (19 * carry)) >> 26;
        Assert.InRange((1U << 25) - 1 + intoTheSecondLimb, BigInteger.Zero, LargestOddLimb);
    }

    // The factors that the ladder of X25519 and Ed25519Point make of carried elements, with every limb at its largest.
    [Fact]
    public void The_factors_the_curves_build_multiply_exactly()
    {
        Field25519 carried = Filled(1);
        Field25519 zero = default;
        Field25519.Add(carried, carried, out Field25519 sum);
        Field25519.Sub(carried, zero, out Field25519 difference);
        Field25519.Sub(sum, zero, out Field25519 sumLessAnElement);
        Field25519.Add(sum, difference, out Field25519 sumAndDifference);

        (string Name, Field25519 Element)[] factors =
        [
            ("an element", carried),
            ("a sum", sum),
            ("a difference", difference),
            ("a sum less an element", sumLessAnElement),
            ("a sum and a difference", sumAndDifference),
            ("the largest factor", Filled(LargestFactor)),
        ];
        byte[] bytes = new byte[32];
        foreach ((string name, Field25519 factor) in factors)
        {
            Field25519 a = factor;
            Assert.True(IsWithin(ref a, LargestFactor), name);
            BigInteger value = Value(ref a);
            foreach ((string otherName, Field25519 otherFactor) in factors)
            {
                Field25519 b = otherFactor;
                Field25519.Mul(a, b, out Field25519 product);
                ExpectCarried($"{name} times {otherName}", value * Value(ref b), product);
            }

            foreach ((string operationName, Unary operation, Func<BigInteger, BigInteger> expected) in Unaries)
            {
                operation(a, out Field25519 result);
                ExpectCarried($"{operationName} of {name}", expected(value), result);
            }

            Field25519.ToBytes(a, bytes);
            Assert.Equal(Encode(value % P), bytes);
            Assert.Equal((value % P).IsEven ? 0U : 1U, Field25519.IsNegative(a));
            Assert.Equal(0U, Field25519.IsZero(a));
        }

        AssertNoFailures();
    }

    // A limb below zero would wrap around 32 bits, so the smallest minuend meets the largest subtrahend.
    [Fact]
    public void A_difference_never_falls_below_zero()
    {
        Field25519 zero = default;
        Field25519 carried = Filled(1);
        BigInteger value = Value(ref carried);

        Field25519.Sub(zero, carried, out Field25519 difference);
        Expect("zero less the largest element", -value, difference);
        Assert.True(IsWithin(ref difference, 2));
        Field25519.Neg(carried, out Field25519 negative);
        ExpectCarried("the largest element negated", -value, negative);
        AssertNoFailures();
    }

    [Fact]
    public void Every_multiple_of_the_prime_is_zero()
    {
        byte[] bytes = new byte[32];
        for (uint multiple = 0; multiple <= LargestFactor; multiple++)
        {
            Field25519 a = default;
            Span<uint> limbs = Limbs(ref a);
            for (int i = 0; i < limbs.Length; i++)
            {
                limbs[i] = multiple * ((int.IsOddInteger(i) ? 1U << 25 : 1U << 26) - (i == 0 ? 19U : 1U));
            }

            Assert.Equal(multiple * P, Value(ref a));
            Field25519.ToBytes(a, bytes);
            Assert.Equal(new byte[32], bytes);
            Assert.Equal(1U, Field25519.IsZero(a));
            Assert.Equal(0U, Field25519.IsNegative(a));
        }
    }

    // Values around zero, the prime and its half, around the power of two each limb starts at, one with two equal limbs, and
    // pseudorandom ones, all below 2^255: the ones from the prime up are what an encoding may hold and the field may not.
    private static List<BigInteger> Values()
    {
        List<BigInteger> values = [0, 1, 2, 18, 19, 20, P / 2, (P / 2) + 1, P - 19, P - 2, P - 1, P, P + 1, P + 17, P + 18];
        foreach (int place in Places)
        {
            BigInteger power = BigInteger.Pow(2, place);
            values.AddRange([power - 1, power, P - power]);
        }

        values.Add(BigInteger.One + BigInteger.Pow(2, Places[1]));
        var random = new Random(25519);
        byte[] bytes = new byte[32];
        for (int i = 0; i < 25; i++)
        {
            random.NextBytes(bytes);
            bytes[31] &= 0x7F;
            values.Add(new BigInteger(bytes, isUnsigned: true));
        }

        return values;
    }

    private static uint LargestLimb(int index) => int.IsOddInteger(index) ? LargestOddLimb : LargestEvenLimb;

    private static Field25519 Filled(uint times)
    {
        Field25519 a = default;
        Span<uint> limbs = Limbs(ref a);
        for (int i = 0; i < limbs.Length; i++)
        {
            limbs[i] = times * LargestLimb(i);
        }

        return a;
    }

    private static bool IsWithin(ref Field25519 a, uint times)
    {
        Span<uint> limbs = Limbs(ref a);
        for (int i = 0; i < limbs.Length; i++)
        {
            if (limbs[i] > times * LargestLimb(i))
            {
                return false;
            }
        }

        return true;
    }

    private static Span<uint> Limbs(ref Field25519 a) => MemoryMarshal.CreateSpan(ref a.L0, Places.Length);

    private static BigInteger Value(ref Field25519 a)
    {
        Span<uint> limbs = Limbs(ref a);
        BigInteger value = BigInteger.Zero;
        for (int i = 0; i < limbs.Length; i++)
        {
            value += (BigInteger)limbs[i] << Places[i];
        }

        return value;
    }

    private static Field25519 Element(BigInteger value)
    {
        Field25519.FromBytes(Encode(value), out Field25519 element);
        return element;
    }

    private static byte[] Encode(BigInteger value)
    {
        byte[] bytes = new byte[32];
        Assert.True(value.TryWriteBytes(bytes, out _, isUnsigned: true));
        return bytes;
    }

    // Reads the limbs and the encoding: a sum of two large elements is where reducing takes every step it has.
    private void Expect(string what, BigInteger expected, Field25519 actual, params ReadOnlySpan<BigInteger> operands)
    {
        BigInteger value = ((expected % P) + P) % P;
        Span<byte> bytes = stackalloc byte[32];
        Field25519.ToBytes(actual, bytes);
        if (Value(ref actual) % P != value || new BigInteger(bytes, isUnsigned: true) != value)
        {
            Fail(what, "has another value", operands);
        }
    }

    private void ExpectCarried(string what, BigInteger expected, Field25519 actual, params ReadOnlySpan<BigInteger> operands)
    {
        Expect(what, expected, actual, operands);
        if (!IsWithin(ref actual, 1))
        {
            Fail(what, "has a limb above the bound of a carried element", operands);
        }
    }

    private void Fail(string what, string fault, ReadOnlySpan<BigInteger> operands)
    {
        string line = $"{what} {fault}";
        foreach (BigInteger operand in operands)
        {
            line += $" {operand:x}";
        }

        _failures.Add(line);
    }

    private void AssertNoFailures() => Assert.True(_failures.Count == 0, string.Join('\n', _failures.Take(20)));
}
