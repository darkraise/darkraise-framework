// Origin: https://github.com/npgsql/npgsql/blob/v10.0.4/src/Npgsql/Internal/Converters/Primitive/PgNumeric.cs
// Version: Npgsql 10.0.4, adapted for Darkraise.Data.
// Licence: PostgreSQL License (THIRD-PARTY-NOTICES.md).

using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace Darkraise.Data.Drivers.Postgres.Types;

// numeric in binary: digit count, weight, sign and display scale (int16 each), then base-10000 digits, most
// significant first. The decimal conversion is Npgsql's PgNumeric.Builder (Create, GetDigitCountCore, ToDecimal),
// with what the server sends checked first: a bad length, sign or digit is a protocol error, and NaN, ±Infinity, a
// magnitude or scale beyond decimal's return false instead of throwing.
[Experimental("DRDATA001")]
internal static class NumericCodec
{
    private const int HeaderSize = 8;
    private const int DecimalBits = 4;
    private const ushort SignPositive = 0x0000;
    private const ushort SignNegative = 0x4000;
    private const ushort SignNan = 0xC000;
    private const ushort SignPositiveInfinity = 0xD000;
    private const ushort SignNegativeInfinity = 0xF000;
    private const uint NumericBase = 10000;
    private const int NumericBaseLog10 = 4;
    private const int MaxDecimalNumericDigits = 8;
    private const int MaxUInt32Scale = 9;
    private const int MaxUInt16Scale = 4;
    private const int MaxDecimalScale = 28;

    // The most digits Create can produce for a decimal's 96 bits (Npgsql's bitsUpperBound).
    private const int MaxDigitsWritten = ((3 * (MaxUInt32Scale + 1)) + MaxUInt16Scale - 1) / MaxUInt16Scale + 1;

    private static ReadOnlySpan<uint> UIntPowers10 => [1, 10, 100, 1000, 10000, 100000, 1000000, 10000000, 100000000, 1000000000];

    public static int ByteCount(decimal value)
    {
        Span<uint> bits = stackalloc uint[DecimalBits];
        int scale = DecimalParts(value, bits);
        return HeaderSize + (2 * DigitCount(bits[..(DecimalBits - 1)], scale));
    }

    public static void Write(Span<byte> destination, decimal value)
    {
        Span<uint> bits = stackalloc uint[DecimalBits];
        short scale = (short)DecimalParts(value, bits);
        Span<short> digits = stackalloc short[MaxDigitsWritten];
        int digitCount = Create(digits, bits[..(DecimalBits - 1)], scale, out short weight);
        BinaryPrimitives.WriteInt16BigEndian(destination, (short)digitCount);
        BinaryPrimitives.WriteInt16BigEndian(destination[2..], weight);
        BinaryPrimitives.WriteUInt16BigEndian(destination[4..], value < 0 ? SignNegative : SignPositive);
        BinaryPrimitives.WriteInt16BigEndian(destination[6..], scale);
        ReadOnlySpan<short> used = digits[(digits.Length - digitCount)..];
        for (int i = 0; i < used.Length; i++)
        {
            BinaryPrimitives.WriteInt16BigEndian(destination[(HeaderSize + (2 * i))..], used[i]);
        }
    }

    public static bool TryRead(ReadOnlySpan<byte> data, out decimal value)
    {
        value = default;
        if (data.Length < HeaderSize)
        {
            throw TypeOids.WrongLength(TypeOids.Numeric);
        }

        short digitCount = BinaryPrimitives.ReadInt16BigEndian(data);
        short weight = BinaryPrimitives.ReadInt16BigEndian(data[2..]);
        ushort sign = BinaryPrimitives.ReadUInt16BigEndian(data[4..]);
        short scale = BinaryPrimitives.ReadInt16BigEndian(data[6..]);
        if (digitCount < 0 || data.Length != HeaderSize + (2 * digitCount))
        {
            throw TypeOids.WrongLength(TypeOids.Numeric);
        }

        if (sign is SignNan or SignPositiveInfinity or SignNegativeInfinity)
        {
            return false;
        }

        if (sign is not (SignPositive or SignNegative))
        {
            throw new DatabaseProtocolException("The server sent a numeric value with an unknown sign.");
        }

        if (digitCount > MaxDecimalNumericDigits || Math.Abs((int)scale) > MaxDecimalScale)
        {
            return false;
        }

        Span<short> digits = stackalloc short[digitCount];
        for (int i = 0; i < digitCount; i++)
        {
            digits[i] = BinaryPrimitives.ReadInt16BigEndian(data[(HeaderSize + (2 * i))..]);
            if (digits[i] is < 0 or >= (short)NumericBase)
            {
                throw new DatabaseProtocolException("The server sent a numeric value with a digit outside base 10000.");
            }
        }

        try
        {
            return ToDecimal(scale, weight, sign, digits, out value);
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    private static int DecimalParts(decimal value, Span<uint> bits)
    {
        decimal.GetBits(value, MemoryMarshal.Cast<uint, int>(bits));
        return value.Scale;
    }

    // Divides the 96-bit magnitude in place; true when it was not zero before the division.
    private static bool DivideInPlace(Span<uint> left, uint right, out uint remainder)
    {
        ulong carry = 0;
        bool nonZeroInput = false;
        for (int i = left.Length - 1; i >= 0; i--)
        {
            ulong current = (carry << 32) | left[i];
            nonZeroInput = nonZeroInput || current != 0;
            ulong digit = current / right;
            left[i] = (uint)digit;
            carry = current - (digit * right);
        }

        remainder = (uint)carry;
        return nonZeroInput;
    }

    // Writes the digits into the end of `destination`, most significant first; returns how many.
    private static int Create(Span<short> destination, Span<uint> bits, int scale, out short weight)
    {
        int digitCount = 0;
        int digitWeight = (-scale / NumericBaseLog10) - 1;

        // A scale off a digit boundary divides once by the remaining power of 10, which aligns the quotient; the
        // remainder is then scaled up by the missed power of 10.
        int scaleRemainder = scale % NumericBaseLog10;
        if (scaleRemainder > 0 && DivideInPlace(bits, UIntPowers10[scaleRemainder], out uint remainder) && remainder != 0)
        {
            remainder *= UIntPowers10[NumericBaseLog10 - scaleRemainder];
            digitWeight--;
            destination[destination.Length - 1 - digitCount++] = (short)remainder;
        }

        while (DivideInPlace(bits, NumericBase, out remainder))
        {
            // Leading zero remainders are trailing zero digits, which are not stored.
            if (digitCount == 0 && remainder == 0)
            {
                digitWeight++;
            }
            else
            {
                destination[destination.Length - 1 - digitCount++] = (short)remainder;
            }
        }

        weight = (short)(digitWeight + digitCount);
        return digitCount;
    }

    private static int DigitCount(Span<uint> bits, int scale)
    {
        int baseLogRemainder = scale % NumericBaseLog10;
        uint denominator = baseLogRemainder > 0 ? UIntPowers10[baseLogRemainder] : NumericBase;
        int digits = 0;
        while (DivideInPlace(bits, denominator, out uint remainder))
        {
            denominator = NumericBase;
            if (digits != 0 || remainder != 0)
            {
                digits++;
            }
        }

        return digits;
    }

    // Npgsql's ToDecimal, which throws OverflowException for a magnitude beyond decimal's. Its last-digit branch
    // indexes a power of 10 by the scale difference; a difference outside the table is a value too large for decimal
    // (positive) or a display scale that hides digits, which PostgreSQL never sends (numeric_recv truncates them).
    private static bool ToDecimal(short scale, short weight, ushort sign, ReadOnlySpan<short> digits, out decimal value)
    {
        int digitCount = digits.Length;
        var scaleFactor = new decimal(1, 0, 0, false, (byte)(scale > 0 ? scale : 0));
        if (digitCount == 0)
        {
            value = decimal.Zero * scaleFactor;
            return true;
        }

        var numericBase = new decimal(NumericBase);
        decimal result = decimal.Zero;
        for (int i = 0; i < digitCount - 1; i++)
        {
            result *= numericBase;
            result += digits[i];
        }

        int digitScale = (weight + 1 - digitCount) * NumericBaseLog10;
        int scaleDifference = scale < 0 ? digitScale : digitScale + scale;

        short digit = digits[digitCount - 1];
        if (digitCount == MaxDecimalNumericDigits)
        {
            if (scaleDifference > 0)
            {
                value = default;
                return false;
            }

            if (-scaleDifference >= UIntPowers10.Length)
            {
                throw new DatabaseProtocolException("The server sent a numeric value whose display scale hides digits.");
            }

            // On the last group the base is reduced by the scale difference, so that valid values do not overflow.
            uint pow = UIntPowers10[-scaleDifference];
            result *= numericBase / pow;
            result += new decimal(digit / pow);
        }
        else
        {
            result *= numericBase;
            result += digit;

            // A zero result stays zero, so a hostile weight costs no long loop.
            while (scaleDifference < 0 && result != decimal.Zero)
            {
                int scaleChunk = Math.Min(MaxUInt32Scale, -scaleDifference);
                result /= UIntPowers10[scaleChunk];
                scaleDifference += scaleChunk;
            }

            while (scaleDifference > 0)
            {
                int scaleChunk = Math.Min(MaxUInt32Scale, scaleDifference);
                scaleFactor *= UIntPowers10[scaleChunk];
                scaleDifference -= scaleChunk;
            }
        }

        result *= scaleFactor;
        value = sign == SignNegative ? -result : result;
        return true;
    }
}
