using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Providers.MySql;

/// <summary>MySQL's SQL text: backtick-quoted identifiers, a <c>?</c> placeholder per occurrence and <c>CAST</c> targets.</summary>
[Experimental("DRDATA001")]
internal sealed class MySqlSqlDialect : SqlDialect
{
    // MySQL has no OFFSET without LIMIT; its manual gives the largest BIGINT UNSIGNED as "all remaining rows".
    private const string AllRows = "18446744073709551615";

    private MySqlSqlDialect() { }

    public static MySqlSqlDialect Instance { get; } = new();

    /// <inheritdoc/>
    public override string ProductName => "MySQL";

    /// <inheritdoc/>
    public override string Quote(string identifier)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        return "`" + identifier.Replace("`", "``", StringComparison.Ordinal) + "`";
    }

    /// <inheritdoc/>
    public override string Placeholder(int ordinal) => "?";

    /// <inheritdoc/>
    public override SqlPlaceholderMode PlaceholderMode => SqlPlaceholderMode.PerOccurrence;

    /// <inheritdoc/>
    // The binary protocol carries each parameter's type, and the server converts it to the column's.
    public override string ParameterCast(SqlColumn column) => "";

    /// <inheritdoc/>
    public override string SelectColumn(SqlColumn column)
    {
        string name = Quote(column.Name);
        return Reads(column.Kind, column.StoreType) ? name : Cast(name, ReadType(column.Kind)) + " AS " + name;
    }

    /// <inheritdoc/>
    /// <remarks>Owner decision 6: a <c>datetime</c> column holds UTC; any other store type is Unspecified.</remarks>
    public override DateTimeKind DateTimeKindOf(string storeType) =>
        MySqlTypeNames.Normalize(storeType) is "datetime" or "timestamp" ? DateTimeKind.Utc : DateTimeKind.Unspecified;

    /// <inheritdoc/>
    public override bool Reads(ScalarKind kind, string storeType) =>
        MySqlTypeNames.Reads(kind, MySqlTypeNames.Normalize(storeType));

    /// <inheritdoc/>
    public override string WrittenType(ScalarKind kind) => MySqlTypeNames.Written(kind);

    /// <inheritdoc/>
    protected override bool IsWrittenType(ScalarKind kind, string storeType) =>
        MySqlTypeNames.Normalize(storeType) == MySqlTypeNames.Normalize(MySqlTypeNames.Written(kind));

    /// <inheritdoc/>
    protected override string ReadType(ScalarKind kind) => MySqlTypeNames.Written(kind);

    /// <inheritdoc/>
    protected override string Cast(string operand, string targetType) =>
        "CAST(" + operand + " AS " + MySqlTypeNames.CastTarget(targetType) + ")";

    /// <inheritdoc/>
    public override string NullSafeEquals(string left, string right) => left + " <=> " + right;

    /// <inheritdoc/>
    public override string Concat(IReadOnlyList<string> operands)
    {
        ArgumentNullException.ThrowIfNull(operands);
        return "CONCAT(" + string.Join(", ", operands) + ")";
    }

    /// <inheritdoc/>
    // MySQL already orders NULL first ascending and last descending.
    public override string NullOrdering(bool descending, bool nullable) => "";

    /// <inheritdoc/>
    // The MySQL 8.4 manual's operator precedence: comparison, IS, LIKE and IN share one level.
    public override int Precedence(SqlOperatorKind kind) =>
        kind switch
        {
            SqlOperatorKind.Is or SqlOperatorKind.Like or SqlOperatorKind.In => (int)SqlOperatorKind.Comparison,
            _ => (int)kind,
        };

    /// <inheritdoc/>
    public override bool NonAssociative(SqlOperatorKind kind) =>
        kind is SqlOperatorKind.Comparison or SqlOperatorKind.Is or SqlOperatorKind.Like or SqlOperatorKind.In;

    /// <inheritdoc/>
    public override bool SupportsReturning => false;

    /// <inheritdoc/>
    public override string IdentityClause => "AUTO_INCREMENT";

    /// <inheritdoc/>
    public override string EmptyInsertValues => "() VALUES ()";

    /// <inheritdoc/>
    protected override string Paging(string? limit, string? offset) =>
        offset is null ? (limit is null ? "" : " LIMIT " + limit) : " LIMIT " + (limit ?? AllRows) + " OFFSET " + offset;

    /// <inheritdoc/>
    public override string Divide(string left, string right, bool integer) => throw Unsupported("division");

    /// <inheritdoc/>
    public override string ColumnDefault(string storeType, string sql) => throw Unsupported("column defaults");

    /// <inheritdoc/>
    /// <exception cref="ArgumentException"><paramref name="collation"/> is not a bare collation name.</exception>
    public override string Collate(string collation) =>
        MySqlTypeNames.IsCollationName(collation)
            ? "COLLATE " + collation
            : throw new ArgumentException("A MySQL collation name has only letters, digits and underscores.", nameof(collation));

    /// <inheritdoc/>
    public override IReadOnlyList<SqlSetter> OrderSetters(UpdateExpression update, bool keyed) =>
        throw Unsupported("bulk updates");

    /// <inheritdoc/>
    protected override string StringFunction(SqlStringOperation operation, IReadOnlyList<string> arguments) =>
        throw Unsupported("string methods");

    /// <inheritdoc/>
    protected override bool StringFunctionCompares(SqlStringOperation operation) => throw Unsupported("string methods");

    /// <inheritdoc/>
    protected override string Like(string match, string pattern) => throw Unsupported("LIKE");

    /// <inheritdoc/>
    protected override string Any(string item, string array) => throw Unsupported("list Contains");

    /// <inheritdoc/>
    protected override string DatePart(SqlDateField field, string operand) => throw Unsupported("date parts");

    /// <inheritdoc/>
    protected override string DateTruncate(string operand, bool utc) => throw Unsupported("date truncation");

    /// <inheritdoc/>
    protected override string AtUtc(string operand) => throw Unsupported("date conversions");

    /// <inheritdoc/>
    protected override string SetOperator(SqlSetKind kind) => throw Unsupported("set operations");

    /// <inheritdoc/>
    protected override string SetOperand(string select) => throw Unsupported("set operations");

    /// <inheritdoc/>
    protected override string KeyedUpdate(string target, string set, string source, string alias, string keys) =>
        throw Unsupported("keyed bulk updates");

    /// <inheritdoc/>
    protected override string KeyedDelete(string target, string source, string alias, string keys) =>
        throw Unsupported("keyed bulk deletes");

    /// <inheritdoc/>
    public override string CreateSavepoint(string identifier) => throw Unsupported("savepoints");

    /// <inheritdoc/>
    public override string RollbackToSavepoint(string identifier) => throw Unsupported("savepoints");

    /// <inheritdoc/>
    public override string ReleaseSavepoint(string identifier) => throw Unsupported("savepoints");

    private static NotSupportedException Unsupported(string form) => new($"The MySQL provider does not translate {form} yet.");
}
