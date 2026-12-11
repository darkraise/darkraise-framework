using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Providers.Postgres;

// The cast rule's name table (spec §3.12): store type names are compared after removing size and precision and mapping
// PostgreSQL's aliases to one canonical name. Written and Reads mirror the driver's codecs (PostgresParameterWriter's
// OidOf and PostgresRowReader's getters); a change there must change these too.
[Experimental("DRDATA001")]
internal static class PostgresTypeNames
{
    /// <summary>The store type in lower case, its size and precision removed, an alias replaced by its canonical name.</summary>
    public static string Normalize(string storeType)
    {
        ArgumentNullException.ThrowIfNull(storeType);
        var name = new StringBuilder(storeType.Length);
        int depth = 0;
        bool space = false;
        foreach (char c in storeType)
        {
            if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth = Math.Max(0, depth - 1);
            }
            else if (depth > 0)
            {
                continue;
            }
            else if (char.IsWhiteSpace(c))
            {
                space = name.Length > 0;
            }
            else
            {
                if (space)
                {
                    name.Append(' ');
                    space = false;
                }

                name.Append(char.ToLowerInvariant(c));
            }
        }

        string normalized = name.ToString();
        return normalized switch
        {
            "int4" or "int" => "integer",
            "int2" => "smallint",
            "int8" => "bigint",
            "float4" => "real",
            "float8" => "double precision",
            "bool" => "boolean",
            "varchar" => "character varying",
            "char" or "bpchar" => "character",
            "timestamptz" => "timestamp with time zone",
            "timestamp" => "timestamp without time zone",
            "timetz" => "time with time zone",
            "time" => "time without time zone",
            "decimal" => "numeric",
            _ => normalized,
        };
    }

    /// <summary>The canonical name of the type the driver writes for <paramref name="kind"/> (a null DateTime's).</summary>
    public static string Written(ScalarKind kind) =>
        kind switch
        {
            ScalarKind.Boolean => "boolean",
            ScalarKind.Int16 => "smallint",
            ScalarKind.Int32 => "integer",
            ScalarKind.Int64 => "bigint",
            ScalarKind.Single => "real",
            ScalarKind.Double => "double precision",
            ScalarKind.Decimal => "numeric",
            ScalarKind.String => "text",
            ScalarKind.Bytes => "bytea",
            ScalarKind.Guid => "uuid",
            ScalarKind.DateOnly => "date",
            ScalarKind.TimeOnly => "time without time zone",
            ScalarKind.DateTime or ScalarKind.DateTimeOffset => "timestamp with time zone",
            ScalarKind.TimeSpan => "interval",
            _ => throw new UnreachableException(),
        };

    /// <summary>
    /// The type a value of the normalized store type is cast through, to and from any other type, or null: <c>xid</c> has
    /// no cast to or from <c>bigint</c>, only to and from <c>text</c>.
    /// </summary>
    public static string? Through(string normalizedStoreType) => normalizedStoreType == "xid" ? "text" : null;

    /// <summary>Whether the driver's getter for <paramref name="kind"/> reads a binary value of the normalized type.</summary>
    public static bool Reads(ScalarKind kind, string normalizedStoreType) =>
        kind switch
        {
            ScalarKind.Int16 or ScalarKind.Int32 or ScalarKind.Int64 => normalizedStoreType
                is "smallint"
                    or "integer"
                    or "bigint",
            ScalarKind.Double => normalizedStoreType is "real" or "double precision",
            ScalarKind.String => normalizedStoreType
                is "text"
                    or "character varying"
                    or "character"
                    or "name"
                    or "json"
                    or "jsonb"
                    or "xml",
            ScalarKind.DateTime => normalizedStoreType is "timestamp with time zone" or "timestamp without time zone",
            ScalarKind.TimeSpan => normalizedStoreType is "interval" or "time without time zone",
            _ => normalizedStoreType == Written(kind),
        };
}
