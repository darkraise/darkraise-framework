using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Data.Drivers.SqlServer.Protocol;

namespace Darkraise.Data.Drivers.SqlServer.Types;

// Decodes column values from their TDS data bytes (spec §3.6) and names a column's server type for messages.
[Experimental("DRDATA001")]
internal static class Codecs
{
    // The byte width of an integer column: tinyint 1, smallint 2, int 4, bigint 8; 0 for any other type.
    public static int IntegerWidth(ColumnMetadata column) =>
        column.Type switch
        {
            ColumnMetadata.Int1 => 1,
            ColumnMetadata.Int2 => 2,
            ColumnMetadata.Int4 => 4,
            ColumnMetadata.Int8 => 8,
            ColumnMetadata.IntN when column.Length is 1 or 2 or 4 or 8 => column.Length,
            _ => 0,
        };

    // A little-endian integer of 1 (tinyint, unsigned), 2, 4 or 8 bytes; false for any other length.
    public static bool TryReadInteger(ReadOnlySpan<byte> data, out long value)
    {
        switch (data.Length)
        {
            case 1:
                value = data[0];
                return true;
            case 2:
                value = BinaryPrimitives.ReadInt16LittleEndian(data);
                return true;
            case 4:
                value = BinaryPrimitives.ReadInt32LittleEndian(data);
                return true;
            case 8:
                value = BinaryPrimitives.ReadInt64LittleEndian(data);
                return true;
            default:
                value = 0;
                return false;
        }
    }

    public static bool IsUtf16Text(ColumnMetadata column) => column.Type is ColumnMetadata.NVarChar or ColumnMetadata.NChar;

    // UTF-16LE text; false for an odd byte count.
    public static bool TryReadUtf16(ReadOnlySpan<byte> data, [NotNullWhen(true)] out string? value)
    {
        if ((data.Length & 1) != 0)
        {
            value = null;
            return false;
        }

        value = BitConverter.IsLittleEndian ? new string(MemoryMarshal.Cast<byte, char>(data)) : Encoding.Unicode.GetString(data);
        return true;
    }

    // The most a System.Decimal's 96-bit integer holds.
    private static readonly UInt128 MaxDecimalMagnitude = ((UInt128)1 << 96) - 1;

    // DateTime ticks of 1900-01-01, the epoch of datetime and smalldatetime.
    private static readonly long SqlEpochTicks = new DateTime(1900, 1, 1).Ticks;

    // Checked before days are multiplied by TicksPerDay, which wraps a long beyond about 10.7 million days.
    private static readonly long MinLegacyDays = (DateTime.MinValue.Ticks - SqlEpochTicks) / TimeSpan.TicksPerDay;
    private static readonly long MaxLegacyDays = (DateTime.MaxValue.Ticks - SqlEpochTicks) / TimeSpan.TicksPerDay;

    public static bool IsBit(ColumnMetadata column) => column.Type is ColumnMetadata.Bit or ColumnMetadata.BitN;

    // 4 for real, 8 for float, 0 for any other type.
    public static int FloatWidth(ColumnMetadata column) =>
        column.Type switch
        {
            ColumnMetadata.Flt4 => 4,
            ColumnMetadata.Flt8 => 8,
            ColumnMetadata.FltN when column.Length is 4 or 8 => column.Length,
            _ => 0,
        };

    public static bool IsDecimal(ColumnMetadata column) =>
        column.Type is ColumnMetadata.Decimal or ColumnMetadata.DecimalN or ColumnMetadata.Numeric or ColumnMetadata.NumericN;

    public static bool IsMoney(ColumnMetadata column) =>
        column.Type is ColumnMetadata.Money or ColumnMetadata.Money4 or ColumnMetadata.MoneyN;

    public static bool IsAnsiText(ColumnMetadata column) =>
        column.Type is ColumnMetadata.BigVarChar or ColumnMetadata.VarChar or ColumnMetadata.BigChar or ColumnMetadata.Char;

    public static bool IsBinary(ColumnMetadata column) =>
        column.Type
            is ColumnMetadata.BigVarBinary
                or ColumnMetadata.VarBinary
                or ColumnMetadata.BigBinary
                or ColumnMetadata.Binary;

    public static bool IsDateTimeFamily(ColumnMetadata column) =>
        column.Type
            is ColumnMetadata.DateTime2N
                or ColumnMetadata.DateTime
                or ColumnMetadata.DateTim4
                or ColumnMetadata.DateTimN
                or ColumnMetadata.DateN;

    public static bool TryReadSingle(ReadOnlySpan<byte> data, out float value)
    {
        value = data.Length == 4 ? BinaryPrimitives.ReadSingleLittleEndian(data) : 0;
        return data.Length == 4;
    }

    // A float, or a real widened.
    public static bool TryReadDouble(ReadOnlySpan<byte> data, out double value)
    {
        switch (data.Length)
        {
            case 4:
                value = BinaryPrimitives.ReadSingleLittleEndian(data);
                return true;
            case 8:
                value = BinaryPrimitives.ReadDoubleLittleEndian(data);
                return true;
            default:
                value = 0;
                return false;
        }
    }

    public enum DecimalRead
    {
        Ok,
        Malformed,
        OutOfRange,
    }

    // A decimal or numeric value: a sign byte (1 positive), then a little-endian magnitude of 4, 8, 12 or 16 bytes.
    // Trailing zeros are dropped only while the value does not fit System.Decimal; with round, so are other digits after
    // the point, half to even as C#'s decimal arithmetic rounds.
    public static DecimalRead TryReadDecimal(ReadOnlySpan<byte> data, byte scale, out decimal value, bool round = false)
    {
        value = 0;
        if (data.Length is not (5 or 9 or 13 or 17) || data[0] > 1 || scale > 38)
        {
            return DecimalRead.Malformed;
        }

        Span<byte> bytes = stackalloc byte[16];
        bytes.Clear();
        data[1..].CopyTo(bytes);
        UInt128 magnitude = new(
            BinaryPrimitives.ReadUInt64LittleEndian(bytes[8..]),
            BinaryPrimitives.ReadUInt64LittleEndian(bytes)
        );
        int digitsAfterPoint = scale;
        while ((digitsAfterPoint > 28 || magnitude > MaxDecimalMagnitude) && digitsAfterPoint > 0 && magnitude % 10 == 0)
        {
            magnitude /= 10;
            digitsAfterPoint--;
        }

        if (digitsAfterPoint > 28 || magnitude > MaxDecimalMagnitude)
        {
            if (!round || !TryRound(ref magnitude, ref digitsAfterPoint))
            {
                return DecimalRead.OutOfRange;
            }
        }

        ulong low = (ulong)magnitude;
        value = new decimal((int)low, (int)(low >> 32), (int)(ulong)(magnitude >> 64), data[0] == 0, (byte)digitsAfterPoint);
        return DecimalRead.Ok;
    }

    // Each attempt rounds the exact value once, so a digit dropped earlier never rounds a later one a second time.
    private static bool TryRound(ref UInt128 magnitude, ref int digitsAfterPoint)
    {
        UInt128 power = 1;
        for (int dropped = 1; dropped <= digitsAfterPoint; dropped++)
        {
            power *= 10;
            (UInt128 quotient, UInt128 remainder) = UInt128.DivRem(magnitude, power);
            UInt128 half = power / 2;
            if (remainder > half || (remainder == half && UInt128.IsOddInteger(quotient)))
            {
                quotient++;
            }

            if (digitsAfterPoint - dropped <= 28 && quotient <= MaxDecimalMagnitude)
            {
                magnitude = quotient;
                digitsAfterPoint -= dropped;
                return true;
            }
        }

        return false;
    }

    // money: the high then the low 32 bits of a count of ten-thousandths; smallmoney: a 32-bit count.
    public static bool TryReadMoney(ReadOnlySpan<byte> data, out decimal value)
    {
        switch (data.Length)
        {
            case 4:
                value = BinaryPrimitives.ReadInt32LittleEndian(data) / 10_000m;
                return true;
            case 8:
                long units =
                    ((long)BinaryPrimitives.ReadInt32LittleEndian(data) << 32)
                    | BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
                value = units / 10_000m;
                return true;
            default:
                value = 0;
                return false;
        }
    }

    // Days since 0001-01-01 in 3 little-endian bytes.
    public static bool TryReadDate(ReadOnlySpan<byte> data, out DateOnly value)
    {
        value = default;
        if (data.Length != 3)
        {
            return false;
        }

        int days = data[0] | (data[1] << 8) | (data[2] << 16);
        if (days > DateOnly.MaxValue.DayNumber)
        {
            return false;
        }

        value = DateOnly.FromDayNumber(days);
        return true;
    }

    // The byte width of a time value at a scale: 3 for 0 to 2, 4 for 3 and 4, 5 for 5 to 7.
    public static int TimeWidth(byte scale) =>
        scale switch
        {
            <= 2 => 3,
            <= 4 => 4,
            _ => 5,
        };

    // A count of 10^-scale seconds since midnight, as ticks; false past the end of the day.
    public static bool TryReadTime(ReadOnlySpan<byte> data, byte scale, out long ticks)
    {
        ticks = 0;
        if (scale > 7 || data.Length != TimeWidth(scale))
        {
            return false;
        }

        long units = 0;
        for (int i = data.Length - 1; i >= 0; i--)
        {
            units = (units << 8) | data[i];
        }

        for (int i = scale; i < 7; i++)
        {
            units *= 10;
        }

        ticks = units;
        return ticks < TimeSpan.TicksPerDay;
    }

    // datetime2: a time at the column's scale, then a date.
    public static bool TryReadDateTime2(ReadOnlySpan<byte> data, byte scale, out DateTime value)
    {
        value = default;
        int width = TimeWidth(scale);
        if (
            data.Length != width + 3
            || !TryReadTime(data[..width], scale, out long ticks)
            || !TryReadDate(data[width..], out DateOnly date)
        )
        {
            return false;
        }

        value = new DateTime(date.DayNumber * TimeSpan.TicksPerDay + ticks, DateTimeKind.Unspecified);
        return true;
    }

    // datetimeoffset: the UTC time and date of a datetime2, then the offset in minutes.
    public static bool TryReadDateTimeOffset(ReadOnlySpan<byte> data, byte scale, out DateTimeOffset value)
    {
        value = default;
        int width = TimeWidth(scale);
        if (data.Length != width + 5 || !TryReadDateTime2(data[..(width + 3)], scale, out DateTime utc))
        {
            return false;
        }

        short minutes = BinaryPrimitives.ReadInt16LittleEndian(data[(width + 3)..]);
        if (minutes is < -840 or > 840)
        {
            return false;
        }

        TimeSpan offset = TimeSpan.FromMinutes(minutes);
        long local = utc.Ticks + offset.Ticks;
        if (local < DateTime.MinValue.Ticks || local > DateTime.MaxValue.Ticks)
        {
            return false;
        }

        value = new DateTimeOffset(local, offset);
        return true;
    }

    // datetime: signed days since 1900-01-01 and three-hundredths of a second, rounded to milliseconds as SQL Server
    // converts; smalldatetime: unsigned days and minutes.
    public static bool TryReadLegacyDateTime(ReadOnlySpan<byte> data, out DateTime value)
    {
        value = default;
        long ticks;
        if (data.Length == 8)
        {
            int days = BinaryPrimitives.ReadInt32LittleEndian(data);
            uint time = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
            if (time > 25_919_999 || days < MinLegacyDays || days > MaxLegacyDays)
            {
                return false;
            }

            long milliseconds = ((long)time * 20 + 3) / 6;
            ticks = SqlEpochTicks + days * TimeSpan.TicksPerDay + milliseconds * TimeSpan.TicksPerMillisecond;
        }
        else if (data.Length == 4)
        {
            ushort days = BinaryPrimitives.ReadUInt16LittleEndian(data);
            ushort minutes = BinaryPrimitives.ReadUInt16LittleEndian(data[2..]);
            if (minutes >= 1440)
            {
                return false;
            }

            ticks = SqlEpochTicks + days * TimeSpan.TicksPerDay + minutes * TimeSpan.TicksPerMinute;
        }
        else
        {
            return false;
        }

        if (ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks)
        {
            return false;
        }

        value = new DateTime(ticks, DateTimeKind.Unspecified);
        return true;
    }

    // The column's type as SQL Server writes it, such as int, nvarchar(50) or varbinary(max).
    public static string Describe(ColumnMetadata column) =>
        column.Type switch
        {
            ColumnMetadata.Null => "null",
            ColumnMetadata.Int1 => "tinyint",
            ColumnMetadata.Int2 => "smallint",
            ColumnMetadata.Int4 => "int",
            ColumnMetadata.Int8 => "bigint",
            ColumnMetadata.IntN => column.Length switch
            {
                1 => "tinyint",
                2 => "smallint",
                4 => "int",
                _ => "bigint",
            },
            ColumnMetadata.Bit or ColumnMetadata.BitN => "bit",
            ColumnMetadata.Flt4 => "real",
            ColumnMetadata.Flt8 => "float",
            ColumnMetadata.FltN => column.Length == 4 ? "real" : "float",
            ColumnMetadata.Money => "money",
            ColumnMetadata.Money4 => "smallmoney",
            ColumnMetadata.MoneyN => column.Length == 4 ? "smallmoney" : "money",
            ColumnMetadata.DateTime => "datetime",
            ColumnMetadata.DateTim4 => "smalldatetime",
            ColumnMetadata.DateTimN => column.Length == 4 ? "smalldatetime" : "datetime",
            ColumnMetadata.Decimal or ColumnMetadata.DecimalN => Scaled("decimal", column),
            ColumnMetadata.Numeric or ColumnMetadata.NumericN => Scaled("numeric", column),
            ColumnMetadata.Guid => "uniqueidentifier",
            ColumnMetadata.DateN => "date",
            ColumnMetadata.TimeN => Sized("time", column.Scale),
            ColumnMetadata.DateTime2N => Sized("datetime2", column.Scale),
            ColumnMetadata.DateTimeOffsetN => Sized("datetimeoffset", column.Scale),
            ColumnMetadata.NVarChar => Lengthed("nvarchar", column.Length, 2),
            ColumnMetadata.NChar => Lengthed("nchar", column.Length, 2),
            ColumnMetadata.BigVarChar or ColumnMetadata.VarChar => Lengthed("varchar", column.Length, 1),
            ColumnMetadata.BigChar or ColumnMetadata.Char => Lengthed("char", column.Length, 1),
            ColumnMetadata.BigVarBinary or ColumnMetadata.VarBinary => Lengthed("varbinary", column.Length, 1),
            ColumnMetadata.BigBinary or ColumnMetadata.Binary => Lengthed("binary", column.Length, 1),
            ColumnMetadata.Text => "text",
            ColumnMetadata.NText => "ntext",
            ColumnMetadata.Image => "image",
            ColumnMetadata.Xml => "xml",
            ColumnMetadata.Udt => "a CLR type",
            ColumnMetadata.Variant => "sql_variant",
            _ => string.Create(CultureInfo.InvariantCulture, $"TDS type 0x{column.Type:X2}"),
        };

    private static string Scaled(string name, ColumnMetadata column) =>
        string.Create(CultureInfo.InvariantCulture, $"{name}({column.Precision}, {column.Scale})");

    private static string Sized(string name, byte scale) => string.Create(CultureInfo.InvariantCulture, $"{name}({scale})");

    private static string Lengthed(string name, int length, int bytesPerCharacter) =>
        length == ColumnMetadata.MaxLength
            ? name + "(max)"
            : string.Create(CultureInfo.InvariantCulture, $"{name}({length / bytesPerCharacter})");
}
