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
        if (type == PostgresTypeNames.Written(column.Kind))
        {
            return "";
        }

        // An unsized character is character(1), and a cast to it truncates; bpchar is the same type with no length.
        return "::" + (type == "character" ? "bpchar" : type);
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

        return name + "::" + ReadType(column.Kind) + " AS " + name;
    }

    /// <inheritdoc/>
    public override bool Reads(ScalarKind kind, string storeType) =>
        PostgresTypeNames.Reads(kind, PostgresTypeNames.Normalize(storeType));

    /// <inheritdoc/>
    public override string WrittenType(ScalarKind kind) => PostgresTypeNames.Written(kind);

    /// <inheritdoc/>
    protected override bool IsWrittenType(ScalarKind kind, string storeType) =>
        PostgresTypeNames.Normalize(storeType) == PostgresTypeNames.Written(kind);

    /// <inheritdoc/>
    // A date or timestamp read through timestamp with time zone would be shifted by the session's time zone.
    protected override string ReadType(ScalarKind kind) =>
        kind == ScalarKind.DateTime ? "timestamp without time zone" : PostgresTypeNames.Written(kind);

    /// <inheritdoc/>
    protected override string StringFunction(SqlStringOperation operation, IReadOnlyList<string> arguments) =>
        operation switch
        {
            SqlStringOperation.Contains => "strpos(" + arguments[0] + ", " + arguments[1] + ") > 0",
            SqlStringOperation.StartsWith => "starts_with(" + arguments[0] + ", " + arguments[1] + ")",
            SqlStringOperation.EndsWith => "right(" + arguments[0] + ", length(" + arguments[1] + ")) = " + arguments[1],
            SqlStringOperation.Length => "length(" + arguments[0] + ")",
            SqlStringOperation.Lower => "lower(" + arguments[0] + ")",
            SqlStringOperation.Upper => "upper(" + arguments[0] + ")",
            _ => "btrim(" + string.Join(", ", arguments) + ")",
        };

    /// <inheritdoc/>
    protected override bool StringFunctionCompares(SqlStringOperation operation) =>
        operation is SqlStringOperation.Contains or SqlStringOperation.EndsWith;

    /// <inheritdoc/>
    protected override string Like(string match, string pattern) => match + " LIKE " + pattern;

    /// <inheritdoc/>
    protected override string Any(string item, string array) => item + " = ANY(" + array + ")";

    /// <inheritdoc/>
    protected override string Cast(string operand, string targetType) => operand + "::" + targetType;

    /// <inheritdoc/>
    protected override string Paging(string? limit, string? offset) =>
        (limit is null ? "" : " LIMIT " + limit) + (offset is null ? "" : " OFFSET " + offset);
}
