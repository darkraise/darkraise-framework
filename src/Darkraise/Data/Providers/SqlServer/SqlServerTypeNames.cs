using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Providers.SqlServer;

// The cast rule's name table for SQL Server: store type names are compared after removing size and precision, the
// brackets of a quoted name and a synonym. Reads follows the driver's getters (SqlServerRowReader) and is never wider
// than them: narrower only costs a cast, wider fails the read.
[Experimental("DRDATA001")]
internal static class SqlServerTypeNames
{
    /// <summary>
    /// The type a decimal is computed in: a name with no precision, because SQL Server derives one from the operands and
    /// any precision written here would round a value some operand holds.
    /// </summary>
    public const string ComputedDecimal = "decimal";

    /// <summary>The store type in lower case, its size and precision removed, a synonym replaced by its canonical name.</summary>
    /// <remarks>
    /// The shared writer's own names are among the synonyms: <c>boolean</c>, <c>integer</c> and
    /// <c>timestamp without time zone</c>.
    /// </remarks>
    public static string Normalize(string storeType)
    {
        ArgumentNullException.ThrowIfNull(storeType);
        var name = new StringBuilder();
        var size = new StringBuilder();
        int depth = 0;
        foreach (char c in storeType)
        {
            if (c == '(')
                depth++;
            else if (c == ')')
                depth = Math.Max(0, depth - 1);
            else if (depth > 0)
                size.Append(c);
            else if (!char.IsWhiteSpace(c) && c is not ('[' or ']'))
                name.Append(char.ToLowerInvariant(c));
            else if (name.Length > 0 && name[^1] != ' ')
                name.Append(' ');
        }

        return name.ToString().TrimEnd() switch
        {
            "boolean" => "bit",
            "integer" => "int",
            "dec" or "numeric" => "decimal",
            "double precision" => "float",
            // float(1) to float(24) is stored as a real.
            "float" when int.TryParse(size.ToString(), CultureInfo.InvariantCulture, out int bits) && bits <= 24 => "real",
            "character" => "char",
            "char varying" or "character varying" => "varchar",
            "national character" or "national char" => "nchar",
            "national character varying" or "national char varying" => "nvarchar",
            "national text" => "ntext",
            "binary varying" => "varbinary",
            "timestamp" => "rowversion",
            "timestamp without time zone" => "datetime2",
            var other => other,
        };
    }

    /// <summary>Whether the type is one of the <c>(max)</c> types, which no index key can hold.</summary>
    public static bool IsMax(string storeType) =>
        string.Concat(storeType.Where(c => !char.IsWhiteSpace(c))).EndsWith("(max)", StringComparison.OrdinalIgnoreCase);

    /// <summary>The store type a value of <paramref name="kind"/> is computed in.</summary>
    public static string Written(ScalarKind kind) =>
        kind switch
        {
            ScalarKind.Boolean => "bit",
            ScalarKind.Int16 => "smallint",
            ScalarKind.Int32 => "int",
            ScalarKind.Int64 => "bigint",
            ScalarKind.Single => "real",
            ScalarKind.Double => "float",
            ScalarKind.Decimal => ComputedDecimal,
            ScalarKind.String => "nvarchar(max)",
            ScalarKind.Bytes => "varbinary(max)",
            ScalarKind.Guid => "uniqueidentifier",
            ScalarKind.DateOnly => "date",
            ScalarKind.TimeOnly or ScalarKind.TimeSpan => "time(7)",
            ScalarKind.DateTime => "datetime2(7)",
            ScalarKind.DateTimeOffset => "datetimeoffset(7)",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a scalar kind."),
        };

    /// <summary>Whether the driver's getter for <paramref name="kind"/> reads a value of the normalized type.</summary>
    /// <remarks><c>text</c> is the name of the shared writer's string literals; no column of it passes the model build.</remarks>
    public static bool Reads(ScalarKind kind, string normalizedStoreType) =>
        kind switch
        {
            ScalarKind.Boolean => normalizedStoreType == "bit",
            ScalarKind.Int16 => normalizedStoreType is "tinyint" or "smallint",
            ScalarKind.Int32 => normalizedStoreType is "tinyint" or "smallint" or "int",
            ScalarKind.Int64 => normalizedStoreType is "tinyint" or "smallint" or "int" or "bigint",
            ScalarKind.Single => normalizedStoreType == "real",
            ScalarKind.Double => normalizedStoreType is "real" or "float",
            ScalarKind.Decimal => normalizedStoreType is "decimal" or "money" or "smallmoney",
            ScalarKind.String => normalizedStoreType is "char" or "varchar" or "nchar" or "nvarchar" or "sysname" or "text",
            ScalarKind.Bytes => normalizedStoreType is "binary" or "varbinary" or "rowversion",
            ScalarKind.Guid => normalizedStoreType == "uniqueidentifier",
            ScalarKind.DateOnly => normalizedStoreType == "date",
            ScalarKind.TimeOnly or ScalarKind.TimeSpan => normalizedStoreType == "time",
            ScalarKind.DateTime => normalizedStoreType is "datetime2" or "datetime" or "smalldatetime" or "date",
            ScalarKind.DateTimeOffset => normalizedStoreType == "datetimeoffset",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a scalar kind."),
        };

    /// <summary>Whether <paramref name="collation"/> is a name the text can write bare: ASCII letters, digits and underscores.</summary>
    public static bool IsCollationName(string collation) =>
        collation.Length > 0 && collation.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
}
