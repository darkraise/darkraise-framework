using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

/// <summary>
/// Gives a translated select C#'s null semantics (spec §3.6, decision 5, R6). A predicate in a WHERE clause may stay
/// three-valued where NULL filters a row as FALSE does; under NOT, in a CASE test, as a projected or ordered value and as
/// an operand it is made two-valued. A parameter's <see cref="SqlExpression.MayBeNull"/> says its value is null.
/// </summary>
[Experimental("DRDATA001")]
internal static class NullSemantics
{
    private static readonly SqlLiteral False = new(SqlLiteralKind.False);

    /// <summary>
    /// Rewrites <paramref name="select"/>, its derived tables and set operands, its join conditions, its grouping and its
    /// EXISTS and scalar subqueries.
    /// </summary>
    /// <param name="select">A translated select.</param>
    /// <returns>The select with C#'s null semantics.</returns>
    public static SelectExpression Rewrite(SelectExpression select)
    {
        ArgumentNullException.ThrowIfNull(select);
        return select with
        {
            Source = select.Source is { } source ? Source(source) : null,
            Predicate = select.Predicate is { } predicate ? Filter(predicate) : null,
            GroupBy = [.. select.GroupBy.Select(Value)],
            Having = select.Having is { } having ? Filter(having) : null,
            Orderings = [.. select.Orderings.Select(ordering => ordering with { Expression = Value(ordering.Expression) })],
            Projection = [.. select.Projection.Select(item => item with { Expression = Value(item.Expression) })],
        };
    }

    // An ON condition is a filter: NULL matches no row, as FALSE does, for an inner and a left join alike.
    private static SqlSource Source(SqlSource source) =>
        source switch
        {
            SqlDerivedSource derived => derived with { Select = Rewrite(derived.Select) },
            SqlSetSource set => set with { Left = Rewrite(set.Left), Right = Rewrite(set.Right) },
            SqlJoinSource join => join with
            {
                Left = Source(join.Left),
                Right = Source(join.Right),
                On = join.On is { } on ? Filter(on) : null,
            },
            _ => source,
        };

    // A WHERE predicate: NULL filters the row as FALSE would, so only == of two nullable operands and != need terms.
    private static SqlExpression Filter(SqlExpression node) =>
        node switch
        {
            SqlBinary { Operator: SqlOperator.And or SqlOperator.Or } logic => Logic(
                logic,
                Filter(logic.Left),
                Filter(logic.Right)
            ),
            SqlBinary { Operator: SqlOperator.Equal } equal => Equal(Value(equal.Left), Value(equal.Right), twoValued: false),
            _ => Test(node) ?? Value(node),
        };

    // A predicate whose result is negated or used as a value: never NULL.
    private static SqlExpression TwoValued(SqlExpression node)
    {
        if (!node.MayBeNull)
            return Filter(node);
        switch (node)
        {
            case SqlBinary { Operator: SqlOperator.And or SqlOperator.Or } logic:
                return Logic(logic, TwoValued(logic.Left), TwoValued(logic.Right));
            case SqlBinary { Operator: SqlOperator.Equal } equal:
                return Equal(Value(equal.Left), Value(equal.Right), twoValued: true);
            default:
                SqlExpression? test = Test(node);
                if (test is null)
                    return Value(node);
                return test.MayBeNull ? new SqlCoalesce([test, False], ScalarKind.Boolean, "boolean", false) : test;
        }
    }

    // Tests other than AND, OR and ==: their operands are values, and one that is a null parameter makes the test FALSE
    // (a comparison with C#'s null is false, R6). Null for a node that is not such a test.
    private static SqlExpression? Test(SqlExpression node)
    {
        switch (node)
        {
            case SqlUnary { Operator: SqlUnaryOperator.Not } not:
                return ExpressionTranslator.Not(TwoValued(not.Operand));
            case SqlUnary { Operator: SqlUnaryOperator.IsNull or SqlUnaryOperator.IsNotNull } check:
                return check with { Operand = Value(check.Operand) };
            case SqlBinary { Operator: SqlOperator.NotEqual } notEqual:
                return NotEqual(Value(notEqual.Left), Value(notEqual.Right));
            case SqlBinary
            {
                Operator: SqlOperator.Less or SqlOperator.LessOrEqual or SqlOperator.Greater or SqlOperator.GreaterOrEqual,
            } comparison:
            {
                SqlExpression left = Value(comparison.Left);
                SqlExpression right = Value(comparison.Right);
                return IsNullValue(left) || IsNullValue(right) ? False : comparison with { Left = left, Right = right };
            }
            case SqlLike like:
            {
                SqlExpression match = Value(like.Match);
                SqlExpression pattern = Value(like.Pattern);
                return IsNullValue(match) || IsNullValue(pattern) ? False : new SqlLike(match, pattern);
            }
            case SqlAny any:
            {
                SqlExpression item = Value(any.Item);
                return IsNullValue(item) ? False : new SqlAny(item, any.Array);
            }
            case SqlStringFunction { Kind: ScalarKind.Boolean } function:
            {
                SqlExpression[] arguments = [.. function.Arguments.Select(Value)];
                return arguments.Any(IsNullValue) ? False : function with { Arguments = arguments };
            }
            default:
                return null;
        }
    }

    // A value: a predicate inside it is two-valued; anything else keeps its NULL, as C#'s nullable value does.
    private static SqlExpression Value(SqlExpression node) =>
        node switch
        {
            SqlBinary { Kind: ScalarKind.Boolean }
            or SqlUnary { Kind: ScalarKind.Boolean }
            or SqlLike
            or SqlAny
            or SqlStringFunction { Kind: ScalarKind.Boolean } => TwoValued(node),
            SqlBinary binary => binary with { Left = Value(binary.Left), Right = Value(binary.Right) },
            SqlUnary unary => unary with { Operand = Value(unary.Operand) },
            SqlStringFunction function => function with { Arguments = [.. function.Arguments.Select(Value)] },
            SqlCase sqlCase => sqlCase with
            {
                Branches = [.. sqlCase.Branches.Select(branch => new SqlWhen(TwoValued(branch.When), Value(branch.Then)))],
                Else = Value(sqlCase.Else),
            },
            SqlCoalesce coalesce => coalesce with { Arguments = [.. coalesce.Arguments.Select(Value)] },
            SqlCast cast => cast with { Operand = Value(cast.Operand) },
            SqlDatePart part => part with { Operand = Value(part.Operand) },
            SqlDateTruncate truncate => truncate with { Operand = Value(truncate.Operand) },
            SqlAtUtc utc => utc with { Operand = Value(utc.Operand) },
            // A filter keeps a row as WHERE does: CASE WHEN NULL skips it.
            SqlAggregate aggregate => aggregate with
            {
                Operand = aggregate.Operand is { } operand ? Value(operand) : null,
                Filter = aggregate.Filter is { } filter ? Filter(filter) : null,
            },
            SqlExists exists => new SqlExists(Rewrite(exists.Select)),
            SqlScalarSubquery subquery => subquery with
            {
                Select = Rewrite(subquery.Select),
                MayBeNull = !AlwaysValued(subquery.Select),
            },
            SqlRowNumber rowNumber => new SqlRowNumber(
                [.. rowNumber.PartitionBy.Select(Value)],
                [.. rowNumber.OrderBy.Select(ordering => ordering with { Expression = Value(ordering.Expression) })]
            ),
            _ => node,
        };

    // a == b is true when both are NULL (C#'s null == null); a two-valued == is also false when only one is.
    private static SqlExpression Equal(SqlExpression left, SqlExpression right, bool twoValued)
    {
        var equal = new SqlBinary(
            SqlOperator.Equal,
            left,
            right,
            ScalarKind.Boolean,
            "boolean",
            left.MayBeNull || right.MayBeNull
        );
        SqlExpression comparison =
            twoValued && equal.MayBeNull ? new SqlCoalesce([equal, False], ScalarKind.Boolean, "boolean", false) : equal;
        if (!left.MayBeNull || !right.MayBeNull)
            return comparison;
        return ExpressionTranslator.Logical(SqlOperator.Or, comparison, Both(left, right));
    }

    // a != b is true when exactly one is NULL and false when both are; the terms of an operand that cannot be NULL drop.
    private static SqlExpression NotEqual(SqlExpression left, SqlExpression right)
    {
        var notEqual = new SqlBinary(
            SqlOperator.NotEqual,
            left,
            right,
            ScalarKind.Boolean,
            "boolean",
            left.MayBeNull || right.MayBeNull
        );
        if (!notEqual.MayBeNull)
            return notEqual;
        SqlExpression either = notEqual;
        if (left.MayBeNull)
            either = ExpressionTranslator.Logical(SqlOperator.Or, either, IsNull(left));
        if (right.MayBeNull)
            either = ExpressionTranslator.Logical(SqlOperator.Or, either, IsNull(right));
        either = either with { MayBeNull = false };
        if (!left.MayBeNull || !right.MayBeNull)
            return either;
        return ExpressionTranslator.Logical(SqlOperator.And, either, ExpressionTranslator.Not(Both(left, right)));
    }

    private static SqlBinary Both(SqlExpression left, SqlExpression right) =>
        ExpressionTranslator.Logical(SqlOperator.And, IsNull(left), IsNull(right));

    private static SqlUnary IsNull(SqlExpression operand) =>
        new(SqlUnaryOperator.IsNull, operand, ScalarKind.Boolean, "boolean", false);

    private static SqlBinary Logic(SqlBinary logic, SqlExpression left, SqlExpression right) =>
        ExpressionTranslator.Logical(logic.Operator, left, right);

    // An ungrouped select of COUNT or SUM (written COALESCE(SUM(x), 0)) returns one non-NULL row; any other scalar
    // subquery is NULL when it returns no row.
    private static bool AlwaysValued(SelectExpression select) =>
        select
            is {
                Projection: [{ Expression: var value }],
                GroupBy: [],
                Having: null,
                Offset: null,
                Limit: null or SqlLiteral { Literal: SqlLiteralKind.One or SqlLiteralKind.Two },
            }
        && (value is SqlCast cast ? cast.Operand : value)
            is SqlAggregate { Aggregate: SqlAggregateKind.Count or SqlAggregateKind.Sum };

    private static bool IsNullValue(SqlExpression node) => node is SqlParameter { MayBeNull: true };
}
