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
