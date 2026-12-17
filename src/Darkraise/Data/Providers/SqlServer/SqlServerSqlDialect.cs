using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Providers.SqlServer;

/// <summary>SQL Server's text: bracketed identifiers, placeholders <c>@p0</c>, <c>@p1</c>, … and <c>bit</c> booleans.</summary>
[Experimental("DRDATA001")]
internal sealed class SqlServerSqlDialect : SqlDialect
{
    // A table variable's name is the batch's own, and no model name reaches a place where it could be read.
    private const string KeyTable = "@keys";

    // "The target table of the DML statement cannot have any enabled triggers if the statement contains an OUTPUT clause
    // without INTO clause."
    private const int OutputOnTriggers = 334;

    // The shared writer's type of a DateTimeOffset's own date, whose Kind is Unspecified in C#.
    private const string OwnDate = "timestamp without time zone";

    private SqlServerSqlDialect() { }

    public static SqlServerSqlDialect Instance { get; } = new();

    /// <inheritdoc/>
    public override string ProductName => "SQL Server";

    /// <inheritdoc/>
    public override string Quote(string identifier)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        return "[" + identifier.Replace("]", "]]", StringComparison.Ordinal) + "]";
    }

    // The name inside N'…', for the functions that take an object's name as text.
    private static string Literal(string text) => "N'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";

    /// <inheritdoc/>
    public override string Placeholder(int ordinal) => "@p" + (ordinal - 1).ToString(CultureInfo.InvariantCulture);

    /// <inheritdoc/>
    public override SqlPlaceholderMode PlaceholderMode => SqlPlaceholderMode.Numbered;

    /// <inheritdoc/>
    // sp_executesql takes 2,100 parameters, its own statement and declarations among them.
    public override int MaxPlaceholders => 2098;

    /// <inheritdoc/>
    // Uncast, a comparison is exact and a write meets the column's own length check.
    public override string ParameterCast(SqlColumn column) => "";

    /// <inheritdoc/>
    public override string SelectColumn(SqlColumn column) => ReadColumn(Quote(column.Name), column);

    /// <inheritdoc/>
    private protected override string OutputColumn(SqlColumn column) => ReadColumn("INSERTED." + Quote(column.Name), column);

    private string ReadColumn(string name, SqlColumn column) =>
        Reads(column.Kind, column.StoreType) ? name : Cast(name, ReadType(column.Kind)) + " AS " + Quote(column.Name);

    /// <inheritdoc/>
    /// <remarks>Owner decision 1: a <c>datetime2</c> column holds UTC; any other store type is Unspecified.</remarks>
    public override DateTimeKind DateTimeKindOf(string storeType) =>
        storeType != OwnDate && SqlServerTypeNames.Normalize(storeType) == "datetime2"
            ? DateTimeKind.Utc
            : DateTimeKind.Unspecified;

    /// <inheritdoc/>
    public override bool Reads(ScalarKind kind, string storeType) =>
        SqlServerTypeNames.Reads(kind, SqlServerTypeNames.Normalize(storeType));

    /// <inheritdoc/>
    public override string WrittenType(ScalarKind kind) => SqlServerTypeNames.Written(kind);

    /// <inheritdoc/>
    protected override bool IsWrittenType(ScalarKind kind, string storeType) =>
        SqlServerTypeNames.Normalize(storeType) == SqlServerTypeNames.Normalize(SqlServerTypeNames.Written(kind));

    /// <inheritdoc/>
    // Reached for a decimal only from a column of another family, such as a float.
    protected override string ReadType(ScalarKind kind) =>
        kind == ScalarKind.Decimal ? "decimal(38,18)" : SqlServerTypeNames.Written(kind);

    /// <inheritdoc/>
    // money times money keeps four decimals; as decimal(19,4), which holds every money, the product keeps eight.
    protected override string? CastThrough(string storeType) =>
        SqlServerTypeNames.Normalize(storeType) is "money" or "smallmoney" ? "decimal(19,4)" : null;

    /// <inheritdoc/>
    // The server computes in the column's type: int / int drops the fraction, and AVG over money keeps four decimals.
    private protected override string? ComputedAs(ScalarKind kind, string storeType) =>
        kind != ScalarKind.Decimal
            ? null
            : SqlServerTypeNames.Normalize(storeType) switch
            {
                "tinyint" => "decimal(3,0)",
                "smallint" => "decimal(5,0)",
                "int" => "decimal(10,0)",
                "bigint" => "decimal(19,0)",
                "real" or "float" => "decimal(38,18)",
                "money" or "smallmoney" => "decimal(19,4)",
                _ => null,
            };

    /// <inheritdoc/>
    // A decimal kept as money beside one computed, or as int beside a parameter, gives a decimal: named after one branch
    // alone, a later cast to that branch's type would round the other's values. A parameter has its value's own precision.
    public override (SqlExpression First, SqlExpression Second, string StoreType) Branches(
        SqlExpression first,
        SqlExpression second,
        string storeType
    )
    {
        if (IsOwnDate(first) != IsOwnDate(second))
            return WithOwnDate(first, second);
        if (first.Kind != ScalarKind.Decimal || second.Kind != ScalarKind.Decimal || TypeOf(first) == TypeOf(second))
            return (first, second, storeType);
        return (Exact(first), Exact(second), SqlServerTypeNames.ComputedDecimal);

        static string TypeOf(SqlExpression branch) =>
            branch is SqlParameter ? SqlServerTypeNames.ComputedDecimal : SqlServerTypeNames.Normalize(branch.StoreType);

        SqlExpression Exact(SqlExpression branch) =>
            ComputedAs(ScalarKind.Decimal, TypeOf(branch)) is { } type ? new SqlCast(branch, type, ScalarKind.Decimal) : branch;
    }

    private static bool IsOwnDate(SqlExpression branch) => branch.StoreType == OwnDate;

    // Named after the date, the result would be read as a date, which cuts the other branch's time of day. A null and a
    // date column have none, and a datetime keeps the result's Kind Unspecified, as both branches' is.
    private static (SqlExpression First, SqlExpression Second, string StoreType) WithOwnDate(
        SqlExpression first,
        SqlExpression second
    )
    {
        SqlExpression other = IsOwnDate(first) ? second : first;
        string? type =
            other is SqlParameter { MayBeNull: true } ? null
            : LegacyDateTime(other.StoreType) is not null ? "datetime"
            : SqlServerTypeNames.Normalize(other.StoreType) == "date" ? null
            : SqlServerTypeNames.Written(ScalarKind.DateTime);
        return type is null ? (first, second, OwnDate) : (Cast(first), Cast(second), type);

        SqlExpression Cast(SqlExpression branch) => IsOwnDate(branch) ? new SqlCast(branch, type, ScalarKind.DateTime) : branch;
    }

    /// <inheritdoc/>
    // A value of any Kind beside a DateTimeOffset's own date: the result is a datetime2 either way.
    public override string? ValueBeside(string storeType) =>
        storeType == OwnDate ? SqlServerTypeNames.Written(ScalarKind.DateTime) : null;

    /// <inheritdoc/>
    // The driver reads every datetime2 as UTC and a date as Unspecified, the Kind of a DateTimeOffset's own date.
    private protected override string? ReadThrough(string storeType) => storeType == OwnDate ? "date" : null;

    /// <inheritdoc/>
    // COALESCE is a CASE that runs its subquery twice, and the second run can find the row gone.
    private protected override string SubqueryDefault => "ISNULL";

    /// <inheritdoc/>
    protected override string Cast(string operand, string targetType) => "CAST(" + operand + " AS " + targetType + ")";

    /// <inheritdoc/>
    private protected override bool CastIsCall => true;

    /// <inheritdoc/>
    // Only an integer is cast to the computed decimal: any other operand of it is one already, with its own precision.
    private protected override bool NeedsCast(ScalarKind from, string targetType) =>
        targetType != SqlServerTypeNames.ComputedDecimal || IntegerDecimal(from) is not null;

    /// <inheritdoc/>
    private protected override string CastFrom(ScalarKind from, string operand, string targetType) =>
        Cast(operand, targetType == SqlServerTypeNames.ComputedDecimal ? IntegerDecimal(from) ?? targetType : targetType);

    // The narrowest decimal that holds every value of the integer kind, so the arithmetic over it keeps its decimals.
    private static string? IntegerDecimal(ScalarKind kind) =>
        kind switch
        {
            ScalarKind.Int16 => "decimal(5,0)",
            ScalarKind.Int32 => "decimal(10,0)",
            ScalarKind.Int64 => "decimal(19,0)",
            _ => null,
        };

    /// <inheritdoc/>
    private protected override bool SeparatesPredicates => true;

    /// <inheritdoc/>
    private protected override string BooleanValue(bool value) => value ? "CAST(1 AS bit)" : "CAST(0 AS bit)";

    /// <inheritdoc/>
    private protected override string ConstantCondition(bool value) => value ? "1 = 1" : "1 = 0";

    /// <inheritdoc/>
    private protected override string PredicateValue(string condition, bool mayBeNull) =>
        mayBeNull
            ? "CAST(CASE WHEN " + condition + " THEN 1 WHEN NOT (" + condition + ") THEN 0 END AS bit)"
            : "CAST(CASE WHEN " + condition + " THEN 1 ELSE 0 END AS bit)";

    /// <inheritdoc/>
    public override string NullSafeEquals(string left, string right) => left + " IS NOT DISTINCT FROM " + right;

    /// <inheritdoc/>
    public override bool NullSafeEqualityInQueries => true;

    /// <inheritdoc/>
    private protected override bool WritesParameterEquality => true;

    /// <inheritdoc/>
    /// <remarks>
    /// A datetime or smalldatetime column never equals the datetime2 value read from it, so the parameter takes the
    /// column's type. A varchar column whose collation is known is compared with the parameter in the collation's code
    /// page, which can use the column's index under every collation, and with the parameter itself, because the cast
    /// turns a character the code page lacks into another one.
    /// </remarks>
    private protected override SqlText? ParameterEquality(SqlColumn column, string text, string placeholder, SqlEquality equality)
    {
        if (LegacyDateTime(column.StoreType) is { } legacy)
            return new SqlText(Compared(text, Cast(placeholder, legacy), equality), SqlOperatorKind.Comparison);
        if (equality == SqlEquality.NotEqual || !IsCollatedAnsi(column))
            return null;
        return new SqlText(
            Compared(text, InCollation(placeholder, column.Collation!), equality)
                + " AND "
                + Compared(text, placeholder, equality),
            SqlOperatorKind.And
        );
    }

    private string Compared(string left, string right, SqlEquality equality) =>
        equality switch
        {
            SqlEquality.Equal => left + " = " + right,
            SqlEquality.NotEqual => left + " <> " + right,
            _ => NullSafeEquals(left, right),
        };

    private static string? LegacyDateTime(string storeType) =>
        SqlServerTypeNames.Normalize(storeType) switch
        {
            "datetime" => "datetime",
            "smalldatetime" => "smalldatetime",
            _ => null,
        };

    // Not varchar(max): it has no index to seek, and the cast would cut the parameter to 8,000 bytes.
    private static bool IsCollatedAnsi(SqlColumn column) =>
        column.Collation is not null
        && SqlServerTypeNames.Normalize(column.StoreType) is "varchar" or "char"
        && !SqlServerTypeNames.IsMax(column.StoreType);

    private static string InCollation(string placeholder, string collation) =>
        "CAST(" + placeholder + " " + CollateClause(collation) + " AS varchar(8000))";

    /// <inheritdoc/>
    private protected override bool ExpandsLists => true;

    /// <inheritdoc/>
    private protected override string AnyOf(SqlColumn column, string item, IReadOnlyList<string> placeholders)
    {
        if (LegacyDateTime(column.StoreType) is { } legacy)
            return Any(item, string.Join(", ", placeholders.Select(placeholder => Cast(placeholder, legacy))));
        string exact = Any(item, string.Join(", ", placeholders));
        if (!IsCollatedAnsi(column))
            return exact;
        string seek = Any(item, string.Join(", ", placeholders.Select(p => InCollation(p, column.Collation!))));
        return "(" + seek + " AND " + exact + ")";
    }

    /// <inheritdoc/>
    protected override string Any(string item, string array) => item + " IN (" + array + ")";

    /// <inheritdoc/>
    public override PackedList PackList() => new SqlServerJsonList();

    /// <inheritdoc/>
    private protected override string AnyOfPacked(SqlColumn column, string item, string placeholder, ScalarKind kind, int groups)
    {
        string? legacy = LegacyDateTime(column.StoreType);
        string exact = OneOf(value => legacy is null ? value : Cast(value, legacy));
        return IsCollatedAnsi(column)
            ? "(" + OneOf(value => InCollation(value, column.Collation!)) + " AND " + exact + ")"
            : exact;

        string OneOf(Func<string, string> read)
        {
            string[] tests =
            [
                .. SqlServerJsonList
                    .Reads(kind, groups)
                    .Select(group =>
                        Any(
                            item,
                            $"SELECT {read("[v]")} FROM OPENJSON({placeholder}, '{group.Path}') WITH ([v] {group.Type} '$')"
                        )
                    ),
            ];
            return tests.Length == 1 ? tests[0] : "(" + string.Join(" OR ", tests) + ")";
        }
    }

    /// <inheritdoc/>
    private protected override bool PagesWithTop => true;

    /// <inheritdoc/>
    // FETCH refuses 0 rows; the writer's filter then keeps no row.
    protected override string Paging(string? limit, string? offset)
    {
        if (offset is null)
            return limit is null ? "" : throw new InvalidOperationException("A limit without an offset is written as TOP.");
        string skip = " OFFSET " + offset + " ROWS";
        if (limit is null)
            return skip;
        string rows = char.IsAsciiDigit(limit[0]) ? limit : "CASE WHEN " + limit + " > 0 THEN " + limit + " ELSE 1 END";
        return skip + " FETCH NEXT " + rows + " ROWS ONLY";
    }

    /// <inheritdoc/>
    private protected override bool NamesDerivedColumns => true;

    /// <inheritdoc/>
    public override bool GroupsPlainColumnsOnly => true;

    /// <inheritdoc/>
    private protected override string CountFunction => "COUNT_BIG";

    /// <inheritdoc/>
    public override bool EqualityIgnoresTrailingSpaces => true;

    /// <inheritdoc/>
    public override string LikeWildcards => "%_[";

    /// <inheritdoc/>
    protected override string Like(string match, string pattern) => match + " LIKE " + pattern + @" ESCAPE N'\'";

    /// <inheritdoc/>
    private protected override bool FlattensConcat => true;

    /// <inheritdoc/>
    // + of two nvarchar(4000) values is cut at 4,000 characters without an error; the first operand's type carries on.
    public override string Concat(IReadOnlyList<string> operands)
    {
        ArgumentNullException.ThrowIfNull(operands);
        return WideText(operands[0]) + string.Concat(operands.Skip(1).Select(operand => " + " + operand));
    }

    private static string WideText(string operand) => "CAST(" + operand + " AS nvarchar(max))";

    /// <inheritdoc/>
    /// <remarks>
    /// <c>=</c>, <c>LEN</c> and <c>LEFT(…) = …</c> ignore trailing spaces and <c>CHARINDEX</c> does not, so every test is a
    /// <c>CHARINDEX</c>, which answers 0 for an empty text where C# finds it.
    /// </remarks>
    protected override string StringFunction(SqlStringOperation operation, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        string text = arguments[0];
        return operation switch
        {
            SqlStringOperation.Contains => $"CHARINDEX({arguments[1]}, {text}) > {IfEmpty(arguments[1], "-1", "0")}",
            SqlStringOperation.StartsWith => $"CHARINDEX({arguments[1]}, {text}) = {IfEmpty(arguments[1], "0", "1")}",
            SqlStringOperation.EndsWith =>
                $"CHARINDEX({arguments[1]}, {text}, {Characters(text)} - {Characters(arguments[1])} + 1) > "
                    + IfEmpty(arguments[1], "-1", "0"),
            SqlStringOperation.Length => "CAST(DATALENGTH(" + WideText(text) + ") / 2 AS int)",
            SqlStringOperation.Lower => "LOWER(" + text + ")",
            SqlStringOperation.Upper => "UPPER(" + text + ")",
            _ => "TRIM(" + arguments[1] + " FROM " + text + ")",
        };
    }

    private static string IfEmpty(string text, string empty, string other) =>
        "CASE DATALENGTH(" + text + ") WHEN 0 THEN " + empty + " ELSE " + other + " END";

    // The text's length in the characters CHARINDEX counts, which the collation decides, trailing spaces included.
    private static string Characters(string text) => "LEN(" + WideText(text) + " + N'.')";

    /// <inheritdoc/>
    protected override bool StringFunctionCompares(SqlStringOperation operation) =>
        operation is SqlStringOperation.Contains or SqlStringOperation.StartsWith or SqlStringOperation.EndsWith;

    /// <inheritdoc/>
    // DATEPART counts the week's days from the login's first day; adding it back makes Sunday 0, as C#'s DayOfWeek is.
    protected override string DatePart(SqlDateField field, string operand) =>
        field switch
        {
            SqlDateField.Year => "DATEPART(year, " + operand + ")",
            SqlDateField.Month => "DATEPART(month, " + operand + ")",
            SqlDateField.Day => "DATEPART(day, " + operand + ")",
            SqlDateField.DayOfYear => "DATEPART(dayofyear, " + operand + ")",
            SqlDateField.DayOfWeek => "((DATEPART(weekday, " + operand + ") + @@DATEFIRST - 1) % 7)",
            SqlDateField.Hour => "DATEPART(hour, " + operand + ")",
            SqlDateField.Minute => "DATEPART(minute, " + operand + ")",
            _ => "DATEPART(second, " + operand + ")",
        };

    /// <inheritdoc/>
    // Cast back to the column's own type, so the driver reads its Kind and a comparison keeps its rules.
    protected override string DateTruncate(string operand, bool utc, string storeType) =>
        Cast(Cast(operand, "date"), LegacyDateTime(storeType) ?? "datetime2(7)");

    /// <inheritdoc/>
    // datetime2 is UTC already (owner decision 1), and a datetimeoffset keeps its own clock, as C# reads it.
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
    private protected override string DirectUpdate(string target, string targetAlias, string set, string where) =>
        "UPDATE " + targetAlias + " SET " + set + " FROM " + target + where;

    /// <inheritdoc/>
    private protected override string DirectDelete(string target, string targetAlias, string where) =>
        "DELETE " + targetAlias + " FROM " + target + where;

    /// <inheritdoc/>
    protected override string KeyedUpdate(
        string target,
        string targetAlias,
        string set,
        string source,
        string alias,
        string keys
    ) => "UPDATE " + targetAlias + " SET " + set + " FROM " + target + " INNER JOIN (" + source + ") AS " + alias + " ON " + keys;

    /// <inheritdoc/>
    protected override string KeyedDelete(string target, string targetAlias, string source, string alias, string keys) =>
        "DELETE " + targetAlias + " FROM " + target + " INNER JOIN (" + source + ") AS " + alias + " ON " + keys;

    /// <inheritdoc/>
    // Every SET item reads the row as it was before the statement, as C# reads the setters.
    public override IReadOnlyList<SqlSetter> OrderSetters(UpdateExpression update, bool keyed)
    {
        ArgumentNullException.ThrowIfNull(update);
        return update.Setters;
    }

    /// <inheritdoc/>
    // SQL Server already orders NULL first ascending and last descending.
    public override string NullOrdering(bool descending, bool nullable) => "";

    /// <inheritdoc/>
    public override string Divide(string left, string right, bool integer) => left + " / " + right;

    /// <inheritdoc/>
    // T-SQL's operator precedence: the predicates share one level, concatenation is an addition, and a sign binds as an
    // addition does, less tightly than a product.
    public override int Precedence(SqlOperatorKind kind) =>
        kind switch
        {
            SqlOperatorKind.Is or SqlOperatorKind.Like or SqlOperatorKind.In => (int)SqlOperatorKind.Comparison,
            SqlOperatorKind.Other or SqlOperatorKind.Unary => (int)SqlOperatorKind.Additive,
            _ => (int)kind,
        };

    /// <inheritdoc/>
    public override bool NonAssociative(SqlOperatorKind kind) =>
        kind is SqlOperatorKind.Comparison or SqlOperatorKind.Is or SqlOperatorKind.Like or SqlOperatorKind.In;

    /// <inheritdoc/>
    public override bool SupportsReturning => true;

    /// <inheritdoc/>
    private protected override bool ReturnsBeforeRows => true;

    /// <inheritdoc/>
    public override string? RowCountStatement => "SELECT ROWCOUNT_BIG()";

    /// <inheritdoc/>
    // The setting ends with the parameterized statement it is sent in, also after an error. The server refuses it for a
    // table without an identity (8106), which a model may well map with a key it numbers by convention.
    private protected override string ExplicitIdentity(SqlTable table, string column) =>
        $"IF COLUMNPROPERTY(OBJECT_ID({Literal(Table(table))}), {Literal(column)}, 'IsIdentity') = 1 "
        + $"SET IDENTITY_INSERT {Table(table)} ON; ";

    /// <inheritdoc/>
    public override bool ReadsPastTriggers(bool hasTriggers, int returned) => hasTriggers && returned > 0;

    /// <inheritdoc/>
    public override string? RefusedSaveHint(int number) =>
        number == OutputOnTriggers
            ? "The table has a trigger the model does not declare, so the values the save reads back cannot be returned: "
                + "declare it with ToTable(t => t.HasTrigger(\"name\"))."
            : null;

    /// <inheritdoc/>
    /// <remarks>
    /// OUTPUT without INTO is refused on a table with triggers (error 334), and with it returns the values from before
    /// they ran: the insert collects the keys the server generated, and the values are read from the table afterwards.
    /// </remarks>
    private protected override string InsertPastTriggers(InsertStatement statement)
    {
        SqlColumn[] generated = [.. statement.Key.Where(key => statement.Returning.Contains(key))];
        string insert = InsertText(
            statement with
            {
                Returning = [],
            },
            generated.Length == 0
                ? ""
                : " OUTPUT " + string.Join(", ", generated.Select(key => "INSERTED." + Quote(key.Name))) + " INTO " + KeyTable
        );
        var text = new StringBuilder();
        if (generated.Length > 0)
        {
            text.Append("DECLARE ")
                .Append(KeyTable)
                .Append(" TABLE (")
                .AppendJoin(
                    ", ",
                    generated.Select(key =>
                        Quote(key.Name)
                        + " "
                        + key.StoreType
                        + (key.Collation is { } collation ? " " + CollateClause(collation) : "")
                    )
                )
                .Append("); ");
        }

        text.Append(insert).Append("; SELECT ").AppendJoin(", ", statement.Returning.Select(column => Written(column, "t")));
        text.Append(" FROM ").Append(Table(statement.Table)).Append(" AS [t]");
        if (generated.Length > 0)
            text.Append(" INNER JOIN ")
                .Append(KeyTable)
                .Append(" AS [k] ON ")
                .AppendJoin(" AND ", generated.Select(key => $"[t].{Quote(key.Name)} = [k].{Quote(key.Name)}"));
        List<string> conditions = generated.Length == 0 ? ["@@ROWCOUNT = 1"] : [];
        for (int i = 0; i < statement.Key.Count; i++)
        {
            SqlColumn key = statement.Key[i];
            if (generated.Contains(key))
                continue;
            int at = IndexOf(statement.Written, key);
            conditions.Add(KeyEquals(key, "[t]." + Quote(key.Name), at));
        }

        if (conditions.Count > 0)
            text.Append(" WHERE ").AppendJoin(" AND ", conditions);
        return text.ToString();
    }

    /// <inheritdoc/>
    private protected override string UpdatePastTriggers(UpdateStatement statement)
    {
        var text = new StringBuilder(UpdateText(statement with { Returning = [] }));
        text.Append("; SELECT ").AppendJoin(", ", statement.Returning.Select(column => Written(column, "t")));
        text.Append(" FROM ").Append(Table(statement.Table)).Append(" AS [t] WHERE @@ROWCOUNT = 1");
        for (int i = 0; i < statement.Key.Count; i++)
        {
            SqlColumn key = statement.Key[i];
            text.Append(" AND ").Append(KeyEquals(key, "[t]." + Quote(key.Name), statement.Set.Count + i));
        }

        return text.ToString();
    }

    private string Written(SqlColumn column, string alias) => ReadColumn(Quote(alias) + "." + Quote(column.Name), column);

    private string KeyEquals(SqlColumn key, string text, int parameter) =>
        ParameterEquality(key, text, Placeholder(parameter + 1), SqlEquality.Equal)?.Text
        ?? text + " = " + Placeholder(parameter + 1);

    private static int IndexOf(IReadOnlyList<SqlColumn> columns, SqlColumn column)
    {
        for (int i = 0; i < columns.Count; i++)
            if (columns[i] == column)
                return i;
        throw new ArgumentException($"The insert neither writes nor reads back its key column {column.Name}.", nameof(column));
    }

    /// <inheritdoc/>
    public override string IdentityClause => "IDENTITY(1,1)";

    /// <inheritdoc/>
    public override string EmptyInsertValues => "DEFAULT VALUES";

    /// <inheritdoc/>
    public override string ColumnDefault(string storeType, string sql) => "DEFAULT (" + sql + ")";

    /// <inheritdoc/>
    /// <exception cref="ArgumentException"><paramref name="collation"/> is not a bare collation name.</exception>
    public override string Collate(string collation) => CollateClause(collation);

    private static string CollateClause(string collation) =>
        SqlServerTypeNames.IsCollationName(collation)
            ? "COLLATE " + collation
            : throw new ArgumentException(
                "A SQL Server collation name has only letters, digits and underscores.",
                nameof(collation)
            );

    /// <inheritdoc/>
    public override bool SupportsSavepoints => true;

    /// <inheritdoc/>
    public override string CreateSavepoint(string identifier) => "SAVE TRANSACTION " + identifier;

    /// <inheritdoc/>
    // A rollback ends the savepoint, so the same command takes it again and it can be rolled back to repeatedly.
    public override string RollbackToSavepoint(string identifier) =>
        "ROLLBACK TRANSACTION " + identifier + "; SAVE TRANSACTION " + identifier;

    /// <inheritdoc/>
    public override string ReleaseSavepoint(string identifier) =>
        throw new NotSupportedException("SQL Server releases no savepoint.");

    /// <inheritdoc/>
    public override bool ReleasesSavepoints => false;

    /// <inheritdoc/>
    public override bool NumbersUserSavepoints => true;

    /// <inheritdoc/>
    // CREATE VIEW, CREATE PROCEDURE and their kind must be the first statement of their batch.
    public override bool SavepointLeadsScript => false;

    /// <inheritdoc/>
    public override bool RawTextRunsInDriverTransaction => true;

    /// <inheritdoc/>
    // NOCOUNT hides the counts by which the driver would know that a statement of the text had committed.
    public override bool RawTextMayCommitInParts(string sql) => true;

    /// <inheritdoc/>
    public override bool SupportsArrayParameters => false;

    /// <inheritdoc/>
    public override bool FoldsUnquotedAliases => false;

    /// <inheritdoc/>
    // As EF Core creates one: readers then see the last committed rows instead of waiting for writers. The setting needs the
    // database to itself. After an error the text runs on, and the database of that name may be another caller's.
    private protected override string CreateDatabase(string database)
    {
        string name = Quote(database);
        return $"CREATE DATABASE {name}; IF @@ERROR = 0 ALTER DATABASE {name} SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE";
    }

    /// <inheritdoc/>
    // CREATE SCHEMA must be the first statement of its batch, so it is run as one of its own.
    private protected override string CreateSchema(string schema) =>
        "IF SCHEMA_ID(" + Literal(schema) + ") IS NULL EXEC(" + Literal("CREATE SCHEMA " + Quote(schema)) + ")";

    /// <inheritdoc/>
    // A unique index admits one NULL; the other databases admit any number.
    private protected override string IndexFilter(CreateIndexOperation index)
    {
        ArgumentNullException.ThrowIfNull(index);
        return index.Unique && index.NullableColumns.Count > 0
            ? " WHERE " + string.Join(" AND ", index.NullableColumns.Select(column => Quote(column) + " IS NOT NULL"))
            : "";
    }

    /// <inheritdoc/>
    // SQL Server has no RESTRICT: its default, NO ACTION, refuses the delete as well.
    private protected override string OnDelete(ReferentialAction action) =>
        action == ReferentialAction.Restrict ? "" : base.OnDelete(action);

    /// <inheritdoc/>
    // DROP TABLE refuses a table another still references, so the model's foreign keys go first.
    private protected override string DropTables(DropTableOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var text = new StringBuilder();
        foreach (SqlForeignKey key in operation.ForeignKeys)
        {
            string table = Table(key.Dependent);
            text.Append("IF OBJECT_ID(").Append(Literal(table)).Append(", N'U') IS NOT NULL ALTER TABLE ").Append(table);
            text.Append(" DROP CONSTRAINT IF EXISTS ").Append(Quote(key.Name)).Append("; ");
        }

        return text.Append(base.DropTables(operation)).ToString();
    }
}
