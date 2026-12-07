using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

internal static partial class QueryTranslator
{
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
                or nameof(Enumerable.Average)
                or nameof(Enumerable.First)
                or nameof(Enumerable.FirstOrDefault)
                or nameof(Enumerable.Single)
                or nameof(Enumerable.SingleOrDefault);

    // A collection's own Contains (List<T>.Contains on a collection navigation), read as Enumerable.Contains.
    private static bool IsOwnContains(MethodCallExpression call) =>
        call is { Method: { Name: nameof(Enumerable.Contains), IsStatic: false }, Object: { } receiver, Arguments.Count: 1 }
        && receiver.Type != typeof(string)
        && typeof(IEnumerable).IsAssignableFrom(receiver.Type);

    // First, FirstOrDefault, Single or SingleOrDefault: one element of the sequence, read as a value.
    private static bool IsElement(MethodCallExpression call) =>
        call.Method.Name
            is nameof(Enumerable.First)
                or nameof(Enumerable.FirstOrDefault)
                or nameof(Enumerable.Single)
                or nameof(Enumerable.SingleOrDefault);

    private sealed partial class Translation
    {
        // A call that reduces a sequence of this query to one value (spec §3.6 "Expression positions"): EXISTS, NOT
        // EXISTS or a scalar subquery over a nested translation of the sequence; for one element, also the members read
        // from it (s.First().Customer.Name). Null when the call reads no sequence of this query, such as Contains over an
        // array value.
        private Mapped? BindSequence(Expression node, ParameterExpression parameter)
        {
            // A collection navigation's own Contains (List<T>.Contains) reads the sequence as Enumerable.Contains does.
            if (
                node is MethodCallExpression { Object: { } receiver, Arguments: [var item] } own
                && IsOwnContains(own)
                && Sequence(receiver, parameter) is { } collection
            )
            {
                try
                {
                    return collection.Contains(own, item, this, parameter);
                }
                finally
                {
                    aliases = collection.aliases;
                    pagingWarning ??= collection.pagingWarning;
                }
            }
            List<MemberInfo> members = [];
            Expression at = node;
            while (at is MemberExpression { Expression: { } owner } member)
            {
                members.Add(member.Member);
                at = owner;
            }
            if (at is not MethodCallExpression call || !IsReduction(call) || (members.Count > 0 && !IsElement(call)))
                return null;
            Translation? nested = Sequence(call.Arguments[0], parameter);
            if (nested is null)
                return null;
            members.Reverse();
            try
            {
                return nested.Reduce(call, this, parameter, members);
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
            Element? started = at is ParameterExpression || reached is NewElement ? Resolve(at, parameter) : null;
            if (started is CollectionElement)
                throw Refused(at, FilterBeforeSelect);
            var group = started as GroupElement;
            var grouping = started as GroupingElement;
            if (grouping is not null)
                ReadGroup(grouping, at);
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
                case not null when group is not null:
                    nested.aliases = aliases + 1;
                    nested.GroupStart(group);
                    break;
                case not null when grouping is not null:
                    nested.aliases = aliases + 1;
                    nested.GroupingStart(grouping);
                    break;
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

        // A GroupJoin's group (spec §3.6 "A standalone GroupJoin"): its inner sequence translated again, under aliases of
        // its own, and filtered by the key condition, which the subquery writes with its own column first.
        private void GroupStart(GroupElement group)
        {
            Apply(group.Call.Arguments[1]);
            if (Paged || distinct)
                Wrap(keepOrderings: true);
            SqlExpression on = Correlation(GroupCondition(group, element));
            if (Grouped)
                having = And(having, on);
            else
                predicate = predicate is null ? on : And(on, predicate);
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

        // Contains: EXISTS of an element equal to the item, which the outer select reads (and may join for: the two share
        // one alias counter); an entity element is compared by key (spec §3.10).
        private Mapped Contains(MethodCallExpression call, Expression item, Translation outer, ParameterExpression parameter)
        {
            if (element is EntityElement)
            {
                Expression value = Unboxed(item);
                RuntimeEntityType type = outer.ComparedType(call, ((EntityElement)element).Type, value);
                outer.aliases = aliases;
                SqlExpression[]? itemKey =
                    value is SlotExpression slot && expressions.IsNull(slot) ? null : outer.KeyOf(value, type, parameter);
                aliases = outer.aliases;
                if (Paged || distinct)
                    Wrap(keepOrderings: true);
                SqlExpression[] key = [.. type.Key!.Properties.Select(p => ((EntityElement)element).Columns[p.Index])];
                Filter(itemKey is null ? NullTest(key, absent: true) : KeyComparison(key, itemKey, equal: true));
                return new Mapped(Exists(), null, null);
            }
            if (element is not ScalarElement scalar)
                throw Refused(call, "Contains over a sequence reads a sequence of scalars: select one first.");
            outer.aliases = aliases;
            SqlExpression read = outer.Value(item, parameter);
            aliases = outer.aliases;
            if (Paged || distinct)
            {
                Wrap(keepOrderings: true);
                scalar = (ScalarElement)element;
            }
            Filter(
                new SqlBinary(
                    SqlOperator.Equal,
                    scalar.Value.Sql,
                    read,
                    ScalarKind.Boolean,
                    "boolean",
                    scalar.Value.Sql.MayBeNull || read.MayBeNull
                )
            );
            return new Mapped(Exists(), null, null);
        }

        // The value the reducing call makes of this nested translation's sequence; outer translates Contains' item.
        private Mapped Reduce(
            MethodCallExpression call,
            Translation outer,
            ParameterExpression parameter,
            IReadOnlyList<MemberInfo> members
        )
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
                    return Contains(call, call.Arguments[1], outer, parameter);
                case nameof(Enumerable.First)
                or nameof(Enumerable.FirstOrDefault)
                or nameof(Enumerable.Single)
                or nameof(Enumerable.SingleOrDefault):
                    if (argument is not null)
                        Where(argument);
                    return OneElement(call, members);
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

        // One element as a value (spec §3.6, decision 11): the members read from it are read inside the subquery, whose
        // value must then be a scalar. First takes the first row in the sequence's order; Single has no LIMIT, so a second
        // row fails the statement. An OrDefault of a non-nullable number or bool coalesces to its default, of another
        // non-nullable value type is refused (M10).
        private Mapped OneElement(MethodCallExpression call, IReadOnlyList<MemberInfo> members)
        {
            string name = call.Method.Name;
            if (members.Count > 0)
            {
                if (distinct)
                    Wrap(keepOrderings: true);
                ParameterExpression read = Expression.Parameter(call.Type, "e");
                Expression body = read;
                foreach (MemberInfo member in members)
                    body = Expression.MakeMemberAccess(body, member);
                element = Build(body, read);
            }
            if (element is not ScalarElement)
                throw Refused(call, name + " of an entity is read through one of its members, such as First().Total.");
            if (name is nameof(Enumerable.Single) or nameof(Enumerable.SingleOrDefault))
            {
                if (Paged)
                    Wrap(keepOrderings: false);
                else
                    orderings = [];
            }
            else
            {
                if (limit is not null)
                    Wrap(keepOrderings: true);
                limit = new SqlLiteral(SqlLiteralKind.One);
            }
            var item = (ScalarElement)element;
            SqlExpression value = Subquery(item.Value.Sql, mayBeNull: true).Sql;
            Type type = call.Type;
            if (
                members.Count == 0
                && name is nameof(Enumerable.FirstOrDefault) or nameof(Enumerable.SingleOrDefault)
                && type.IsValueType
                && Nullable.GetUnderlyingType(type) is null
            )
            {
                SqlLiteralKind fallback = item.Value.EnumType is null
                    ? value.Kind switch
                    {
                        ScalarKind.Boolean => SqlLiteralKind.False,
                        ScalarKind.Int16
                        or ScalarKind.Int32
                        or ScalarKind.Int64
                        or ScalarKind.Single
                        or ScalarKind.Double
                        or ScalarKind.Decimal => SqlLiteralKind.Zero,
                        _ => SqlLiteralKind.Null,
                    }
                    : SqlLiteralKind.Null;
                if (fallback == SqlLiteralKind.Null)
                {
                    throw Refused(
                        call,
                        $"{name} of a non-nullable {QueryPrinter.TypeName(type)} has no SQL default; select its nullable form, for example (Guid?)o.Id."
                    );
                }
                value = new SqlCoalesce([value, new SqlLiteral(fallback)], value.Kind, value.StoreType, false);
            }
            return item.Value with { Sql = value };
        }

        // A Where: a filter of the rows, or of the groups while the select is grouped, after wrapping a paged or
        // distinct select.
        private void Where(LambdaExpression filter)
        {
            if (Paged || distinct)
                Wrap(keepOrderings: true);
            WrapForSubquery(filter);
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
