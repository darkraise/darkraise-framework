using System.Buffers.Binary;
using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Data.Drivers.MySql.Types;

// The values of binary-protocol rows and parameters (spec §3.6): integers little-endian at their type's width, strings
// and decimals as length-encoded bytes, temporal values as a length byte and their fields.
[Experimental("DRDATA001")]
internal static class BinaryCodecs
{
    // The collation id the server reports for binary strings and BLOBs.
    public const ushort BinaryCharacterSet = 63;

    // How a binary row lays a type out: a fixed width, a length byte and that many bytes, or length-encoded bytes.
    public const int LengthByte = 0;
    public const int LengthEncoded = -1;

    public static int Layout(byte type) =>
        type switch
        {
            ColumnTypes.Tiny => 1,
            ColumnTypes.Short or ColumnTypes.Year => 2,
            ColumnTypes.Long or ColumnTypes.Int24 or ColumnTypes.Float => 4,
            ColumnTypes.LongLong or ColumnTypes.Double => 8,
            ColumnTypes.Date or ColumnTypes.DateTime or ColumnTypes.Timestamp or ColumnTypes.Time => LengthByte,
            _ => LengthEncoded,
        };

    public static bool IsInteger(byte type) =>
        type
            is ColumnTypes.Tiny
                or ColumnTypes.Short
                or ColumnTypes.Int24
                or ColumnTypes.Long
                or ColumnTypes.LongLong
                or ColumnTypes.Year;

    // False when the value lies outside long's range (an unsigned BIGINT above long.MaxValue). data has the width
    // Layout gives the type; MEDIUMINT travels in four bytes.
    public static bool TryReadInt64(ReadOnlySpan<byte> data, byte type, bool unsigned, out long value)
    {
        switch (type)
        {
            case ColumnTypes.Tiny:
                value = unsigned ? data[0] : (sbyte)data[0];
                return true;
            case ColumnTypes.Short or ColumnTypes.Year:
                value = unsigned ? BinaryPrimitives.ReadUInt16LittleEndian(data) : BinaryPrimitives.ReadInt16LittleEndian(data);
                return true;
            case ColumnTypes.Long or ColumnTypes.Int24:
                value = unsigned ? BinaryPrimitives.ReadUInt32LittleEndian(data) : BinaryPrimitives.ReadInt32LittleEndian(data);
                return true;
            default:
                value = BinaryPrimitives.ReadInt64LittleEndian(data);
                return !unsigned || value >= 0;
        }
    }

    public static float ReadSingle(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadSingleLittleEndian(data);

    public static double ReadDouble(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadDoubleLittleEndian(data);

    // The lengths a binary DATETIME may have: zero, the date, the date and time, and with microseconds.
    public static bool IsDateTimeLength(int length) => length is 0 or 4 or 7 or 11;

    // False for the zero date and for fields DateTime cannot hold. data has a length IsDateTimeLength allows.
    public static bool TryReadDateTime(ReadOnlySpan<byte> data, out DateTime value)
    {
        value = default;
        if (data.Length == 0)
        {
            return false;
        }

        int year = BinaryPrimitives.ReadUInt16LittleEndian(data);
        int month = data[2];
        int day = data[3];
        int hour = data.Length > 4 ? data[4] : 0;
        int minute = data.Length > 4 ? data[5] : 0;
        int second = data.Length > 4 ? data[6] : 0;
        uint microseconds = data.Length > 7 ? BinaryPrimitives.ReadUInt32LittleEndian(data[7..]) : 0;
        if (
            year is < 1 or > 9999
            || month is < 1 or > 12
            || day < 1
            || day > DateTime.DaysInMonth(year, month)
            || hour > 23
            || minute > 59
            || second > 59
            || microseconds > 999_999
        )
        {
            return false;
        }

        value = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified).AddTicks(microseconds * 10L);
        return true;
    }

    // The lengths a binary TIME may have: zero, the days and fields, and with microseconds.
    public static bool IsTimeLength(int length) => length is 0 or 8 or 12;

    // False for fields outside TIME's range, -838:59:59 to 838:59:59. data has a length IsTimeLength allows.
    public static bool TryReadTime(ReadOnlySpan<byte> data, out TimeSpan value)
    {
        value = TimeSpan.Zero;
        if (data.Length == 0)
        {
            return true;
        }

        bool negative = data[0] switch
        {
            0 => false,
            1 => true,
            _ => throw new DatabaseProtocolException("The server sent a binary TIME whose sign byte is neither 0 nor 1."),
        };
        uint days = BinaryPrimitives.ReadUInt32LittleEndian(data[1..]);
        int hour = data[5];
        int minute = data[6];
        int second = data[7];
        uint microseconds = data.Length > 8 ? BinaryPrimitives.ReadUInt32LittleEndian(data[8..]) : 0;
        if (days > 34 || hour > 23 || minute > 59 || second > 59 || microseconds > 999_999)
        {
            return false;
        }

        long ticks =
            (((days * 24L + hour) * 60 + minute) * 60 + second) * TimeSpan.TicksPerSecond
            + microseconds * TimeSpan.TicksPerMicrosecond;
        value = TimeSpan.FromTicks(negative ? -ticks : ticks);
        return value.Duration() <= MaxTime;
    }

    // The magnitude bound of MySQL's TIME.
    public static readonly TimeSpan MaxTime = new(838, 59, 59);

    // A GUID judged by its value: 36 characters in the D form from a string column, 16 bytes in RFC 4122 order from a
    // binary one.
    public static bool TryReadGuid(ReadOnlySpan<byte> data, bool binary, out Guid value)
    {
        if (binary)
        {
            if (data.Length == 16)
            {
                value = new Guid(data, bigEndian: true);
                return true;
            }

            value = default;
            return false;
        }

        value = default;
        return data.Length == 36 && Utf8Parser.TryParse(data, out value, out int consumed, 'D') && consumed == 36;
    }

    // DATE as its four bytes: year, month, day.
    public static void WriteDate(Span<byte> destination, DateOnly value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(destination, (ushort)value.Year);
        destination[2] = (byte)value.Month;
        destination[3] = (byte)value.Day;
    }

    // DATETIME as its eleven bytes: the date, the time of day and the microseconds; ticks below a microsecond are dropped.
    public static void WriteDateTime(Span<byte> destination, DateTime value)
    {
        WriteDate(destination, DateOnly.FromDateTime(value));
        destination[4] = (byte)value.Hour;
        destination[5] = (byte)value.Minute;
        destination[6] = (byte)value.Second;
        BinaryPrimitives.WriteUInt32LittleEndian(
            destination[7..],
            (uint)(value.Ticks % TimeSpan.TicksPerSecond / TimeSpan.TicksPerMicrosecond)
        );
    }

    // TIME as its twelve bytes: the sign, the days, the hours, minutes and seconds, and the microseconds; ticks below a
    // microsecond are dropped. The caller has checked the range.
    public static void WriteTime(Span<byte> destination, TimeSpan value)
    {
        long ticks = Math.Abs(value.Ticks);
        destination[0] = value.Ticks < 0 ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt32LittleEndian(destination[1..], (uint)(ticks / TimeSpan.TicksPerDay));
        destination[5] = (byte)(ticks / TimeSpan.TicksPerHour % 24);
        destination[6] = (byte)(ticks / TimeSpan.TicksPerMinute % 60);
        destination[7] = (byte)(ticks / TimeSpan.TicksPerSecond % 60);
        BinaryPrimitives.WriteUInt32LittleEndian(
            destination[8..],
            (uint)(ticks % TimeSpan.TicksPerSecond / TimeSpan.TicksPerMicrosecond)
        );
    }

    public static void WriteInt32(Span<byte> destination, int value) =>
        BinaryPrimitives.WriteInt32LittleEndian(destination, value);

    public static void WriteInt64(Span<byte> destination, long value) =>
        BinaryPrimitives.WriteInt64LittleEndian(destination, value);

    // The type a parameter of each kind is sent as.
    public static byte TypeOf(ScalarKind kind, MySqlGuidFormat guidFormat) =>
        kind switch
        {
            ScalarKind.Boolean => ColumnTypes.Tiny,
            ScalarKind.Int16 => ColumnTypes.Short,
            ScalarKind.Int32 => ColumnTypes.Long,
            ScalarKind.Int64 => ColumnTypes.LongLong,
            ScalarKind.Single => ColumnTypes.Float,
            ScalarKind.Double => ColumnTypes.Double,
            ScalarKind.Decimal => ColumnTypes.NewDecimal,
            ScalarKind.String => ColumnTypes.VarString,
            ScalarKind.Bytes => ColumnTypes.Blob,
            ScalarKind.Guid => guidFormat == MySqlGuidFormat.Binary16 ? ColumnTypes.Blob : ColumnTypes.VarString,
            ScalarKind.DateOnly => ColumnTypes.Date,
            ScalarKind.TimeOnly or ScalarKind.TimeSpan => ColumnTypes.Time,
            ScalarKind.DateTime or ScalarKind.DateTimeOffset => ColumnTypes.DateTime,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), "The kind is not a ScalarKind member."),
        };
}
