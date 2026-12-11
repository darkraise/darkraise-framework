using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Providers.Postgres;

/// <summary>PostgreSQL's store types, the defaults of Npgsql's EF Core provider 10.</summary>
[Experimental("DRDATA001")]
internal sealed class PostgresStoreTypeMapping : StoreTypeMapping
{
    private PostgresStoreTypeMapping() { }

    public static PostgresStoreTypeMapping Instance { get; } = new();

    /// <inheritdoc/>
    /// <remarks>NAMEDATALEN - 1: PostgreSQL silently truncates a longer identifier.</remarks>
    public override int MaxIdentifierLength => 63;

    /// <inheritdoc/>
    public override bool IdentifiersCountCharacters => false;

    /// <inheritdoc/>
    public override string IdentifierLimitText => "PostgreSQL's 63 bytes";

    /// <inheritdoc/>
    public override string RowVersionRequirement => "a row version on PostgreSQL is a uint mapped to the system column xmin.";

    /// <inheritdoc/>
    /// <remarks>Npgsql's mapping: the transaction id that last wrote the row, read and compared through text.</remarks>
    public override bool TryRowVersion(Type clrType, out RowVersionColumn column)
    {
        ArgumentNullException.ThrowIfNull(clrType);
        if (clrType == typeof(uint))
        {
            column = new RowVersionColumn("xmin", "xid", ScalarKind.Int64);
            return true;
        }

        column = default;
        return false;
    }

    /// <inheritdoc/>
    public override bool ComparesForEquality(string storeType, out string alternative)
    {
        ArgumentNullException.ThrowIfNull(storeType);
        if (string.Equals(storeType, "json", StringComparison.OrdinalIgnoreCase))
        {
            alternative = "jsonb";
            return false;
        }
        if (string.Equals(storeType, "xml", StringComparison.OrdinalIgnoreCase))
        {
            alternative = "text";
            return false;
        }

        alternative = "";
        return true;
    }

    /// <inheritdoc/>
    /// <remarks>PostgreSQL indexes <c>text</c> and <c>bytea</c> whole, so <paramref name="keyed"/> changes nothing.</remarks>
    public override string StoreType(ScalarKind kind, int? maxLength, bool keyed) =>
        kind switch
        {
            ScalarKind.Boolean => "boolean",
            ScalarKind.Int16 => "smallint",
            ScalarKind.Int32 => "integer",
            ScalarKind.Int64 => "bigint",
            ScalarKind.Single => "real",
            ScalarKind.Double => "double precision",
            ScalarKind.Decimal => "numeric",
            ScalarKind.String => maxLength is { } length
                ? string.Create(CultureInfo.InvariantCulture, $"character varying({length})")
                : "text",
            ScalarKind.Bytes => "bytea",
            ScalarKind.Guid => "uuid",
            ScalarKind.DateOnly => "date",
            ScalarKind.TimeOnly => "time without time zone",
            ScalarKind.DateTime => "timestamp with time zone",
            ScalarKind.DateTimeOffset => "timestamp with time zone",
            ScalarKind.TimeSpan => "interval",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a scalar kind."),
        };
}
