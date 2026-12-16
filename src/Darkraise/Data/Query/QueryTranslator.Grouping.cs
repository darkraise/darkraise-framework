using System.Linq.Expressions;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

internal static partial class QueryTranslator
{
    private const string GroupNeedsSelect = "a GroupBy must be followed by a Select of each group's Key, aggregates or elements.";

    private const string GroupChain =
        "between a group and its aggregate only Where, Select and Distinct translate, in that order.";

    private const string GroupKey = "a GroupBy key is a scalar or an object of scalars; group by the entity's key instead.";

    private const string ReadInSelect = "read the element in the Select, then filter.";

    private const string GroupSourcePages = "a GroupBy whose source pages cannot yield its groups' elements.";

    private const string GroupElementForms = "a group's elements are read as a list or an array (ToList, ToArray) or by First.";

    private const string GroupFilterReadsGroup = "a filter of a group's elements reads the element only, not its group.";

    private sealed partial class Translation
    {
        // Set while a Select directly over the groups, or a GroupBy's result selector, is built: the only places a
        // group's elements are read (spec §3.8 "Per-group elements").
        private bool groupElements;

        private T ReadingGroups<T>(Func<T> body)
        {
            bool saved = groupElements;
            groupElements = true;
            try
            {
                return body();
            }
            finally
            {
                groupElements = saved;
            }
        }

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
            foreach (SqlExpression part in Expressions(key))
                expressions.Comparable(keySelector.Body, part);
            if (!Expressions(key).All(Groups))
                key = WrapKey(key);
            Element rows = elementSelector is null ? element : Selected(elementSelector);
            groupBy = [.. Expressions(key)];
            if (groupBy.Count == 0)
                throw Refused(keySelector.Body, GroupKey);
            element = new GroupingElement(key, rows, call);
            if (resultSelector is not null)
            {
                WrapForSubquery(resultSelector);
                // The result selector is a Select directly over the groups (spec §3.8): it may read their elements.
                selectIdentity = null;
                element = ReadingGroups(() =>
                    Scoped(
                        () => Build(resultSelector.Body, resultSelector.Parameters[1], depth: 0),
                        (resultSelector.Parameters[0], ((GroupingElement)element).Key)
                    )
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
            {
                WrapForSubquery(all);
                Filter(ExpressionTranslator.Not(Predicate(all)));
            }
            element = ((GroupingElement)element).Key;
            Wrap(keepOrderings: false);
            return all is not null;
        }

        // PostgreSQL refuses a subquery of a grouped select that reads an ungrouped column, which a key that is an
        // expression needs (SQLSTATE 42803, spec §3.4): a lambda over the groups, or over a grouped select's members, that
        // holds a subquery is translated over the grouped select made a derived table. A lambda over groups already
        // wrapped adds its aggregates to that table.
        private void WrapForSubquery(LambdaExpression lambda)
        {
            if (element is GroupingElement { Columns: not null })
                WrapGroups(lambda);
            else if (Grouped && (HoldsSubquery(lambda) || (element is GroupingElement && ReadsElements(lambda))))
            {
                if (element is GroupingElement)
                    WrapGroups(lambda);
                else
                    Wrap(keepOrderings: true);
            }
        }

        // The grouped select becomes a derived table of its key columns, and each group aggregate the lambda reads
        // (through its last parameter, the groups) a column of that table, computed inside it; the element returned reads
        // the key and those columns, and a Where over it is a plain filter of the table.
        private GroupingElement WrapGroups(LambdaExpression lambda)
        {
            var grouping = (GroupingElement)element;
            if (grouping.Columns is null)
            {
                element = grouping.Key;
                Wrap(keepOrderings: true);
                grouping = grouping with { Key = element, Columns = [] };
            }
            Dictionary<Expression, Mapped> columns = grouping.Columns!;
            var table = (SqlDerivedSource)source;
            SqlSource outerSource = source;
            Dictionary<(SqlExpression[] Owner, RuntimeNavigation Navigation), EntityElement> outerJoins = joins;
            List<SqlProjection> projection = [.. table.Select.Projection];
            // An aggregate's operand may join a reference navigation: the join belongs to the grouped select.
            source = table.Select.Source!;
            joins = [];
            try
            {
                foreach (MethodCallExpression call in GroupAggregates.In(lambda.Body, lambda.Parameters[^1]))
                {
                    if (columns.ContainsKey(call))
                        continue;
                    Mapped read = GroupAggregate(call, grouping);
                    string name = "c" + projection.Count;
                    projection.Add(new SqlProjection(read.Sql, name));
                    var column = new SqlColumnRef(table.Alias, name, read.Sql.Kind, read.Sql.StoreType, read.Sql.MayBeNull);
                    columns[call] = read with { Sql = column };
                }
                table = table with { Select = table.Select with { Source = source, Projection = projection } };
            }
            finally
            {
                source = outerSource;
                joins = outerJoins;
            }
            source = table;
            element = grouping;
            return grouping;
        }

        // Whether the lambda holds a reducing call over a sequence other than its own parameters and values: a query
        // root, a captured query or set, or a navigation.
        private static bool HoldsSubquery(LambdaExpression lambda)
        {
            var finder = new SubqueryFinder(lambda.Parameters);
            finder.Visit(lambda.Body);
            return finder.Found;
        }

        // Whether the lambda reads its groups parameter other than through g.Key and the group aggregates: as elements.
        private static bool ReadsElements(LambdaExpression lambda)
        {
            var finder = new ElementReads(lambda.Parameters[^1]);
            finder.Visit(lambda.Body);
            return finder.Found;
        }

        // A read of a group's elements is allowed in a Select over the groups only, once the grouped select is a
        // derived table, and not when the GroupBy's source pages anywhere (an operand of a set operation or a join
        // included): the replay would page all rows again.
        private void ReadGroup(GroupingElement grouping, Expression node)
        {
            if (!groupElements || grouping.Columns is null)
                throw Refused(node, ReadInSelect);
            var pages = new PageFinder();
            pages.Visit(grouping.Source.Arguments[0]);
            if (pages.Found)
                throw Refused(grouping.Source, GroupSourcePages);
        }

        private sealed class PageFinder : ExpressionVisitor
        {
            public bool Found { get; private set; }

            protected override Expression VisitMethodCall(MethodCallExpression node)
            {
                if (
                    node.Method.DeclaringType == typeof(Queryable)
                    && node.Method.Name is nameof(Queryable.Skip) or nameof(Queryable.Take)
                )
                {
                    Found = true;
                    return node;
                }
                return base.VisitMethodCall(node);
            }
        }

        // The rows of one group, translated again (spec §3.8 "Per-group elements" step 2): the GroupBy's source with its
        // element selector; key receives the key selector's expressions over the source's rows.
        private Element Replay(GroupingElement grouping, out SqlExpression[] key)
        {
            MethodCallExpression call = grouping.Source;
            Apply(call.Arguments[0]);
            if (Grouped || Paged || distinct)
                Wrap(keepOrderings: false);
            else
                orderings = [];
            key = Expressions(Selected(ArgumentLambda(call, 1, 1)));
            bool selects =
                call.Arguments.Count == 4
                || (call.Arguments.Count == 3 && ((LambdaExpression)StripQuotes(call.Arguments[2])).Parameters.Count == 1);
            return selects ? Selected(ArgumentLambda(call, 2, 1)) : element;
        }

        // A list or one element of a group (step 3): the replay numbered within its key, joined on each key part equal
        // with C#'s equality, two NULLs matching (NullSemantics writes the IS NULL pair); the row number is the
        // element's identity.
        private Inner Replayed(
            SqlExpression[] owner,
            GroupingElement grouping,
            SequenceSteps steps,
            List<SqlOrdering> keys,
            out SqlExpression[] identity,
            bool single
        )
        {
            SqlExpression[] key = [];
            Inner numbered = Numbered(
                steps,
                inner =>
                {
                    // A root takes the current alias: the replay's must follow the outer select's.
                    inner.aliases++;
                    return (inner.Replay(grouping, out key), null);
                },
                _ => key,
                keys,
                out _,
                out SqlExpression[] partitioned,
                out identity,
                single,
                numbered: true
            );
            SqlExpression on = KeyParts(owner, partitioned);
            return numbered with { Predicate = numbered.Predicate is { } kept ? And(on, kept) : on };
        }

        // A scalar of one element (step 4): a subquery over the replay, correlated on the key with its own column first.
        private void GroupingStart(GroupingElement grouping)
        {
            element = Replay(grouping, out SqlExpression[] key);
            SqlExpression on = KeyParts(key, Expressions(grouping.Key));
            predicate = predicate is null ? on : And(on, predicate);
        }

        private static SqlExpression KeyParts(SqlExpression[] left, SqlExpression[] right)
        {
            SqlExpression? on = null;
            for (int i = 0; i < left.Length; i++)
                on = And(on, new SqlBinary(SqlOperator.Equal, left[i], right[i], ScalarKind.Boolean, "boolean", false));
            return on!;
        }

        private static bool HoldsEntity(Element element) =>
            element switch
            {
                EntityElement or GroupElement => true,
                NewElement creation => creation.Arguments.Any(HoldsEntity)
                    || creation.Bindings.Any(binding => HoldsEntity(binding.Value)),
                _ => false,
            };

        // An aggregate over a group's rows (spec §3.4 "Reading a group"); once the grouped select is a derived table, the
        // table's column for that read. Null when the call reads no group.
        private Mapped? GroupRead(MethodCallExpression call, ParameterExpression parameter)
        {
            if (!IsAggregate(call) || Resolve(ChainStart(call), parameter) is not GroupingElement group)
                return null;
            if (group.Columns is null)
                return GroupAggregate(call, group);
            return group.Columns.TryGetValue(call, out Mapped read)
                ? read
                : throw Refused(call, "this group aggregate cannot be read once the groups are a derived table.");
        }

        private static bool IsAggregate(MethodCallExpression call) =>
            call.Method.DeclaringType == typeof(Enumerable)
            && call.Method.Name
                is nameof(Enumerable.Count)
                    or nameof(Enumerable.LongCount)
                    or nameof(Enumerable.Sum)
                    or nameof(Enumerable.Min)
                    or nameof(Enumerable.Max)
                    or nameof(Enumerable.Average);

        // Where the chain of Enumerable calls under an aggregate starts.
        private static Expression ChainStart(MethodCallExpression call)
        {
            Expression at = call.Arguments[0];
            while (at is MethodCallExpression step && step.Method.DeclaringType == typeof(Enumerable))
                at = step.Arguments[0];
            return at;
        }

        // The aggregate itself: the chain between the group and the aggregate holds Where calls, one Select and Distinct,
        // in that order.
        private Mapped GroupAggregate(MethodCallExpression call, GroupingElement group)
        {
            string name = call.Method.Name;
            List<MethodCallExpression> steps = [];
            for (
                Expression at = call.Arguments[0];
                at is MethodCallExpression step && step.Method.DeclaringType == typeof(Enumerable);
                at = step.Arguments[0]
            )
            {
                steps.Add(step);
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
                filter = Argument(filter);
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
                    count = DistinctCount(Argument(value.Value.Sql)!, filter);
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
            filter = Argument(filter);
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

        // Finds a use of the groups parameter other than g.Key and a group aggregate's chain.
        private sealed class ElementReads(ParameterExpression groups) : ExpressionVisitor
        {
            public bool Found { get; private set; }

            protected override Expression VisitParameter(ParameterExpression node)
            {
                Found |= node == groups;
                return node;
            }

            protected override Expression VisitMember(MemberExpression node) =>
                node.Expression == groups && node.Member.Name == nameof(IGrouping<object, object>.Key)
                    ? node
                    : base.VisitMember(node);

            protected override Expression VisitMethodCall(MethodCallExpression node) =>
                IsAggregate(node) && ChainStart(node) == groups ? node : base.VisitMethodCall(node);
        }

        // The group aggregates a lambda reads through its groups parameter, in the order they are written.
        private sealed class GroupAggregates(ParameterExpression groups) : ExpressionVisitor
        {
            private readonly List<MethodCallExpression> found = [];

            public static List<MethodCallExpression> In(Expression body, ParameterExpression groups)
            {
                var finder = new GroupAggregates(groups);
                finder.Visit(body);
                return finder.found;
            }

            protected override Expression VisitMethodCall(MethodCallExpression node)
            {
                if (IsAggregate(node) && ChainStart(node) == groups)
                {
                    found.Add(node);
                    return node;
                }
                return base.VisitMethodCall(node);
            }
        }

        // Finds a reducing call whose sequence starts at a query root, a captured query or set, or a navigation.
        private sealed class SubqueryFinder(IReadOnlyCollection<ParameterExpression> parameters) : ExpressionVisitor
        {
            public bool Found { get; private set; }

            public override Expression? Visit(Expression? node)
            {
                if (Found || node is null)
                    return node;
                if (node is MethodCallExpression call && IsReduction(call) && IsSubqueryStart(Start(call)))
                {
                    Found = true;
                    return node;
                }
                return base.Visit(node);
            }

            private static Expression Start(MethodCallExpression call)
            {
                Expression at = call.Arguments[0];
                while (true)
                {
                    if (
                        at is MethodCallExpression { Arguments.Count: > 0 } step
                        && (step.Method.DeclaringType == typeof(Queryable) || step.Method.DeclaringType == typeof(Enumerable))
                    )
                    {
                        at = step.Arguments[0];
                    }
                    else if (at is UnaryExpression cast && IsQueryCast(cast))
                    {
                        at = cast.Operand;
                    }
                    else
                    {
                        return at;
                    }
                }
            }

            private bool IsSubqueryStart(Expression start) =>
                start switch
                {
                    ParameterExpression parameter => !parameters.Contains(parameter),
                    QueryRootExpression => true,
                    SlotExpression slot => typeof(IQueryable).IsAssignableFrom(slot.ValueType),
                    MemberExpression member => member.Type != typeof(string)
                        && typeof(System.Collections.IEnumerable).IsAssignableFrom(member.Type),
                    _ => false,
                };
        }
    }
}
