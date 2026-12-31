using System.Globalization;
using System.Numerics;
using System.Text;
using Darkraise.Scripting.Compiling;
using Darkraise.Scripting.Parsing;

namespace Darkraise.Scripting.Runtime;

/// <summary>
/// A <c>BigInt</c> and the operations of its type (ECMA-262 §6.1.6.2). One holds at most <see cref="MaxBits"/> bits, so that no
/// single operation of .NET takes long, and its work and memory are counted as a script's.
/// </summary>
internal sealed class JsBigInt
{
    public const int MaxBits = 1 << 20;

    // The decimal digits of MaxBits.
    private const int MaxDigits = 315_653;

    private JsBigInt(BigInteger value, long bytes)
    {
        Value = value;
        Bytes = bytes;
    }

    public BigInteger Value { get; }

    public long Bytes { get; }

    public static JsValue From(BigInteger value)
    {
        long bits = value.GetBitLength();
        if (bits > MaxBits)
            throw TooBig();
        long bytes = Heap.HeaderBytes + 32 + bits / 8;
        Heap.Allocate(bytes);
        return JsValue.From(new JsBigInt(value, bytes));
    }

    public override string ToString() => Text(Value);

    private static JsException TooBig() => JsException.Range("Maximum BigInt size exceeded");

    private static int Words(BigInteger value) => (int)(value.GetBitLength() / 32) + 1;

    // The work of a product or a quotient of numbers of so many words.
    private static void Charge(int left, int right) => Heap.Step((int)(1 + (long)left * right / 1024));

    // Conversions.

    public static string Text(BigInteger value, int radix = 10)
    {
        int words = Words(value);
        Heap.Allocate(Heap.StringBytes((long)(value.GetBitLength() / Math.Log2(radix)) + 2));
        if (radix == 10)
            return Decimal(value);
        Charge(words, words);

        // Eleven digits at a time fit in 64 bits for every radix.
        const int Count = 11;
        ulong part = 1;
        for (int i = 0; i < Count; i++)
            part *= (ulong)radix;
        var digits = new StringBuilder();
        BigInteger rest = BigInteger.Abs(value);
        do
        {
            Heap.Step(1 + words / 16);
            rest = BigInteger.DivRem(rest, part, out BigInteger remainder);
            ulong low = (ulong)remainder;
            for (int i = 0; i < Count && (low != 0 || !rest.IsZero); i++)
            {
                digits.Append("0123456789abcdefghijklmnopqrstuvwxyz"[(int)(low % (ulong)radix)]);
                low /= (ulong)radix;
            }
        } while (!rest.IsZero);
        if (digits.Length == 0)
            return "0";
        if (value.Sign < 0)
            digits.Append('-');
        char[] text = digits.ToString().ToCharArray();
        Array.Reverse(text);
        return new string(text);
    }

    // .NET takes more than a second for the longest, so a long number is cut at powers of ten, each the square of the one
    // before it, down to parts that .NET writes at once.
    private static string Decimal(BigInteger value)
    {
        const int PartDigits = 512;
        if (value.GetBitLength() < 3 * PartDigits)
            return value.ToString(CultureInfo.InvariantCulture);
        BigInteger rest = BigInteger.Abs(value);
        var powers = new List<BigInteger> { BigInteger.Pow(10, PartDigits) };
        while (powers[^1].GetBitLength() * 2 <= rest.GetBitLength() + 1)
        {
            Charge(Words(powers[^1]), Words(powers[^1]));
            powers.Add(powers[^1] * powers[^1]);
        }
        var text = new StringBuilder(value.Sign < 0 ? "-" : "");
        Write(rest, powers.Count - 1, isFirst: true);
        return text.ToString();

        void Write(BigInteger part, int level, bool isFirst)
        {
            if (level < 0)
            {
                Heap.Step(16);
                string digits = part.ToString(CultureInfo.InvariantCulture);
                text.Append('0', isFirst ? 0 : PartDigits - digits.Length).Append(digits);
                return;
            }
            Charge(Words(part), Words(powers[level]));
            BigInteger high = BigInteger.DivRem(part, powers[level], out BigInteger low);
            if (!isFirst || !high.IsZero)
                Write(high, level - 1, isFirst);
            Write(low, level - 1, isFirst && high.IsZero);
        }
    }

    // StringToBigInt: null for a text that is none.
    public static BigInteger? Parse(ReadOnlySpan<char> text)
    {
        Heap.StepText(text.Length);
        text = NumberFormatter.Trim(text);
        if (text.IsEmpty)
            return BigInteger.Zero;
        if (text.Length > 2 && text[0] == '0' && char.IsAsciiLetter(text[1]))
        {
            int bits = (text[1] | 0x20) switch
            {
                'x' => 4,
                'o' => 3,
                'b' => 1,
                _ => 0,
            };
            return bits == 0 ? null : ParseBits(text[2..], bits);
        }
        bool isNegative = text[0] == '-';
        if (text[0] is '-' or '+')
            text = text[1..];
        if (text.IsEmpty || text.ContainsAnyExceptInRange('0', '9'))
            return null;
        text = text.TrimStart('0');
        if (text.Length > MaxDigits)
            throw TooBig();
        Charge(text.Length / 9, text.Length / 9);
        BigInteger value = text.IsEmpty
            ? BigInteger.Zero
            : BigInteger.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
        return isNegative ? -value : value;
    }

    private static BigInteger? ParseBits(ReadOnlySpan<char> digits, int bitsOfOne)
    {
        digits = digits.TrimStart('0');
        if ((long)digits.Length * bitsOfOne > MaxBits + 3L)
            throw TooBig();
        Heap.Allocate(digits.Length);
        var bytes = new byte[digits.Length * bitsOfOne / 8 + 1];
        for (int i = 0; i < digits.Length; i++)
        {
            char c = digits[^(i + 1)];
            int digit =
                char.IsAsciiDigit(c) ? c - '0'
                : char.IsAsciiHexDigit(c) ? (c | 0x20) - 'a' + 10
                : 99;
            if (digit >= 1 << bitsOfOne)
                return null;
            for (int bit = 0, at = i * bitsOfOne; bit < bitsOfOne; bit++, at++)
                if ((digit >> bit & 1) != 0)
                    bytes[at / 8] |= (byte)(1 << at % 8);
        }
        return new BigInteger(bytes, isUnsigned: true);
    }

    // ToBigInt.
    public static BigInteger Of(Realm realm, JsValue value)
    {
        value = Operations.ToPrimitive(realm, value, Operations.PreferredType.Number);
        return value.Tag switch
        {
            JsTag.BigInt => value.AsBigInt,
            JsTag.Boolean => value.Number != 0 ? BigInteger.One : BigInteger.Zero,
            JsTag.String => Parse(value.AsStringUnchecked)
                ?? throw JsException.Syntax($"Cannot convert {Operations.Shortened(value.AsStringUnchecked)} to a BigInt"),
            _ => throw JsException.Type($"Cannot convert {value} to a BigInt"),
        };
    }

    public static double ToDouble(BigInteger value) => value.Sign < 0 ? -Lexer.RoundToDouble(-value) : Lexer.RoundToDouble(value);

    // Compares with a number exactly; null for NaN.
    public static int? Compare(BigInteger value, double number)
    {
        if (double.IsNaN(number))
            return null;
        if (double.IsInfinity(number))
            return number > 0 ? -1 : 1;
        double floor = Math.Floor(number);
        int order = value.CompareTo(new BigInteger(floor));
        return order == 0 && number > floor ? -1 : order;
    }

    // Operators.

    public static JsValue Apply(OpCode op, BigInteger x, BigInteger y)
    {
        Heap.Step(1 + (Words(x) + Words(y)) / 256);
        switch (op)
        {
            case OpCode.Add:
                return From(x + y);
            case OpCode.Subtract:
                return From(x - y);
            case OpCode.Multiply:
                if ((long)x.GetBitLength() + (long)y.GetBitLength() > MaxBits + 2L)
                    throw TooBig();
                Charge(Words(x), Words(y));
                return From(x * y);
            case OpCode.Divide or OpCode.Remainder:
                if (y.IsZero)
                    throw JsException.Range("Division by zero");
                Charge(Words(x), Words(y));
                return From(op == OpCode.Divide ? BigInteger.Divide(x, y) : BigInteger.Remainder(x, y));
            case OpCode.Exponent:
                return From(Power(x, y));
            case OpCode.ShiftLeft:
                return From(Shift(x, y));
            case OpCode.ShiftRight:
                return From(Shift(x, -y));
            case OpCode.UnsignedShiftRight:
                throw JsException.Type("BigInts have no unsigned right shift, use >> instead");
            case OpCode.BitwiseAnd:
                return From(x & y);
            case OpCode.BitwiseOr:
                return From(x | y);
            default:
                return From(x ^ y);
        }
    }

    private static BigInteger Power(BigInteger x, BigInteger y)
    {
        if (y.Sign < 0)
            throw JsException.Range("Exponent must be non-negative");
        if (y.IsZero || x.IsOne)
            return BigInteger.One;
        if (x.IsZero)
            return x;
        if (x == BigInteger.MinusOne)
            return y.IsEven ? BigInteger.One : x;
        // Every step at least adds the bits of |x| less one.
        long bits = (long)BigInteger.Abs(x).GetBitLength() - 1;
        if (y > MaxBits || bits * (long)y > MaxBits)
            throw TooBig();
        int words = (int)((bits + 1) * (long)y / 32) + 1;
        Charge(words, words);
        return BigInteger.Pow(x, (int)y);
    }

    private static BigInteger Shift(BigInteger x, BigInteger left)
    {
        if (x.IsZero || left.IsZero)
            return x;
        if (left < -MaxBits)
            return x.Sign < 0 ? BigInteger.MinusOne : BigInteger.Zero;
        if (left > MaxBits)
            throw TooBig();
        return x << (int)left;
    }

    // The value of the lowest bits: BigInt.asUintN and asIntN.
    public static BigInteger Wrap(double bits, BigInteger value, bool isSigned)
    {
        if (bits == 0)
            return BigInteger.Zero;
        if (bits > (long)value.GetBitLength() && (isSigned || value.Sign >= 0))
            return value;
        if (bits > MaxBits)
            throw TooBig();
        BigInteger all = BigInteger.One << (int)bits;
        BigInteger low = value & (all - 1);
        return isSigned && low >= all >> 1 ? low - all : low;
    }
}
