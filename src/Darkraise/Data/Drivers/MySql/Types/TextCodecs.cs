using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Data.Drivers.MySql.Types;

// The values of text-protocol rows (spec §3.6), read by COM_QUERY statements: every field is its value's text, in the
// session's utf8mb4. Strings are strict UTF-8 both ways.
[Experimental("DRDATA001")]
internal static class TextCodecs
{
    internal static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // False when the value lies outside long's range; an unsigned column's text is read as ulong first.
    public static bool TryReadInt64(ReadOnlySpan<byte> data, bool unsigned, out long value)
    {
        if (unsigned)
        {
            if (!Utf8Parser.TryParse(data, out ulong wide, out int read) || read != data.Length)
            {
                throw Malformed("an integer");
            }

            value = (long)wide;
            return wide <= long.MaxValue;
        }

        if (!Utf8Parser.TryParse(data, out value, out int consumed) || consumed != data.Length)
        {
            throw Malformed("an integer");
        }

        return true;
    }

    public static string ReadString(ReadOnlySpan<byte> data)
    {
        try
        {
            return StrictUtf8.GetString(data);
        }
        catch (ArgumentException)
        {
            throw new DatabaseProtocolException("The server sent a string value that is not valid UTF-8.");
        }
    }

    // The UTF-8 bytes of a parameter or a statement; a lone surrogate throws before anything is written.
    public static byte[] Encode(string value, string what)
    {
        try
        {
            return StrictUtf8.GetBytes(value);
        }
        catch (EncoderFallbackException)
        {
            throw new ArgumentException($"{what} is not valid UTF-16 text (it holds a lone surrogate).", nameof(value));
        }
    }

    // DECIMAL(65,30) as text: a sign, 65 digits and the point.
    private const int MaxDecimalText = 67;

    // FLOAT and DOUBLE as text are at most 23 characters; the bound leaves room.
    private const int MaxFloatText = 64;

    // DECIMAL travels as its digits in both protocols ("-12.50"). Trailing zeros past scale 28, or past the 29 digits a
    // decimal holds (a DECIMAL(65,28) value of 42.5 has 30), are dropped; false when the value needs more scale or
    // precision than decimal holds, so nothing is rounded unless `round` asks for it: then a value of scale 28 or less
    // with more digits than decimal holds reads as decimal.Parse rounds it, the way C#'s decimal arithmetic rounds.
    public static bool TryReadDecimal(ReadOnlySpan<byte> data, out decimal value, bool round = false)
    {
        value = 0;
        int start = data.Length > 0 && data[0] == (byte)'-' ? 1 : 0;
        int point = -1;
        int digits = 0;
        if (data.Length > MaxDecimalText)
        {
            throw Malformed("a DECIMAL");
        }

        for (int i = start; i < data.Length; i++)
        {
            if (data[i] == (byte)'.' && point < 0)
            {
                point = i;
            }
            else if (char.IsAsciiDigit((char)data[i]))
            {
                digits++;
            }
            else
            {
                throw Malformed("a DECIMAL");
            }
        }

        if (digits == 0)
        {
            throw Malformed("a DECIMAL");
        }

        int leadingZeros = 0;
        for (int i = start; i < data.Length && data[i] is (byte)'0' or (byte)'.'; i++)
        {
            leadingZeros += data[i] == (byte)'0' ? 1 : 0;
        }

        int significant = digits - leadingZeros;
        int end = data.Length;
        while (point >= 0 && end - point - 1 > 0 && data[end - 1] == (byte)'0' && (end - point - 1 > 28 || significant > 29))
        {
            end--;
            significant--;
        }

        while (true)
        {
            int scale = point < 0 ? 0 : end - point - 1;
            if (scale > 28)
            {
                return false;
            }

            if (
                decimal.TryParse(
                    data[..end],
                    NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,
                    out value
                ) && (round || value.Scale == scale)
            )
            {
                return true;
            }

            // 29 digits above decimal's largest mantissa parse rounded: a trailing zero may still be dropped.
            if (scale == 0 || data[end - 1] != (byte)'0')
            {
                return false;
            }

            end--;
        }
    }

    public static float ReadSingle(ReadOnlySpan<byte> data) =>
        data.Length <= MaxFloatText && float.TryParse(data, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
            ? value
            : throw Malformed("a FLOAT");

    public static double ReadDouble(ReadOnlySpan<byte> data) =>
        data.Length <= MaxFloatText && double.TryParse(data, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            ? value
            : throw Malformed("a DOUBLE");

    // YYYY-MM-DD; false for a zero or partial date.
    public static bool TryReadDate(ReadOnlySpan<byte> data, out DateOnly value)
    {
        value = default;
        if (data.Length != 10 || data[4] != (byte)'-' || data[7] != (byte)'-')
        {
            throw Malformed("a DATE");
        }

        int year = Digits(data[..4], "a DATE");
        int month = Digits(data.Slice(5, 2), "a DATE");
        int day = Digits(data.Slice(8, 2), "a DATE");
        if (year < 1 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        value = new DateOnly(year, month, day);
        return true;
    }

    // YYYY-MM-DD HH:MM:SS with up to six fractional digits, as Unspecified; false for a zero or partial date.
    public static bool TryReadDateTime(ReadOnlySpan<byte> data, out DateTime value)
    {
        value = default;
        if (data.Length < 19 || data[10] != (byte)' ' || data.Length > 26)
        {
            throw Malformed("a DATETIME");
        }

        if (!TryReadDate(data[..10], out DateOnly date))
        {
            return false;
        }

        if (!TryReadClock(data[11..], "a DATETIME", maxHourDigits: 2, out long ticks) || ticks >= TimeSpan.TicksPerDay)
        {
            return false;
        }

        value = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified).AddTicks(ticks);
        return true;
    }

    // [-]HHH:MM:SS with up to six fractional digits; false outside TIME's range.
    public static bool TryReadTime(ReadOnlySpan<byte> data, out TimeSpan value)
    {
        value = default;
        bool negative = data.Length > 0 && data[0] == (byte)'-';
        if (!TryReadClock(negative ? data[1..] : data, "a TIME", maxHourDigits: 3, out long ticks))
        {
            return false;
        }

        value = TimeSpan.FromTicks(negative ? -ticks : ticks);
        return value.Duration() <= BinaryCodecs.MaxTime;
    }

    // H..H:MM:SS[.ffffff] as ticks; false for minutes or seconds above 59.
    private static bool TryReadClock(ReadOnlySpan<byte> data, string what, int maxHourDigits, out long ticks)
    {
        ticks = 0;
        int colon = data.IndexOf((byte)':');
        if (colon is < 2 || colon > maxHourDigits || data.Length < colon + 6 || data[colon + 3] != (byte)':')
        {
            throw Malformed(what);
        }

        int hour = Digits(data[..colon], what);
        int minute = Digits(data.Slice(colon + 1, 2), what);
        int second = Digits(data.Slice(colon + 4, 2), what);
        ReadOnlySpan<byte> rest = data[(colon + 6)..];
        long microseconds = 0;
        if (rest.Length > 0)
        {
            if (rest[0] != (byte)'.' || rest.Length is < 2 or > 7)
            {
                throw Malformed(what);
            }

            microseconds = Digits(rest[1..], what);
            for (int i = rest.Length - 1; i < 6; i++)
            {
                microseconds *= 10;
            }
        }

        if (minute > 59 || second > 59)
        {
            return false;
        }

        ticks = ((hour * 60L + minute) * 60 + second) * TimeSpan.TicksPerSecond + microseconds * TimeSpan.TicksPerMicrosecond;
        return true;
    }

    private static int Digits(ReadOnlySpan<byte> data, string what)
    {
        int value = 0;
        foreach (byte b in data)
        {
            if (!char.IsAsciiDigit((char)b))
            {
                throw Malformed(what);
            }

            value = value * 10 + (b - '0');
        }

        return value;
    }

    private static DatabaseProtocolException Malformed(string what) =>
        new($"The server sent a text-protocol value that is not {what}.");

    // The column types whose values are bytes the Bytes getter reads: BINARY, VARBINARY and the BLOB types, which the
    // server reports with the binary collation.
    public static bool IsBytes(ColumnDefinition column) =>
        column.CharacterSet == BinaryCodecs.BinaryCharacterSet
        && column.Type
            is ColumnTypes.VarChar
                or ColumnTypes.VarString
                or ColumnTypes.String
                or ColumnTypes.TinyBlob
                or ColumnTypes.MediumBlob
                or ColumnTypes.LongBlob
                or ColumnTypes.Blob;

    // The column types whose values are text the String getter reads: the character types and TEXT (a BLOB type with a
    // non-binary collation), ENUM, SET and JSON.
    public static bool IsString(ColumnDefinition column) =>
        column.Type == ColumnTypes.Json
        || (
            column.CharacterSet != BinaryCodecs.BinaryCharacterSet
            && column.Type
                is ColumnTypes.VarChar
                    or ColumnTypes.VarString
                    or ColumnTypes.String
                    or ColumnTypes.TinyBlob
                    or ColumnTypes.MediumBlob
                    or ColumnTypes.LongBlob
                    or ColumnTypes.Blob
                    or ColumnTypes.Enum
                    or ColumnTypes.Set
        );
}
