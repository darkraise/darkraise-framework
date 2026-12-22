using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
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
    // A statement is atomic; only a procedure runs several, or commits by itself.
    public override bool RawTextMayCommitInParts(string sql) => ProcedureCall.Leads(sql, mySql: false);

    /// <inheritdoc/>
    public override string ProductName => "PostgreSQL";

    /// <inheritdoc/>
    public override string Quote(string identifier)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        return "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    /// <inheritdoc/>
    public override string Placeholder(int ordinal) => string.Create(CultureInfo.InvariantCulture, $"${ordinal}");

    /// <inheritdoc/>
    public override bool SupportsSavepoints => true;

    /// <inheritdoc/>
    public override string CreateSavepoint(string identifier) => "SAVEPOINT " + identifier;

    /// <inheritdoc/>
    public override string RollbackToSavepoint(string identifier) => "ROLLBACK TO SAVEPOINT " + identifier;

    /// <inheritdoc/>
    public override string ReleaseSavepoint(string identifier) => "RELEASE SAVEPOINT " + identifier;

    /// <inheritdoc/>
    public override bool SupportsChainedSaves => true;

    /// <inheritdoc/>
    // Each member is the data-modifying CTE "c<i>". An insert taking a referenced value selects its values from the members
    // it reads, so it inserts nothing when one of them inserted nothing; an update reads one through a scalar subquery. A
    // member without a RETURNING list returns 1, so that its count is its row count.
    public override GeneratedQuery GenerateChain(IReadOnlyList<ChainMember> members)
    {
        ArgumentNullException.ThrowIfNull(members);
        List<SqlParameter> placeholders = [];
        var text = new StringBuilder("WITH ");
        for (int m = 0; m < members.Count; m++)
        {
            text.Append(m == 0 ? "" : ",\n     ").Append(Quote(Member(m))).Append(" AS (");
            AppendMember(text, members, m, placeholders);
            text.Append(')');
        }

        text.Append("\nSELECT ");
        for (int m = 0; m < members.Count; m++)
        {
            string name = Quote(Member(m));
            text.Append(m == 0 ? "" : ",\n       ").Append("(SELECT count(*) FROM ").Append(name).Append(')');
            foreach (string column in members[m].ReadBackColumns)
                text.Append(", (SELECT ").Append(Quote(column)).Append(" FROM ").Append(name).Append(')');
        }

        return new GeneratedQuery(text.ToString(), placeholders);
    }

    private const string Values = " VALUES (";

    private static string Member(int index) => string.Create(CultureInfo.InvariantCulture, $"c{index}");

    private void AppendMember(StringBuilder text, IReadOnlyList<ChainMember> members, int index, List<SqlParameter> placeholders)
    {
        ChainMember member = members[index];
        foreach ((_, int source, int column) in member.References)
        {
            if (source < 0 || source >= index || column < 0 || column >= members[source].ReadBackColumns.Count)
                throw new ArgumentException(
                    $"Chain member {index} refers to a value no earlier member reads back.",
                    nameof(members)
                );
        }

        int[] sources = [.. member.References.Select(reference => reference.SourceMember).Distinct().Order()];
        string Replace(int parameter)
        {
            foreach ((int at, int source, int column) in member.References)
            {
                if (at != parameter)
                    continue;
                string name = Quote(members[source].ReadBackColumns[column]);
                if (member.IsInsert)
                    return sources.Length == 1 ? name : Quote(Member(source)) + "." + name;
                return "(SELECT " + name + " FROM " + Quote(Member(source)) + ")";
            }

            placeholders.Add(member.Parameters[parameter]);
            return Placeholder(placeholders.Count);
        }

        string statement = member.Statement;
        if (member.IsInsert && sources.Length > 0)
        {
            int values = Find(statement, Values);
            if (values < 0)
                throw new ArgumentException(
                    $"Chain member {index} takes a referenced value but has no VALUES list.",
                    nameof(members)
                );
            int close = Closing(statement, values + Values.Length - 1);
            AppendRewritten(text, statement, 0, values, Replace);
            text.Append(" SELECT ");
            AppendRewritten(text, statement, values + Values.Length, close, Replace);
            text.Append(" FROM ").AppendJoin(", ", sources.Select(source => Quote(Member(source))));
            AppendRewritten(text, statement, close + 1, statement.Length, Replace);
        }
        else
        {
            AppendRewritten(text, statement, 0, statement.Length, Replace);
        }

        if (member.ReadBackColumns.Count == 0)
            text.Append(" RETURNING 1");
    }

    // Copies statement[from..to), each placeholder $n outside a quoted identifier replaced by replace(n - 1).
    private static void AppendRewritten(StringBuilder text, string statement, int from, int to, Func<int, string> replace)
    {
        int i = from;
        while (i < to)
        {
            char c = statement[i];
            if (c == '"')
            {
                int end = Math.Min(EndOfQuoted(statement, i), to);
                text.Append(statement, i, end - i);
                i = end;
            }
            else if (c == '$' && i + 1 < to && char.IsAsciiDigit(statement[i + 1]))
            {
                int end = i + 1;
                while (end < to && char.IsAsciiDigit(statement[end]))
                    end++;
                text.Append(replace(int.Parse(statement.AsSpan(i + 1, end - i - 1), CultureInfo.InvariantCulture) - 1));
                i = end;
            }
            else
            {
                text.Append(c);
                i++;
            }
        }
    }

    // The position of `token` outside quoted identifiers, or -1.
    private static int Find(string statement, string token)
    {
        for (int i = 0; i < statement.Length; i++)
        {
            if (statement[i] == '"')
                i = EndOfQuoted(statement, i) - 1;
            else if (statement.AsSpan(i).StartsWith(token, StringComparison.Ordinal))
                return i;
        }
        return -1;
    }

    // The position of the parenthesis closing the one at `open`, outside quoted identifiers.
    private static int Closing(string statement, int open)
    {
        int depth = 0;
        for (int i = open; i < statement.Length; i++)
        {
            switch (statement[i])
            {
                case '"':
                    i = EndOfQuoted(statement, i) - 1;
                    break;
                case '(':
                    depth++;
                    break;
                case ')':
                    if (--depth == 0)
                        return i;
                    break;
            }
        }
        throw new ArgumentException("A chain member's VALUES list is not closed.", nameof(statement));
    }

    // The position after the quoted identifier starting at `start`, a doubled quote being part of it.
    private static int EndOfQuoted(string statement, int start)
    {
        int i = start + 1;
        while (i < statement.Length)
        {
            if (statement[i] != '"')
                i++;
            else if (i + 1 < statement.Length && statement[i + 1] == '"')
                i += 2;
            else
                return i + 1;
        }
        return statement.Length;
    }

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

        string through = PostgresTypeNames.Through(type) is { } via ? "::" + via : "";
        // An unsized character is character(1), and a cast to it truncates; bpchar is the same type with no length.
        return through + "::" + (type == "character" ? "bpchar" : type);
    }

    /// <inheritdoc/>
    public override DateTimeKind DateTimeKindOf(string storeType) =>
        PostgresTypeNames.Normalize(storeType) == "timestamp with time zone" ? DateTimeKind.Utc : DateTimeKind.Unspecified;

    /// <inheritdoc/>
    public override string SelectColumn(SqlColumn column)
    {
        string name = Quote(column.Name);
        string type = PostgresTypeNames.Normalize(column.StoreType);
        if (PostgresTypeNames.Reads(column.Kind, type))
        {
            return name;
        }

        // The server names a cast column after the column, so the two-step cast needs no alias.
        if (PostgresTypeNames.Through(type) is { } through)
        {
            return name + "::" + through + "::" + ReadType(column.Kind);
        }

        return name + "::" + ReadType(column.Kind) + " AS " + name;
    }

    /// <inheritdoc/>
    protected override string? CastThrough(string storeType) => PostgresTypeNames.Through(PostgresTypeNames.Normalize(storeType));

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
    // EXTRACT returns numeric; the second is truncated first, as C#'s Second drops the fraction.
    protected override string DatePart(SqlDateField field, string operand) =>
        field switch
        {
            SqlDateField.Second => "EXTRACT(SECOND FROM date_trunc('second', " + operand + "))::integer",
            _ => "EXTRACT("
                + field switch
                {
                    SqlDateField.Year => "YEAR",
                    SqlDateField.Month => "MONTH",
                    SqlDateField.Day => "DAY",
                    SqlDateField.DayOfYear => "DOY",
                    SqlDateField.DayOfWeek => "DOW",
                    SqlDateField.Hour => "HOUR",
                    _ => "MINUTE",
                }
                + " FROM "
                + operand
                + ")::integer",
        };

    /// <inheritdoc/>
    protected override string DateTruncate(string operand, bool utc, string storeType) =>
        "date_trunc('day', " + operand + (utc ? ", 'UTC')" : ")");

    /// <inheritdoc/>
    protected override string AtUtc(string operand) => operand + " AT TIME ZONE 'UTC'";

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
    protected override string KeyedUpdate(
        string target,
        string targetAlias,
        string set,
        string source,
        string alias,
        string keys
    ) => "UPDATE " + target + " SET " + set + " FROM (" + source + ") AS " + alias + " WHERE " + keys;

    /// <inheritdoc/>
    protected override string KeyedDelete(string target, string targetAlias, string source, string alias, string keys) =>
        "DELETE FROM " + target + " USING (" + source + ") AS " + alias + " WHERE " + keys;

    /// <inheritdoc/>
    protected override string Paging(string? limit, string? offset) =>
        (limit is null ? "" : " LIMIT " + limit) + (offset is null ? "" : " OFFSET " + offset);

    /// <inheritdoc/>
    public override SqlPlaceholderMode PlaceholderMode => SqlPlaceholderMode.Numbered;

    /// <inheritdoc/>
    public override string NullSafeEquals(string left, string right) => left + " IS NOT DISTINCT FROM " + right;

    /// <inheritdoc/>
    public override string Concat(IReadOnlyList<string> operands) => string.Join(" || ", operands);

    /// <inheritdoc/>
    public override string NullOrdering(bool descending, bool nullable) =>
        !nullable ? ""
        : descending ? " NULLS LAST"
        : " NULLS FIRST";

    /// <inheritdoc/>
    public override string Divide(string left, string right, bool integer) => left + " / " + right;

    /// <inheritdoc/>
    // PostgreSQL's operator precedence table: IN binds as LIKE does.
    public override int Precedence(SqlOperatorKind kind) =>
        kind switch
        {
            SqlOperatorKind.In => (int)SqlOperatorKind.Like,
            > SqlOperatorKind.In => (int)kind - 1,
            _ => (int)kind,
        };

    /// <inheritdoc/>
    public override bool NonAssociative(SqlOperatorKind kind) => false;

    /// <inheritdoc/>
    public override bool SupportsReturning => true;

    /// <inheritdoc/>
    public override string IdentityClause => "GENERATED BY DEFAULT AS IDENTITY";

    /// <inheritdoc/>
    public override string EmptyInsertValues => "DEFAULT VALUES";

    /// <inheritdoc/>
    public override string ColumnDefault(string storeType, string sql) => "DEFAULT " + sql;

    /// <inheritdoc/>
    public override string Collate(string collation) => "COLLATE " + Quote(collation);

    /// <inheritdoc/>
    public override IReadOnlyList<SqlSetter> OrderSetters(UpdateExpression update, bool keyed)
    {
        ArgumentNullException.ThrowIfNull(update);
        return update.Setters;
    }
}
