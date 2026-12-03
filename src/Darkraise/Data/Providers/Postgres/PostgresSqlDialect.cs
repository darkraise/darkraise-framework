using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Providers.Postgres;

/// <summary>PostgreSQL's SQL text: double-quoted identifiers, <c>$n</c> placeholders and the casts of spec §3.12.</summary>
[Experimental("DRDATA001")]
internal sealed class PostgresSqlDialect : SqlDialect
{
    private PostgresSqlDialect() { }

    public static PostgresSqlDialect Instance { get; } = new();

    /// <inheritdoc/>
    public override string Quote(string identifier)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        return "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    /// <inheritdoc/>
    public override string Placeholder(int ordinal) => string.Create(CultureInfo.InvariantCulture, $"${ordinal}");

    /// <inheritdoc/>
    // A DateTime parameter's written type follows its Kind, so it is never cast; an unknown name is cast.
    public override string ParameterCast(SqlColumn column)
    {
        if (column.Kind == ScalarKind.DateTime)
        {
            return "";
        }

        string type = PostgresTypeNames.Normalize(column.StoreType);
        return type == PostgresTypeNames.Written(column.Kind) ? "" : "::" + type;
    }

    /// <inheritdoc/>
    public override DateTimeKind DateTimeKindOf(string storeType) =>
        PostgresTypeNames.Normalize(storeType) == "timestamp with time zone" ? DateTimeKind.Utc : DateTimeKind.Unspecified;

    /// <inheritdoc/>
    public override string SelectColumn(SqlColumn column)
    {
        string name = Quote(column.Name);
        if (PostgresTypeNames.Reads(column.Kind, PostgresTypeNames.Normalize(column.StoreType)))
        {
            return name;
        }

        string target =
            column.Kind == ScalarKind.DateTime ? "timestamp without time zone" : PostgresTypeNames.Written(column.Kind);
        return name + "::" + target + " AS " + name;
    }
}
