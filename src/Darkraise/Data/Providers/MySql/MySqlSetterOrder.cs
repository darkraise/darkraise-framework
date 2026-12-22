using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Providers.MySql;

/// <summary>
/// The order MySQL writes a bulk update's setters in (spec §3.7). A single-table <c>UPDATE</c> assigns its columns left to
/// right, each value reading the columns assigned before it; a multi-table <c>UPDATE</c> gives its assignments no order.
/// C# gives every value the old row, so a setter that reads another setter's column is written before it, or refused.
/// </summary>
[Experimental("DRDATA001")]
internal static class MySqlSetterOrder
{
    /// <summary>The setters of <paramref name="update"/> in an order that keeps C#'s meaning.</summary>
    /// <exception cref="NotSupportedException">
    /// A keyed update's setter reads a column another setter assigns, or a direct update's setters read each other's
    /// columns in a cycle.
    /// </exception>
    public static IReadOnlyList<SqlSetter> Order(UpdateExpression update, bool keyed)
    {
        IReadOnlyList<SqlSetter> setters = update.Setters;
        var reads = new HashSet<string>[setters.Count];
        for (int i = 0; i < setters.Count; i++)
        {
            // MySQL's column names are case-insensitive.
            reads[i] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Reads(setters[i].Value, update.Alias, reads[i]);
            // A setter reads its own column before its own assignment under any order.
            reads[i].Remove(setters[i].Column.Name);
        }

        if (keyed)
        {
            for (int reader = 0; reader < setters.Count; reader++)
            {
                foreach (SqlSetter assigner in setters)
                {
                    if (reads[reader].Contains(assigner.Column.Name))
                        throw KeyedRefusal(setters[reader], assigner);
                }
            }
            return setters;
        }

        // The earliest setter whose column no unwritten setter reads goes next, so a caller's order that already reads
        // every column before its assignment keeps its text.
        var written = new bool[setters.Count];
        var ordered = new List<SqlSetter>(setters.Count);
        while (ordered.Count < setters.Count)
        {
            int next = -1;
            for (int i = 0; i < setters.Count && next < 0; i++)
            {
                if (!written[i] && Reader(setters[i]) < 0)
                    next = i;
            }
            if (next < 0)
            {
                int assigner = Array.IndexOf(written, false);
                throw CycleRefusal(setters[Reader(setters[assigner])], setters[assigner]);
            }
            written[next] = true;
            ordered.Add(setters[next]);
        }
        return ordered;

        int Reader(SqlSetter assigner)
        {
            for (int i = 0; i < setters.Count; i++)
            {
                if (!written[i] && reads[i].Contains(assigner.Column.Name))
                    return i;
            }
            return -1;
        }
    }

    private static NotSupportedException KeyedRefusal(SqlSetter reader, SqlSetter assigner) =>
        new(
            $"ExecuteUpdateAsync sets {reader.Property} from {assigner.Property}, which the same statement assigns. MySQL "
                + "gives an UPDATE over a joined, ordered or paged source no order for its assignments, so the value read "
                + "could be either. "
                + (
                    assigner.IsBump
                        ? "Every update bumps the row version, so a statement of its own does not help: update over a plain "
                            + "filter, or change the rows through tracked entities or raw SQL."
                        : "Update over a plain filter, run the two assignments as two statements in one transaction, the "
                            + "reader's first, or change the rows through tracked entities or raw SQL."
                )
        );

    private static NotSupportedException CycleRefusal(SqlSetter reader, SqlSetter assigner) =>
        new(
            $"ExecuteUpdateAsync sets {reader.Property} from {assigner.Property}, and its setters read each other's "
                + "columns in a cycle. MySQL assigns an UPDATE's columns left to right, each reading the columns assigned "
                + "before it, so no order reads every old value. Change the rows through tracked entities or raw SQL."
        );

    // A read is a column of the target's alias anywhere in the value, a correlated subquery's outer reference included:
    // an alias names one source in a whole translation. A column of the keyed form's derived table is read before any
    // row changes, so it is not a read.
    private static void Reads(SqlExpression node, string alias, HashSet<string> reads)
    {
        switch (node)
        {
            case SqlColumnRef column:
                if (column.Table == alias)
                    reads.Add(column.Name);
                break;
            case SqlParameter or SqlLiteral:
                break;
            case SqlBinary binary:
                Reads(binary.Left, alias, reads);
                Reads(binary.Right, alias, reads);
                break;
            case SqlUnary unary:
                Reads(unary.Operand, alias, reads);
                break;
            case SqlStringFunction function:
                All(function.Arguments, alias, reads);
                break;
            case SqlLike like:
                Reads(like.Match, alias, reads);
                Reads(like.Pattern, alias, reads);
                break;
            case SqlAny any:
                Reads(any.Item, alias, reads);
                Reads(any.Array, alias, reads);
                break;
            case SqlCase sqlCase:
                foreach (SqlWhen branch in sqlCase.Branches)
                {
                    Reads(branch.When, alias, reads);
                    Reads(branch.Then, alias, reads);
                }
                Reads(sqlCase.Else, alias, reads);
                break;
            case SqlCoalesce coalesce:
                All(coalesce.Arguments, alias, reads);
                break;
            case SqlCast cast:
                Reads(cast.Operand, alias, reads);
                break;
            case SqlDatePart part:
                Reads(part.Operand, alias, reads);
                break;
            case SqlDateTruncate truncate:
                Reads(truncate.Operand, alias, reads);
                break;
            case SqlAtUtc utc:
                Reads(utc.Operand, alias, reads);
                break;
            case SqlAggregate aggregate:
                Optional(aggregate.Operand, alias, reads);
                Optional(aggregate.Filter, alias, reads);
                break;
            case SqlExists exists:
                Select(exists.Select, alias, reads);
                break;
            case SqlScalarSubquery subquery:
                Select(subquery.Select, alias, reads);
                break;
            case SqlRowNumber rowNumber:
                All(rowNumber.PartitionBy, alias, reads);
                foreach (SqlOrdering ordering in rowNumber.OrderBy)
                    Reads(ordering.Expression, alias, reads);
                break;
            default:
                throw new UnreachableException();
        }
    }

    private static void All(IReadOnlyList<SqlExpression> nodes, string alias, HashSet<string> reads)
    {
        foreach (SqlExpression node in nodes)
            Reads(node, alias, reads);
    }

    private static void Optional(SqlExpression? node, string alias, HashSet<string> reads)
    {
        if (node is not null)
            Reads(node, alias, reads);
    }

    private static void Select(SelectExpression select, string alias, HashSet<string> reads)
    {
        if (select.Source is { } source)
            Source(source, alias, reads);
        Optional(select.Predicate, alias, reads);
        All(select.GroupBy, alias, reads);
        Optional(select.Having, alias, reads);
        foreach (SqlOrdering ordering in select.Orderings)
            Reads(ordering.Expression, alias, reads);
        Optional(select.Limit, alias, reads);
        Optional(select.Offset, alias, reads);
        foreach (SqlProjection item in select.Projection)
            Reads(item.Expression, alias, reads);
    }

    private static void Source(SqlSource source, string alias, HashSet<string> reads)
    {
        switch (source)
        {
            case SqlTableSource or SqlRawSource:
                break;
            case SqlDerivedSource derived:
                Select(derived.Select, alias, reads);
                break;
            case SqlSetSource set:
                Select(set.Left, alias, reads);
                Select(set.Right, alias, reads);
                break;
            case SqlJoinSource join:
                Source(join.Left, alias, reads);
                Source(join.Right, alias, reads);
                Optional(join.On, alias, reads);
                break;
            default:
                throw new UnreachableException();
        }
    }
}
