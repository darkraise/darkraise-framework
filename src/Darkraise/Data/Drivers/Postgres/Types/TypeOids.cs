using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Data.Drivers.Postgres.Types;

// The OIDs of PostgreSQL's built-in types the driver reads or writes (pg_type.dat).
[Experimental("DRDATA001")]
internal static class TypeOids
{
    public const uint Name = 19;
    public const uint Int8 = 20;
    public const uint Int2 = 21;
    public const uint Int4 = 23;
    public const uint Text = 25;
    public const uint Unknown = 705;
    public const uint Bpchar = 1042;
    public const uint Varchar = 1043;

    // The type's SQL name for messages; an OID the driver does not know is shown as its number.
    public static string Describe(uint oid) =>
        oid switch
        {
            Name => "name",
            Int8 => "int8",
            Int2 => "int2",
            Int4 => "int4",
            Text => "text",
            Unknown => "unknown",
            Bpchar => "bpchar",
            Varchar => "varchar",
            _ => string.Create(CultureInfo.InvariantCulture, $"type {oid}"),
        };
}
