using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Data.Drivers.Postgres.Types;

// The OIDs of PostgreSQL's built-in types the driver reads or writes (pg_type.dat).
[Experimental("DRDATA001")]
internal static class TypeOids
{
    public const uint Bool = 16;
    public const uint Bytea = 17;
    public const uint Name = 19;
    public const uint Int8 = 20;
    public const uint Int2 = 21;
    public const uint Int4 = 23;
    public const uint Text = 25;
    public const uint Xid = 28;
    public const uint Json = 114;
    public const uint Xml = 142;
    public const uint Float4 = 700;
    public const uint Float8 = 701;
    public const uint Unknown = 705;
    public const uint Bpchar = 1042;
    public const uint Varchar = 1043;
    public const uint Date = 1082;
    public const uint Time = 1083;
    public const uint Timestamp = 1114;
    public const uint Timestamptz = 1184;
    public const uint Interval = 1186;
    public const uint Numeric = 1700;
    public const uint Uuid = 2950;
    public const uint Jsonb = 3802;

    // The type's SQL name for messages; an OID the driver does not know is shown as its number.
    public static string Describe(uint oid) =>
        oid switch
        {
            Bool => "bool",
            Bytea => "bytea",
            Name => "name",
            Int8 => "int8",
            Int2 => "int2",
            Int4 => "int4",
            Text => "text",
            Xid => "xid",
            Json => "json",
            Xml => "xml",
            Float4 => "float4",
            Float8 => "float8",
            Unknown => "unknown",
            Bpchar => "bpchar",
            Varchar => "varchar",
            Date => "date",
            Time => "time",
            Timestamp => "timestamp",
            Timestamptz => "timestamptz",
            Interval => "interval",
            Numeric => "numeric",
            Uuid => "uuid",
            Jsonb => "jsonb",
            _ => string.Create(CultureInfo.InvariantCulture, $"type {oid}"),
        };

    // A fixed-size value of the wrong length; the row is still framed, so the connection stays usable.
    public static DatabaseProtocolException WrongLength(uint oid) =>
        new($"The server sent a {Describe(oid)} value whose length does not fit the type.");
}
