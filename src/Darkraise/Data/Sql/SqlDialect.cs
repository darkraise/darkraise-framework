using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Sql;

/// <summary>Turns statement descriptions into a database's SQL text.</summary>
[Experimental("DRDATA001")]
internal abstract class SqlDialect
{
    /// <summary>The identifier quoted, an embedded quote doubled.</summary>
    public abstract string Quote(string identifier);

    /// <summary>The table's quoted name, schema-qualified when it has a schema.</summary>
    public string Table(SqlTable table) =>
        table.Schema is null ? Quote(table.Name) : Quote(table.Schema) + "." + Quote(table.Name);

    /// <summary>The placeholder of the parameter at <paramref name="ordinal"/>, counted from 1.</summary>
    public abstract string Placeholder(int ordinal);

    /// <summary>The cast written after a parameter of <paramref name="column"/>: empty, or one to the column's type.</summary>
    public abstract string ParameterCast(SqlColumn column);

    /// <summary>The column as a select list or returning list names it, cast when its kind cannot read its store type.</summary>
    public abstract string SelectColumn(SqlColumn column);

    /// <summary>The <see cref="DateTimeKind"/> a <see cref="DateTime"/> written to a column of <paramref name="storeType"/> must have.</summary>
    public abstract DateTimeKind DateTimeKindOf(string storeType);

    /// <summary>Whether the driver's getter for <paramref name="kind"/> reads a value of <paramref name="storeType"/> uncast.</summary>
    public abstract bool Reads(ScalarKind kind, string storeType);

    /// <summary>The type the driver writes a parameter of <paramref name="kind"/> as.</summary>
    public abstract string WrittenType(ScalarKind kind);

    /// <summary>A string method's text over its arguments' text.</summary>
    protected abstract string StringFunction(SqlStringOperation operation, IReadOnlyList<string> arguments);

    /// <summary>Whether <see cref="StringFunction"/> writes <paramref name="operation"/> as a comparison.</summary>
    protected abstract bool StringFunctionCompares(SqlStringOperation operation);

    /// <summary>The text of <c>match LIKE pattern</c>.</summary>
    protected abstract string Like(string match, string pattern);

    /// <summary>The text of whether the array holds the item.</summary>
    protected abstract string Any(string item, string array);

    /// <summary>The text of a cast of <paramref name="operand"/>, already parenthesised as needed, to <paramref name="targetType"/>.</summary>
    protected abstract string Cast(string operand, string targetType);

    /// <summary>The paging clause, with its leading space: empty when neither is set.</summary>
    protected abstract string Paging(string? limit, string? offset);

    /// <summary>The text of a select and its placeholders, numbered by first appearance.</summary>
    /// <remarks>Two parameter nodes share a placeholder exactly when their key and store type are equal.</remarks>
    public GeneratedQuery Generate(SelectExpression select)
    {
        ArgumentNullException.ThrowIfNull(select);
        var writer = new SelectWriter(this);
        string sql = writer.Select(select);
        return new GeneratedQuery(sql, writer.Placeholders);
    }

    /// <summary>The text of an insert: <c>DEFAULT VALUES</c> when no column is written.</summary>
    public string Generate(InsertStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var text = new StringBuilder("INSERT INTO ").Append(Table(statement.Table));
        if (statement.Written.Count == 0)
        {
            text.Append(" DEFAULT VALUES");
        }
        else
        {
            text.Append(" (");
            for (int i = 0; i < statement.Written.Count; i++)
                text.Append(i == 0 ? "" : ", ").Append(Quote(statement.Written[i].Name));
            text.Append(") VALUES (");
            for (int i = 0; i < statement.Written.Count; i++)
                text.Append(i == 0 ? "" : ", ").Append(Parameter(statement.Written[i], i + 1));
            text.Append(')');
        }

        return AppendReturning(text, statement.Returning).ToString();
    }

    /// <summary>The text of an update; the set columns' parameters come first, then the key's.</summary>
    public string Generate(UpdateStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var text = new StringBuilder("UPDATE ").Append(Table(statement.Table)).Append(" SET ");
        for (int i = 0; i < statement.Set.Count; i++)
        {
            text.Append(i == 0 ? "" : ", ")
                .Append(Quote(statement.Set[i].Name))
                .Append(" = ")
                .Append(Parameter(statement.Set[i], i + 1));
        }

        AppendWhere(text, statement.Key, statement.Set.Count);
        return AppendReturning(text, statement.Returning).ToString();
    }

    /// <summary>The text of a delete.</summary>
    public string Generate(DeleteStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var text = new StringBuilder("DELETE FROM ").Append(Table(statement.Table));
        return AppendWhere(text, statement.Key, 0).ToString();
    }

    /// <summary>The text of a select by key.</summary>
    public string Generate(SelectByKeyStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var text = new StringBuilder("SELECT ");
        for (int i = 0; i < statement.Columns.Count; i++)
            text.Append(i == 0 ? "" : ", ").Append(SelectColumn(statement.Columns[i]));
        text.Append(" FROM ").Append(Table(statement.Table));
        return AppendWhere(text, statement.Key, 0).ToString();
    }

    private string Parameter(SqlColumn column, int ordinal) => Placeholder(ordinal) + ParameterCast(column);

    private StringBuilder AppendWhere(StringBuilder text, IReadOnlyList<SqlColumn> key, int parametersBefore)
    {
        text.Append(" WHERE ");
        for (int i = 0; i < key.Count; i++)
        {
            text.Append(i == 0 ? "" : " AND ")
                .Append(Quote(key[i].Name))
                .Append(" = ")
                .Append(Parameter(key[i], parametersBefore + i + 1));
        }

        return text;
    }

    private StringBuilder AppendReturning(StringBuilder text, IReadOnlyList<SqlColumn> returning)
    {
        for (int i = 0; i < returning.Count; i++)
            text.Append(i == 0 ? " RETURNING " : ", ").Append(SelectColumn(returning[i]));
        return text;
    }

    // PostgreSQL's operator precedence, lowest first; an operand binding less tightly than its place is parenthesised.
    private enum Precedence
    {
        None,
        Or,
        And,
        Not,
        Is,
        Comparison,
        Like,
        Other,
        Additive,
        Multiplicative,
        Unary,
        Cast,
        Primary,
    }

    private sealed class SelectWriter(SqlDialect dialect)
    {
        private readonly Dictionary<(ParameterKey Key, string StoreType), int> numbers = [];

        public List<SqlParameter> Placeholders { get; } = [];

        public string Select(SelectExpression select)
        {
            var text = new StringBuilder("SELECT ");
            if (select.Distinct)
                text.Append("DISTINCT ");
            for (int i = 0; i < select.Projection.Count; i++)
            {
                SqlProjection item = select.Projection[i];
                text.Append(i == 0 ? "" : ", ").Append(Operand(item.Expression, Precedence.None));
                if (item.Alias is not null)
                    text.Append(" AS ").Append(dialect.Quote(item.Alias));
            }

            if (select.Source is not null)
                text.Append(" FROM ").Append(Source(select.Source));
            if (select.Predicate is not null)
                text.Append(" WHERE ").Append(Operand(select.Predicate, Precedence.None));
            for (int i = 0; i < select.Orderings.Count; i++)
            {
                SqlOrdering ordering = select.Orderings[i];
                text.Append(i == 0 ? " ORDER BY " : ", ").Append(Operand(ordering.Expression, Precedence.None));
                if (ordering.Descending)
                    text.Append(" DESC");
                if (ordering.Expression.MayBeNull)
                    text.Append(ordering.Descending ? " NULLS LAST" : " NULLS FIRST");
            }

            string? limit = select.Limit is null ? null : Operand(select.Limit, Precedence.None);
            string? offset = select.Offset is null ? null : Operand(select.Offset, Precedence.None);
            return text.Append(dialect.Paging(limit, offset)).ToString();
        }

        private string Source(SqlSource source) =>
            source switch
            {
                SqlTableSource table => dialect.Table(table.Table) + " AS " + dialect.Quote(table.Alias),
                SqlDerivedSource derived => "(" + Select(derived.Select) + ") AS " + dialect.Quote(derived.Alias),
                _ => throw new UnreachableException(),
            };

        // The operand's text, parenthesised when it binds less tightly than its place needs.
        private string Operand(SqlExpression expression, Precedence needed)
        {
            string text = Expression(expression, out Precedence precedence);
            return precedence < needed ? "(" + text + ")" : text;
        }

        private string Expression(SqlExpression expression, out Precedence precedence)
        {
            precedence = Precedence.Primary;
            switch (expression)
            {
                case SqlColumnRef column:
                    return dialect.Quote(column.Table) + "." + dialect.Quote(column.Name);
                case SqlParameter parameter:
                    return dialect.Placeholder(Number(parameter));
                case SqlLiteral literal:
                    return Literal(literal.Literal);
                case SqlBinary binary:
                    return Binary(binary, out precedence);
                case SqlUnary unary:
                    return Unary(unary, out precedence);
                case SqlStringFunction function:
                {
                    var arguments = new string[function.Arguments.Count];
                    for (int i = 0; i < arguments.Length; i++)
                        arguments[i] = Operand(function.Arguments[i], Precedence.None);
                    precedence = dialect.StringFunctionCompares(function.Operation) ? Precedence.Comparison : Precedence.Primary;
                    return dialect.StringFunction(function.Operation, arguments);
                }
                case SqlLike like:
                {
                    precedence = Precedence.Like;
                    string match = Operand(like.Match, Precedence.Like + 1);
                    return dialect.Like(match, Operand(like.Pattern, Precedence.Like + 1));
                }
                case SqlAny any:
                {
                    precedence = Precedence.Comparison;
                    string item = Operand(any.Item, Precedence.Comparison + 1);
                    return dialect.Any(item, Operand(any.Array, Precedence.None));
                }
                case SqlCase sqlCase:
                {
                    var text = new StringBuilder("CASE");
                    foreach (SqlWhen branch in sqlCase.Branches)
                    {
                        text.Append(" WHEN ").Append(Operand(branch.When, Precedence.None));
                        text.Append(" THEN ").Append(Operand(branch.Then, Precedence.None));
                    }

                    return text.Append(" ELSE ").Append(Operand(sqlCase.Else, Precedence.None)).Append(" END").ToString();
                }
                case SqlCoalesce coalesce:
                    return "COALESCE(" + List(coalesce.Arguments) + ")";
                case SqlExists exists:
                    return "EXISTS (" + Select(exists.Select) + ")";
                case SqlCast cast:
                    precedence = Precedence.Cast;
                    return dialect.Cast(Operand(cast.Operand, Precedence.Primary), cast.TargetType);
                case SqlAggregate aggregate:
                    return Aggregate(aggregate);
                default:
                    throw new UnreachableException();
            }
        }

        private string Binary(SqlBinary binary, out Precedence precedence)
        {
            precedence = binary.Operator switch
            {
                SqlOperator.Or => Precedence.Or,
                SqlOperator.And => Precedence.And,
                SqlOperator.Add or SqlOperator.Subtract => Precedence.Additive,
                SqlOperator.Multiply or SqlOperator.Divide or SqlOperator.Modulo => Precedence.Multiplicative,
                SqlOperator.Concat => Precedence.Other,
                _ => Precedence.Comparison,
            };

            // AND and OR associate; arithmetic and || associate to the left; comparisons do not associate.
            Precedence left = precedence == Precedence.Comparison ? precedence + 1 : precedence;
            Precedence right = precedence is Precedence.And or Precedence.Or ? precedence : precedence + 1;
            string leftText = Operand(binary.Left, left);
            return leftText + " " + Symbol(binary.Operator) + " " + Operand(binary.Right, right);
        }

        private string Unary(SqlUnary unary, out Precedence precedence)
        {
            switch (unary.Operator)
            {
                case SqlUnaryOperator.Not:
                    precedence = Precedence.Not;
                    return unary.Operand is SqlExists exists
                        ? "NOT EXISTS (" + Select(exists.Select) + ")"
                        : "NOT (" + Operand(unary.Operand, Precedence.None) + ")";
                case SqlUnaryOperator.Negate:
                    precedence = Precedence.Unary;
                    return "-" + Operand(unary.Operand, Precedence.Unary + 1);
                case SqlUnaryOperator.IsNull:
                    precedence = Precedence.Is;
                    return Operand(unary.Operand, Precedence.Is + 1) + " IS NULL";
                default:
                    precedence = Precedence.Is;
                    return Operand(unary.Operand, Precedence.Is + 1) + " IS NOT NULL";
            }
        }

        private string Aggregate(SqlAggregate aggregate)
        {
            string name = aggregate.Aggregate switch
            {
                SqlAggregateKind.Count => "COUNT",
                SqlAggregateKind.Sum => "SUM",
                SqlAggregateKind.Average => "AVG",
                SqlAggregateKind.Min => "MIN",
                _ => "MAX",
            };
            return aggregate.Operand is null ? name + "(*)" : name + "(" + Operand(aggregate.Operand, Precedence.None) + ")";
        }

        private string List(IReadOnlyList<SqlExpression> expressions)
        {
            var text = new StringBuilder();
            for (int i = 0; i < expressions.Count; i++)
                text.Append(i == 0 ? "" : ", ").Append(Operand(expressions[i], Precedence.None));
            return text.ToString();
        }

        private int Number(SqlParameter parameter)
        {
            if (!numbers.TryGetValue((parameter.Key, parameter.StoreType), out int number))
            {
                Placeholders.Add(parameter);
                number = Placeholders.Count;
                numbers.Add((parameter.Key, parameter.StoreType), number);
            }

            return number;
        }

        private static string Literal(SqlLiteralKind literal) =>
            literal switch
            {
                SqlLiteralKind.Zero => "0",
                SqlLiteralKind.One => "1",
                SqlLiteralKind.Two => "2",
                SqlLiteralKind.EmptyString => "''",
                SqlLiteralKind.True => "TRUE",
                SqlLiteralKind.False => "FALSE",
                _ => "NULL",
            };

        private static string Symbol(SqlOperator op) =>
            op switch
            {
                SqlOperator.Equal => "=",
                SqlOperator.NotEqual => "<>",
                SqlOperator.Less => "<",
                SqlOperator.LessOrEqual => "<=",
                SqlOperator.Greater => ">",
                SqlOperator.GreaterOrEqual => ">=",
                SqlOperator.And => "AND",
                SqlOperator.Or => "OR",
                SqlOperator.Add => "+",
                SqlOperator.Subtract => "-",
                SqlOperator.Multiply => "*",
                SqlOperator.Divide => "/",
                SqlOperator.Modulo => "%",
                _ => "||",
            };
    }
}
