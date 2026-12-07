using System.Collections;
using System.Linq.Expressions;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

internal static partial class QueryTranslator
{
    private const string CapturedQuery = "a captured query cannot be read as a subquery.";

    private const string FromSqlInLambda = "build the FromSql query outside the lambda and capture it.";

    private const string SequenceStarts =
        "a sequence in a lambda starts at a collection or skip navigation of an entity, or at a DbSet<T>.";

    private static bool IsReduction(MethodCallExpression call) =>
        (call.Method.DeclaringType == typeof(Queryable) || call.Method.DeclaringType == typeof(Enumerable))
        && call.Arguments.Count > 0
        && call.Method.Name
            is nameof(Enumerable.Any)
                or nameof(Enumerable.All)
                or nameof(Enumerable.Contains)
                or nameof(Enumerable.Count)
                or nameof(Enumerable.LongCount)
                or nameof(Enumerable.Sum)
                or nameof(Enumerable.Min)
                or nameof(Enumerable.Max)
                or nameof(Enumerable.Average);

    private sealed partial class Translation
    {
        // A call that reduces a sequence of this query to one value (spec §3.6 "Expression positions"): EXISTS, NOT
        // EXISTS or a scalar subquery over a nested translation of the sequence. Null when the call reads no sequence
        // of this query, such as Contains over an array value.
        private Mapped? BindSequence(Expression node, ParameterExpression parameter)
        {
            if (node is not MethodCallExpression call || !IsReduction(call))
                return null;
            Translation? nested = Sequence(call.Arguments[0], parameter);
            if (nested is null)
                return null;
            try
            {
                return nested.Reduce(call, this, parameter);
            }
            finally
            {
                aliases = nested.aliases;
                pagingWarning ??= nested.pagingWarning;
            }
        }

        // A nested translation positioned on a sequence inside a lambda (spec §3.6 "Where a sequence starts"), or on the
        // second operand of a set operation (spec §3.5), with the operators composed on it applied; it shares the
        // parameter plans, alias counter, scope and set slots, and its scope holds the lambda's parameter, so its own
        // lambdas may read the outer row. Null when the sequence does not start at a collection or skip navigation of an
        // entity in scope, or at a set of this context.
        private Translation? Sequence(Expression node, ParameterExpression? parameter, bool operand = false)
        {
            List<MethodCallExpression> steps = [];
            Expression at = node;
            while (true)
            {
                if (at is MethodCallExpression step && IsStep(step))
                {
                    steps.Add(step);
                    at = step.Arguments[0];
                }
                else if (at is UnaryExpression cast && IsQueryCast(cast))
                {
                    at = cast.Operand;
                }
                else
                {
                    break;
                }
            }

            // Resolved before the nested translation copies the alias counter: a reference navigation on the path joins
            // into this select and takes an alias.
            Element? reached = at is MemberExpression { Expression: { } path } ? Resolve(path, parameter) : null;
            var nested = new Translation(model, rowTypes, dialect, expressions, sensitive)
            {
                ignoreIncludes = true,
                aliases = aliases,
                scope = new(scope),
                setSlots = setSlots,
                rootType = rootType,
                inLambda = inLambda || !operand,
            };
            if (parameter is not null && !scope.ContainsKey(parameter) && Resolve(parameter, parameter) is { } outer)
                nested.scope[parameter] = outer;
            switch (at)
            {
                case MemberExpression member when reached is EntityElement owner:
                    Inner? inner =
                        owner.Type.FindNavigation(member.Member.Name) is { IsCollection: true } navigation
                            ? nested.NavigationInner(owner, navigation)
                        : owner.Type.SkipNavigations.FirstOrDefault(skip => skip.Name == member.Member.Name) is { } skip
                            ? nested.SkipInner(owner, skip)
                        : null;
                    if (inner is null)
                        return null;
                    var target = (EntityElement)inner.Element;
                    nested.source = inner.Source;
                    nested.element = target;
                    nested.predicate = Correlation(inner.Predicate!);
                    nested.entityType = target.Type;
                    nested.rootType = target.Type.ClrType;
                    break;
                case RawQueryRootExpression when nested.inLambda:
                    throw Refused(at, FromSqlInLambda);
                case MethodCallExpression { Method.Name: "FromSql" or "FromSqlRaw" or "FromSqlInterpolated" } fromSql
                    when nested.inLambda:
                    throw Refused(fromSql, FromSqlInLambda);
                case QueryRootExpression:
                case SlotExpression slot when SlotWalker.SetEntityType(slot.ValueType) is not null:
                    nested.aliases = aliases + 1;
                    nested.Apply(at);
                    break;
                case SlotExpression slot when typeof(IQueryable).IsAssignableFrom(slot.ValueType):
                    throw Refused(slot, CapturedQuery);
                default:
                    return null;
            }

            steps.Reverse();
            foreach (MethodCallExpression step in steps)
            {
                if (IncludeTree.IsInclude(step) || IsNoTracking(step) || IsSplitting(step))
                    continue;
                if (step.Method.Name == nameof(Queryable.AsQueryable))
                    continue;
                nested.Operator(step);
            }
            return nested;
        }

        // A reducing call over a sequence that neither binder reads, and that is not a value (a value has become a slot):
        // refused naming the starts a sequence may have. Contains keeps the refusals of its value forms.
        private Mapped? Unbound(MethodCallExpression call) =>
            IsReduction(call) && call.Method.Name != nameof(Enumerable.Contains) && call.Arguments[0] is not SlotExpression
                ? throw Refused(call.Arguments[0], SequenceStarts)
                : null;

        // A subquery's correlation names its own column first: "t1"."CustomerId" = "t0"."Id".
        private static SqlExpression Correlation(SqlExpression on) =>
            on switch
            {
                SqlBinary { Operator: SqlOperator.Equal } equal => equal with { Left = equal.Right, Right = equal.Left },
                SqlBinary { Operator: SqlOperator.And } both => both with
                {
                    Left = Correlation(both.Left),
                    Right = Correlation(both.Right),
                },
                _ => on,
            };

        // An operator between a sequence's start and its reducing call: a Queryable or Enumerable call, or one of the
        // module's own operators, that returns a sequence.
        private static bool IsStep(MethodCallExpression call) =>
            call.Arguments.Count > 0
            && call.Type != typeof(string)
            && typeof(IEnumerable).IsAssignableFrom(call.Type)
            && (
                call.Method.DeclaringType == typeof(Queryable)
                || call.Method.DeclaringType == typeof(Enumerable)
                || IncludeTree.IsInclude(call)
                || IsNoTracking(call)
                || IsSplitting(call)
            );

        // The value the reducing call makes of this nested translation's sequence; outer translates Contains' item.
        private Mapped Reduce(MethodCallExpression call, Translation outer, ParameterExpression parameter)
        {
            string name = call.Method.Name;
            LambdaExpression? argument = call.Arguments.Count switch
            {
                1 => null,
                2 when StripQuotes(call.Arguments[1]) is LambdaExpression lambda => lambda,
                2 when name == nameof(Enumerable.Contains) => null,
                _ => throw Overload(call),
            };
            if (argument is { Parameters.Count: not 1 })
                throw Overload(call);
            switch (name)
            {
                case nameof(Enumerable.Any):
                    if (argument is not null)
                        Where(argument);
                    return new Mapped(Exists(), null, null);
                case nameof(Enumerable.All):
                    if (argument is null)
                        throw Refused(call, "All needs a predicate.");
                    if (Paged || distinct)
                        Wrap(keepOrderings: true);
                    Filter(ExpressionTranslator.Not(Predicate(argument)));
                    return new Mapped(ExpressionTranslator.Not(Exists()), null, null);
                case nameof(Enumerable.Contains):
                    if (element is not ScalarElement item)
                        throw Refused(call, "Contains over a sequence reads a sequence of scalars: select one first.");
                    // The item is read by the outer select, which may join for it: the two share one alias counter.
                    outer.aliases = aliases;
                    SqlExpression value = outer.Value(call.Arguments[1], parameter);
                    aliases = outer.aliases;
                    if (Paged || distinct)
                    {
                        Wrap(keepOrderings: true);
                        item = (ScalarElement)element;
                    }
                    Filter(
                        new SqlBinary(
                            SqlOperator.Equal,
                            item.Value.Sql,
                            value,
                            ScalarKind.Boolean,
                            "boolean",
                            item.Value.Sql.MayBeNull || value.MayBeNull
                        )
                    );
                    return new Mapped(Exists(), null, null);
                case nameof(Enumerable.Count) or nameof(Enumerable.LongCount):
                    if (argument is not null)
                        Where(argument);
                    Ungrouped();
                    SqlExpression count = new SqlAggregate(
                        SqlAggregateKind.Count,
                        null,
                        ScalarKind.Int64,
                        dialect.WrittenType(ScalarKind.Int64),
                        false
                    );
                    if (name == nameof(Enumerable.Count))
                        count = new SqlCast(count, dialect.WrittenType(ScalarKind.Int32), ScalarKind.Int32);
                    return Subquery(count, mayBeNull: false);
                default:
                    if (argument is not null)
                    {
                        if (distinct)
                            Wrap(keepOrderings: true);
                        element = Selected(argument);
                    }
                    if (element is not ScalarElement)
                        throw Refused(call, name + " needs a scalar: select one first.");
                    Unordered();
                    TerminalOperator terminal = name switch
                    {
                        nameof(Enumerable.Sum) => TerminalOperator.Sum,
                        nameof(Enumerable.Average) => TerminalOperator.Average,
                        nameof(Enumerable.Min) => TerminalOperator.Min,
                        _ => TerminalOperator.Max,
                    };
                    SqlAggregate aggregate = Aggregated(terminal, (ScalarElement)element, call, out _);
                    return Subquery(aggregate, mayBeNull: terminal != TerminalOperator.Sum);
            }
        }

        // A Where: a filter of the rows, or of the groups while the select is grouped, after wrapping a paged or
        // distinct select.
        private void Where(LambdaExpression filter)
        {
            if (Paged || distinct)
                Wrap(keepOrderings: true);
            Filter(Predicate(filter));
        }

        private void Filter(SqlExpression test)
        {
            if (Grouped)
                having = And(having, test);
            else
                predicate = And(predicate, test);
        }

        // The groups of a GroupBy are counted or tested as a derived table of their key columns, as the terminals over
        // the groups are; the select is then unordered.
        private void Ungrouped()
        {
            if (element is GroupingElement grouping)
            {
                element = grouping.Key;
                Wrap(keepOrderings: false);
            }
            Unordered();
        }

        private SqlExists Exists()
        {
            Ungrouped();
            return new SqlExists(Current([new SqlProjection(new SqlLiteral(SqlLiteralKind.One), null)]));
        }

        private Mapped Subquery(SqlExpression value, bool mayBeNull) =>
            new(
                new SqlScalarSubquery(Current([new SqlProjection(value, null)]), value.Kind, value.StoreType, mayBeNull),
                null,
                null
            );
    }
}
