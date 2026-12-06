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
    public override int MaxIdentifierBytes => 63;

    /// <inheritdoc/>
    public override string StoreType(ScalarKind kind, int? maxLength) =>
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
