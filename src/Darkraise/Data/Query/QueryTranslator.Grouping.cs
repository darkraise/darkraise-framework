using System.Linq.Expressions;
using Darkraise.Data.Drivers;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

internal static partial class QueryTranslator
{
    private const string GroupNeedsSelect = "a GroupBy must be followed by a Select of each group's Key, aggregates or elements.";

    private const string GroupChain =
        "between a group and its aggregate only Where, Select and Distinct translate, in that order.";

    private const string GroupKey = "a GroupBy key is a scalar or an object of scalars; group by the entity's key instead.";

    private sealed partial class Translation
    {
        // GroupBy (spec §3.4): the key selector is translated once; its expressions are the select's GROUP BY and what
        // g.Key reads. A select that pages, is distinct or is already grouped is wrapped first; orderings are dropped.
        private void GroupBy(MethodCallExpression call)
        {
            if (call.Arguments.Count > 4 || call.Arguments.Skip(1).Any(argument => StripQuotes(argument) is not LambdaExpression))
                throw Overload(call);
            LambdaExpression keySelector = ArgumentLambda(call, 1, 1);
            LambdaExpression? elementSelector = null;
            LambdaExpression? resultSelector = null;
            if (call.Arguments.Count == 3 && ((LambdaExpression)StripQuotes(call.Arguments[2])).Parameters.Count == 2)
            {
                resultSelector = ArgumentLambda(call, 2, 2);
            }
            else if (call.Arguments.Count >= 3)
            {
                elementSelector = ArgumentLambda(call, 2, 1);
                if (call.Arguments.Count == 4)
                    resultSelector = ArgumentLambda(call, 3, 2);
            }

            if (Grouped || Paged || distinct)
                Wrap(keepOrderings: false);
            else
                orderings = [];
            Element key = Selected(keySelector);
            if (HoldsEntity(key))
                throw Refused(keySelector.Body, GroupKey);
            Element rows = elementSelector is null ? element : Selected(elementSelector);
            groupBy = [.. Expressions(key)];
            if (groupBy.Count == 0)
                throw Refused(keySelector.Body, GroupKey);
            element = new GroupingElement(key, rows, call);
            if (resultSelector is not null)
            {
                RefuseCollections(resultSelector.Body);
                element = Scoped(
                    () => Build(resultSelector.Body, resultSelector.Parameters[1]),
                    (resultSelector.Parameters[0], key)
                );
            }
        }

        // The scalar terminals directly over the groups read a derived table of their key columns (spec §3.4 "After the
        // GroupBy"); All's predicate reads the groups, so its negation is the HAVING inside that table. A query that
        // returns the groups themselves is refused (decision 6). True when All's predicate is applied.
        private bool OverGroups(GroupingElement grouping, TerminalOperator terminal, LambdaExpression? all)
        {
            if (
                terminal
                is not (TerminalOperator.Count or TerminalOperator.LongCount or TerminalOperator.Any or TerminalOperator.All)
            )
            {
                throw Refused(grouping.Source, GroupNeedsSelect);
            }
            if (all is not null)
                having = And(having, ExpressionTranslator.Not(Predicate(all)));
            element = grouping.Key;
            Wrap(keepOrderings: false);
            return all is not null;
        }

        private static bool HoldsEntity(Element element) =>
            element switch
            {
                EntityElement => true,
                NewElement creation => creation.Arguments.Any(HoldsEntity)
                    || creation.Bindings.Any(binding => HoldsEntity(binding.Value)),
                _ => false,
            };

        // An aggregate over a group's rows (spec §3.4 "Reading a group"): the chain between the group and the aggregate
        // holds Where calls, one Select and Distinct, in that order. Null when the call reads no group.
        private Mapped? GroupRead(MethodCallExpression call, ParameterExpression parameter)
        {
            if (call.Method.DeclaringType != typeof(Enumerable))
                return null;
            List<MethodCallExpression> steps = [];
            Expression at = call.Arguments[0];
            while (at is MethodCallExpression step && step.Method.DeclaringType == typeof(Enumerable))
            {
                steps.Add(step);
                at = step.Arguments[0];
            }
            if (Resolve(at, parameter) is not GroupingElement group)
                return null;
            string name = call.Method.Name;
            if (
                name
                is not (
                    nameof(Enumerable.Count)
                    or nameof(Enumerable.LongCount)
                    or nameof(Enumerable.Sum)
                    or nameof(Enumerable.Min)
                    or nameof(Enumerable.Max)
                    or nameof(Enumerable.Average)
                )
            )
            {
                return null;
            }

            steps.Reverse();
            SqlExpression? filter = null;
            LambdaExpression? select = null;
            bool distinctRows = false;
            foreach (MethodCallExpression step in steps)
            {
                switch (step.Method.Name)
                {
                    case nameof(Enumerable.Where) when select is null && !distinctRows:
                        filter = And(filter, GroupPredicate(ArgumentLambda(step, 1, 1), group.Rows));
                        break;
                    case nameof(Enumerable.Select) when select is null && !distinctRows:
                        select = ArgumentLambda(step, 1, 1);
                        break;
                    case nameof(Enumerable.Distinct) when !distinctRows && step.Arguments.Count == 1:
                        distinctRows = true;
                        break;
                    default:
                        throw Refused(call, GroupChain);
                }
            }

            Element rows = select is null ? group.Rows : Over(select, group.Rows);
            LambdaExpression? argument = call.Arguments.Count switch
            {
                1 => null,
                2 => ArgumentLambda(call, 1, 1),
                _ => throw Overload(call),
            };
            if (name is nameof(Enumerable.Count) or nameof(Enumerable.LongCount))
            {
                if (argument is not null)
                    filter = And(filter, GroupPredicate(argument, rows));
                SqlExpression count;
                if (!distinctRows)
                {
                    count = new SqlAggregate(
                        SqlAggregateKind.Count,
                        null,
                        ScalarKind.Int64,
                        dialect.WrittenType(ScalarKind.Int64),
                        false
                    )
                    {
                        Filter = filter,
                    };
                }
                else
                {
                    if (rows is not ScalarElement value)
                        throw Refused(call, "Distinct().Count() of a group counts one scalar: select it first.");
                    count = DistinctCount(value.Value.Sql, filter);
                }
                return name == nameof(Enumerable.Count)
                    ? new Mapped(new SqlCast(count, dialect.WrittenType(ScalarKind.Int32), ScalarKind.Int32), null, null)
                    : new Mapped(count, null, null);
            }

            Element operand = argument is null ? rows : Over(argument, rows);
            if (operand is not ScalarElement scalar)
                throw Refused(call, name + " needs a scalar: select one first.");
            TerminalOperator terminal = name switch
            {
                nameof(Enumerable.Sum) => TerminalOperator.Sum,
                nameof(Enumerable.Average) => TerminalOperator.Average,
                nameof(Enumerable.Min) => TerminalOperator.Min,
                _ => TerminalOperator.Max,
            };
            // Distinct before MIN or MAX changes nothing and is dropped.
            SqlAggregate aggregate = Aggregated(terminal, scalar, call, out _) with
            {
                Filter = filter,
                Distinct = distinctRows && terminal is TerminalOperator.Sum or TerminalOperator.Average,
            };
            return new Mapped(aggregate, null, null);
        }

        // The element a lambda over a group's rows builds, its parameter bound to the rows.
        private Element Over(LambdaExpression lambda, Element rows)
        {
            RefuseCollections(lambda.Body);
            return Scoped(() => Build(lambda.Body, lambda.Parameters[0]), (lambda.Parameters[0], rows));
        }

        private SqlExpression GroupPredicate(LambdaExpression lambda, Element rows) =>
            Over(lambda, rows) is ScalarElement { Value.Sql: { Kind: ScalarKind.Boolean } test }
                ? test
                : throw Refused(lambda.Body, "a predicate must be a bool.");

        // COUNT(DISTINCT e) skips NULL, where C#'s Distinct().Count() counts it once: one more when some row's e is NULL.
        private SqlExpression DistinctCount(SqlExpression value, SqlExpression? filter)
        {
            string bigint = dialect.WrittenType(ScalarKind.Int64);
            SqlExpression count = new SqlAggregate(SqlAggregateKind.Count, value, ScalarKind.Int64, bigint, false)
            {
                Distinct = true,
                Filter = filter,
            };
            if (!value.MayBeNull)
                return count;
            string integer = dialect.WrittenType(ScalarKind.Int32);
            var isNull = new SqlUnary(SqlUnaryOperator.IsNull, value, ScalarKind.Boolean, "boolean", false);
            var flag = new SqlCase(
                [new SqlWhen(isNull, new SqlLiteral(SqlLiteralKind.One))],
                new SqlLiteral(SqlLiteralKind.Zero),
                ScalarKind.Int32,
                integer,
                false
            );
            var anyNull = new SqlAggregate(SqlAggregateKind.Max, flag, ScalarKind.Int32, integer, true) { Filter = filter };
            var nulls = new SqlCoalesce([anyNull, new SqlLiteral(SqlLiteralKind.Zero)], ScalarKind.Int32, integer, false);
            return new SqlBinary(SqlOperator.Add, count, nulls, ScalarKind.Int64, bigint, false);
        }
    }
}
