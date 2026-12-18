using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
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
    // A statement is atomic; only a procedure runs several, or commits by itself.
    public override bool RawTextMayCommitInParts(string sql) => ProcedureCall.Leads(sql, mySql: true);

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
        MySqlTypeNames.Normalize(storeType) == "datetime" ? DateTimeKind.Utc : DateTimeKind.Unspecified;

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
    // DIV truncates toward zero, as C#'s integer division does; / of two integers would give a decimal.
    public override string Divide(string left, string right, bool integer) => left + (integer ? " DIV " : " / ") + right;

    /// <inheritdoc/>
    public override bool NullSafeEqualityInQueries => true;

    /// <inheritdoc/>
    // A decimal computed by the server carries the scale it chose (30 for a division), more than a decimal reads.
    private protected override bool RecastsComputed(ScalarKind kind) => kind == ScalarKind.Decimal;

    /// <inheritdoc/>
    private protected override bool CastIsCall => true;

    /// <inheritdoc/>
    private protected override bool MergesDerivedTables => true;

    /// <inheritdoc/>
    /// <remarks>MySQL's TRIM removes the space alone: the set is a REGEXP_REPLACE pattern of ICU escapes.</remarks>
    public override string TrimArgument(string characters)
    {
        ArgumentNullException.ThrowIfNull(characters);
        var set = new StringBuilder();
        foreach (char c in characters)
            set.Append(CultureInfo.InvariantCulture, $"\\x{{{(int)c:X4}}}");
        return "^[" + set + "]+|[" + set + "]+\\z";
    }

    /// <inheritdoc/>
    /// <remarks>MySQL compares json values as JSON documents, which C# does not.</remarks>
    public override string? EqualityProblem(string storeType) =>
        MySqlTypeNames.Normalize(storeType) == "json"
            ? "MySQL compares a json column as a JSON document, not as C# compares its text; map the column as longtext."
            : null;

    /// <inheritdoc/>
    /// <remarks>
    /// MySQL takes a bare literal default except on a TEXT, BLOB or JSON column (error 1101), and any other expression
    /// (a function such as <c>UTC_TIMESTAMP(6)</c>) only in parentheses.
    /// </remarks>
    public override string ColumnDefault(string storeType, string sql) =>
        IsBareLiteral(sql)
        && MySqlTypeNames.Normalize(storeType)
            is not (
                "tinytext"
                or "text"
                or "mediumtext"
                or "longtext"
                or "tinyblob"
                or "blob"
                or "mediumblob"
                or "longblob"
                or "json"
            )
            ? "DEFAULT " + sql
            : "DEFAULT (" + sql + ")";

    private static readonly SearchValues<char> HexDigits = SearchValues.Create("0123456789abcdefABCDEF");

    // A number, a quoted string with no backslash, a hexadecimal literal, NULL, TRUE or FALSE.
    private static bool IsBareLiteral(string sql)
    {
        ReadOnlySpan<char> text = sql.AsSpan().Trim();
        if (
            text.Equals("NULL", StringComparison.OrdinalIgnoreCase)
            || text.Equals("TRUE", StringComparison.OrdinalIgnoreCase)
            || text.Equals("FALSE", StringComparison.OrdinalIgnoreCase)
        )
            return true;
        if (text.Length >= 2 && text[0] == '\'' && text[^1] == '\'')
        {
            ReadOnlySpan<char> inner = text[1..^1];
            for (int i = 0; i < inner.Length; i++)
            {
                if (inner[i] == '\\' || (inner[i] == '\'' && (++i == inner.Length || inner[i] != '\'')))
                    return false;
            }
            return true;
        }
        if (text.Length > 2 && text[0] == '0' && text[1] is 'x' or 'X')
            return !text[2..].ContainsAnyExcept(HexDigits);
        if (text.Length > 0 && text[0] is '-' or '+')
            text = text[1..];
        int dot = text.IndexOf('.');
        ReadOnlySpan<char> whole = dot < 0 ? text : text[..dot];
        ReadOnlySpan<char> fraction = dot < 0 ? "0" : text[(dot + 1)..];
        return whole.Length > 0
            && fraction.Length > 0
            && !whole.ContainsAnyExceptInRange('0', '9')
            && !fraction.ContainsAnyExceptInRange('0', '9');
    }

    /// <inheritdoc/>
    public override string LastInsertedKey => "LAST_INSERT_ID()";

    /// <inheritdoc/>
    /// <exception cref="ArgumentException"><paramref name="collation"/> is not a bare collation name.</exception>
    public override string Collate(string collation) =>
        MySqlTypeNames.IsCollationName(collation)
            ? "COLLATE " + collation
            : throw new ArgumentException("A MySQL collation name has only letters, digits and underscores.", nameof(collation));

    /// <inheritdoc/>
    public override IReadOnlyList<SqlSetter> OrderSetters(UpdateExpression update, bool keyed)
    {
        ArgumentNullException.ThrowIfNull(update);
        return MySqlSetterOrder.Order(update, keyed);
    }

    /// <inheritdoc/>
    // A multi-table UPDATE names the target's column with its alias, so that no column of the derived table matches it.
    protected override string SetColumn(string alias, string column, bool keyed) =>
        keyed ? alias + "." + Quote(column) : Quote(column);

    private static readonly int[] NeedleFirst = [1, 0];

    private static readonly int[] AffixTwice = [0, 1, 1];

    /// <inheritdoc/>
    // Contains gets [needle, text], StartsWith and EndsWith [text, affix, affix] (StringFunctionOccurrences).
    protected override string StringFunction(SqlStringOperation operation, IReadOnlyList<string> arguments) =>
        operation switch
        {
            SqlStringOperation.Contains => "LOCATE(" + arguments[0] + ", " + arguments[1] + ") > 0",
            SqlStringOperation.StartsWith => "LEFT(" + arguments[0] + ", CHAR_LENGTH(" + arguments[1] + ")) = " + arguments[2],
            SqlStringOperation.EndsWith => "RIGHT(" + arguments[0] + ", CHAR_LENGTH(" + arguments[1] + ")) = " + arguments[2],
            SqlStringOperation.Length => "CHAR_LENGTH(" + arguments[0] + ")",
            SqlStringOperation.Lower => "LOWER(" + arguments[0] + ")",
            SqlStringOperation.Upper => "UPPER(" + arguments[0] + ")",
            _ => "REGEXP_REPLACE(" + arguments[0] + ", " + arguments[1] + ", '')",
        };

    /// <inheritdoc/>
    // `?` placeholders bind in text order: LOCATE writes the needle first, and LEFT and RIGHT write the affix twice.
    protected override IReadOnlyList<int>? StringFunctionOccurrences(SqlStringOperation operation) =>
        operation switch
        {
            SqlStringOperation.Contains => NeedleFirst,
            SqlStringOperation.StartsWith or SqlStringOperation.EndsWith => AffixTwice,
            _ => null,
        };

    /// <inheritdoc/>
    protected override bool StringFunctionCompares(SqlStringOperation operation) =>
        operation is SqlStringOperation.Contains or SqlStringOperation.StartsWith or SqlStringOperation.EndsWith;

    /// <inheritdoc/>
    // The escape is written as CHAR(92) so that it is a backslash whether or not sql_mode holds NO_BACKSLASH_ESCAPES.
    protected override string Like(string match, string pattern) => match + " LIKE " + pattern + " ESCAPE CHAR(92 USING utf8mb4)";

    /// <inheritdoc/>
    protected override string Any(string item, string array) => item + " IN (" + array + ")";

    /// <inheritdoc/>
    // DAYOFWEEK counts Sunday as 1, C#'s DayOfWeek as 0; SECOND drops the fraction, as C#'s Second does.
    protected override string DatePart(SqlDateField field, string operand) =>
        field switch
        {
            SqlDateField.Year => "YEAR(" + operand + ")",
            SqlDateField.Month => "MONTH(" + operand + ")",
            SqlDateField.Day => "DAY(" + operand + ")",
            SqlDateField.DayOfYear => "DAYOFYEAR(" + operand + ")",
            SqlDateField.DayOfWeek => "(DAYOFWEEK(" + operand + ") - 1)",
            SqlDateField.Hour => "HOUR(" + operand + ")",
            SqlDateField.Minute => "MINUTE(" + operand + ")",
            _ => "SECOND(" + operand + ")",
        };

    /// <inheritdoc/>
    // A datetime(6) value is UTC already (owner decision 6), so utc changes nothing.
    protected override string DateTruncate(string operand, bool utc, string storeType) =>
        "CAST(DATE(" + operand + ") AS DATETIME(6))";

    /// <inheritdoc/>
    protected override string AtUtc(string operand) => operand;

    /// <inheritdoc/>
    protected override string SetOperator(SqlSetKind kind) =>
        kind switch
        {
            SqlSetKind.Union => "UNION",
            SqlSetKind.UnionAll => "UNION ALL",
            SqlSetKind.Intersect => "INTERSECT",
            _ => "EXCEPT",
        };

    /// <inheritdoc/>
    protected override string SetOperand(string select) => "(" + select + ")";

    /// <inheritdoc/>
    protected override bool KeyedSourceBeforeSet => true;

    /// <inheritdoc/>
    protected override string KeyedUpdate(
        string target,
        string targetAlias,
        string set,
        string source,
        string alias,
        string keys
    ) => "UPDATE " + target + " INNER JOIN (" + source + ") AS " + alias + " ON " + keys + " SET " + set;

    /// <inheritdoc/>
    // A multi-table DELETE names the table it deletes from by its alias.
    protected override string KeyedDelete(string target, string targetAlias, string source, string alias, string keys) =>
        "DELETE " + targetAlias + " FROM " + target + " INNER JOIN (" + source + ") AS " + alias + " ON " + keys;

    /// <inheritdoc/>
    public override bool SupportsSavepoints => true;

    /// <inheritdoc/>
    public override bool SavepointReplacesItsName => true;

    /// <inheritdoc/>
    public override bool SupportsArrayParameters => false;

    /// <inheritdoc/>
    public override bool FoldsUnquotedAliases => false;

    /// <inheritdoc/>
    public override string CreateSavepoint(string identifier) => "SAVEPOINT " + identifier;

    /// <inheritdoc/>
    public override string RollbackToSavepoint(string identifier) => "ROLLBACK TO SAVEPOINT " + identifier;

    /// <inheritdoc/>
    public override string ReleaseSavepoint(string identifier) => "RELEASE SAVEPOINT " + identifier;
}
