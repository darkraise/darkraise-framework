using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Data.Drivers.MySql.Protocol;

// The MYSQL_TYPE_* codes a column definition can carry to a client. The server-internal codes (NEWDATE, TIMESTAMP2,
// DATETIME2, TIME2, TYPED_ARRAY, INVALID, BOOL) never reach the wire and are not listed. The fuzz guard reflects over
// these constants, so each one is a type the values target serves.
[Experimental("DRDATA001")]
internal static class ColumnTypes
{
    public const byte Decimal = 0;
    public const byte Tiny = 1;
    public const byte Short = 2;
    public const byte Long = 3;
    public const byte Float = 4;
    public const byte Double = 5;
    public const byte Null = 6;
    public const byte Timestamp = 7;
    public const byte LongLong = 8;
    public const byte Int24 = 9;
    public const byte Date = 10;
    public const byte Time = 11;
    public const byte DateTime = 12;
    public const byte Year = 13;
    public const byte VarChar = 15;
    public const byte Bit = 16;
    public const byte Vector = 242;
    public const byte Json = 245;
    public const byte NewDecimal = 246;
    public const byte Enum = 247;
    public const byte Set = 248;
    public const byte TinyBlob = 249;
    public const byte MediumBlob = 250;
    public const byte LongBlob = 251;
    public const byte Blob = 252;
    public const byte VarString = 253;
    public const byte String = 254;
    public const byte Geometry = 255;

    // The SQL name a message gives the type; an unlisted code is named by its number.
    public static string Describe(byte type) =>
        type switch
        {
            Decimal or NewDecimal => "DECIMAL",
            Tiny => "TINYINT",
            Short => "SMALLINT",
            Long => "INT",
            Float => "FLOAT",
            Double => "DOUBLE",
            Null => "NULL",
            Timestamp => "TIMESTAMP",
            LongLong => "BIGINT",
            Int24 => "MEDIUMINT",
            Date => "DATE",
            Time => "TIME",
            DateTime => "DATETIME",
            Year => "YEAR",
            VarChar or VarString => "VARCHAR",
            Bit => "BIT",
            Vector => "VECTOR",
            Json => "JSON",
            Enum => "ENUM",
            Set => "SET",
            TinyBlob => "TINYBLOB",
            MediumBlob => "MEDIUMBLOB",
            LongBlob => "LONGBLOB",
            Blob => "BLOB",
            String => "CHAR",
            Geometry => "GEOMETRY",
            _ => string.Create(CultureInfo.InvariantCulture, $"type 0x{type:X2}"),
        };
}
