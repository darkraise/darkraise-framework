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

    // DECIMAL travels as its ASCII digits; false when they do not parse as a decimal, or not wholly.
    public static bool TryReadDecimal(ReadOnlySpan<byte> data, out decimal value) =>
        Utf8Parser.TryParse(data, out value, out int consumed) && consumed == data.Length;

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

    // A GUID stored as CHAR(36), in the D form.
    public static bool TryReadGuidText(ReadOnlySpan<byte> data, out Guid value) =>
        Utf8Parser.TryParse(data, out value, out int consumed, 'D') && consumed == data.Length;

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
