using System.Linq.Expressions;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

internal static partial class QueryTranslator
{
    private sealed partial class Translation
    {
        // Join adds an INNER JOIN on the keys. GroupJoin reads its outer key now and translates its inner sequence at each
        // read of a group: a subquery under the key condition, or the join of a SelectMany over the groups (spec §3.6).
        private void JoinOperator(MethodCallExpression call)
        {
            if (call.Arguments.Count != 5)
                throw Overload(call);
            LambdaExpression outerKey = ArgumentLambda(call, 2, 1);
            LambdaExpression innerKey = ArgumentLambda(call, 3, 1);
            LambdaExpression result = ArgumentLambda(call, 4, 2);
            if (Paged || distinct || Grouped)
                Wrap(keepOrderings: true);
            if (call.Method.Name == nameof(Queryable.GroupJoin))
            {
                (Expression[] outerParts, _, bool composite) = KeyParts(outerKey, innerKey);
                SqlExpression[] key = [.. outerParts.Select(part => KeyValue(part, outerKey, element, composite))];
                var group = new GroupElement(call, key);
                Element grouped = Scoped(() => Selected(result), (result.Parameters[0], element), (result.Parameters[1], group));
                KeepIncluded([element], grouped, call.Method.Name);
                element = grouped;
                return;
            }
            Inner inner = InnerQuery(call.Arguments[1], correlated: false);
            SqlExpression on = KeyCondition(outerKey, innerKey, inner.Element);
            if (inner.Predicate is { } filter)
                on = And(on, filter);
            source = new SqlJoinSource(source, inner.Source, SqlJoinKind.Inner, on);
            Element joined = Scoped(
                () => Selected(result),
                (result.Parameters[0], element),
                (result.Parameters[1], inner.Element)
            );
            KeepIncluded([element, inner.Element], joined, call.Method.Name);
            element = joined;
        }

        // A single key compares with the server's equality, so NULL matches nothing as in LINQ; each member of an anonymous
        // composite key compares with C# equality, NULL matching NULL (R15).
        private SqlExpression KeyCondition(LambdaExpression outerKey, LambdaExpression innerKey, Element inner)
        {
            (Expression[] outerParts, Expression[] innerParts, bool composite) = KeyParts(outerKey, innerKey);
            SqlExpression? on = null;
            for (int i = 0; i < outerParts.Length; i++)
            {
                SqlExpression left = KeyValue(outerParts[i], outerKey, element, composite);
                SqlExpression right = KeyValue(innerParts[i], innerKey, inner, composite);
                on = And(on, KeyEqual(left, right));
            }
            return on!;
        }

        // The key condition of a GroupJoin's group: its outer key, read when the GroupJoin was applied, equal to the inner
        // key read from the inner sequence's element.
        private SqlExpression GroupCondition(GroupElement group, Element inner)
        {
            LambdaExpression outerKey = ArgumentLambda(group.Call, 2, 1);
            LambdaExpression innerKey = ArgumentLambda(group.Call, 3, 1);
            (_, Expression[] innerParts, bool composite) = KeyParts(outerKey, innerKey);
            SqlExpression? on = null;
            for (int i = 0; i < innerParts.Length; i++)
                on = And(on, KeyEqual(group.OuterKey[i], KeyValue(innerParts[i], innerKey, inner, composite)));
            return on!;
        }

        private (Expression[] Outer, Expression[] Inner, bool Composite) KeyParts(
            LambdaExpression outerKey,
            LambdaExpression innerKey
        )
        {
            bool composite =
                outerKey.Body is NewExpression { Members: not null } && innerKey.Body is NewExpression { Members: not null };
            Expression[] outerParts = composite ? [.. ((NewExpression)outerKey.Body).Arguments] : [outerKey.Body];
            Expression[] innerParts = composite ? [.. ((NewExpression)innerKey.Body).Arguments] : [innerKey.Body];
            if (outerParts.Length != innerParts.Length)
                throw Refused(innerKey, "the two keys of a join have different members.");
            return (outerParts, innerParts, composite);
        }

        private SqlExpression KeyValue(Expression part, LambdaExpression key, Element side, bool composite)
        {
            SqlExpression value = Scoped(() => Value(part, key.Parameters[0]), (key.Parameters[0], side));
            return composite ? value : value with { MayBeNull = false };
        }

        private static SqlBinary KeyEqual(SqlExpression left, SqlExpression right) =>
            new(SqlOperator.Equal, left, right, ScalarKind.Boolean, "boolean", left.MayBeNull || right.MayBeNull);

        // SelectMany joins the collection a navigation, a GroupJoin's groups or a set reaches: INNER, LEFT under
        // DefaultIfEmpty, CROSS for a set with no condition (spec §3.6).
        private void SelectMany(MethodCallExpression call)
        {
            if (call.Arguments.Count is not (2 or 3))
                throw Overload(call);
            LambdaExpression collection = ArgumentLambda(call, 1, 1);
            LambdaExpression? result = call.Arguments.Count == 3 ? ArgumentLambda(call, 2, 2) : null;
            if (Paged || distinct || Grouped)
                Wrap(keepOrderings: true);
            Expression body = collection.Body;
            bool left = false;
            if (
                body is MethodCallExpression { Method.Name: nameof(Queryable.DefaultIfEmpty), Arguments.Count: 1 } empty
                && IsSequence(empty)
            )
            {
                left = true;
                body = empty.Arguments[0];
            }
            Inner inner = RefusePaging(body)
                ? PagedInner(body, collection.Parameters[0])
                : Collection(body, collection.Parameters[0]);
            Element joined = inner.Element;
            SqlExpression? on = inner.Predicate;
            SqlJoinKind kind =
                left ? SqlJoinKind.Left
                : on is null ? SqlJoinKind.Cross
                : SqlJoinKind.Inner;
            if (left)
            {
                on ??= new SqlLiteral(SqlLiteralKind.True);
                joined = joined is EntityElement entity
                    ? entity with
                    {
                        Columns = [.. entity.Columns.Select(c => c with { MayBeNull = true })],
                        Optional = true,
                    }
                    : throw Refused(body, "DefaultIfEmpty applies only to a sequence of entities.");
            }
            source = new SqlJoinSource(source, inner.Source, kind, on);
            Element selected = result is null
                ? joined
                : Scoped(() => Selected(result), (result.Parameters[0], element), (result.Parameters[1], joined));
            KeepIncluded([element, joined], selected, call.Method.Name);
            element = selected;
        }

        // An inner sequence of a SelectMany that orders without paging is refused, as a join would lose the order; one
        // that skips or takes is numbered (spec §3.8). Returns whether it pages.
        private bool RefusePaging(Expression body)
        {
            bool orders = false;
            bool pages = false;
            for (
                Expression node = body;
                node is MethodCallExpression { Arguments.Count: > 0 } call && IsSequence(call);
                node = call.Arguments[0]
            )
            {
                switch (call.Method.Name)
                {
                    case nameof(Queryable.OrderBy)
                    or nameof(Queryable.OrderByDescending)
                    or nameof(Queryable.ThenBy)
                    or nameof(Queryable.ThenByDescending):
                        orders = true;
                        break;
                    case nameof(Queryable.Skip) or nameof(Queryable.Take):
                        pages = true;
                        break;
                    case nameof(Queryable.SkipWhile) or nameof(Queryable.TakeWhile):
                        throw Refused(body, "the inner sequence of a SelectMany cannot order, skip or take.");
                }
            }
            if (orders && !pages)
                throw Refused(body, OrderAfterSelectMany);
            return pages;
        }

        // A paged inner of a SelectMany: over a collection or skip navigation of the outer element, the numbered
        // builder's derived table joined on the owner's key with the page in the ON; an uncorrelated sequence is wrapped
        // and cross joined. A step or a sequence that reads the outer row needs LATERAL.
        private Inner PagedInner(Expression body, ParameterExpression owner)
        {
            SequenceSteps steps = SequenceSteps.Read(body, out Expression start, sensitive);
            var outer = new ParameterFinder([owner, .. scope.Keys]);
            if (start is MemberExpression { Expression: { } path } member && Resolve(path, owner) is EntityElement entity)
            {
                RuntimeNavigation? navigation = entity.Type.FindNavigation(member.Member.Name) is { IsCollection: true } found
                    ? found
                    : null;
                RuntimeSkipNavigation? skip = navigation is null
                    ? entity.Type.SkipNavigations.FirstOrDefault(candidate => candidate.Name == member.Member.Name)
                    : null;
                if (navigation is not null || skip is not null)
                {
                    if (ReadsOuter(steps, outer))
                        throw Refused(body, NeedsLateral);
                    if (steps.Selector is not null)
                        throw Refused(body, "a paged SelectMany inner selects its element in the SelectMany's result selector.");
                    return NavigationNumbered(entity, navigation, skip, steps, [], out _);
                }
            }
            if (outer.Finds(body))
                throw Refused(body, NeedsLateral);
            return Scoped(() => InnerQuery(body, correlated: false), (owner, element));
        }

        private static bool ReadsOuter(SequenceSteps steps, ParameterFinder outer) =>
            steps.Filters.Any(filter => outer.Finds(filter.Body))
            || steps.Orderings.Any(ordering => outer.Finds(ordering.Key.Body))
            || (steps.Skip is { } skip && outer.Finds(skip))
            || (steps.Take is { } take && outer.Finds(take))
            || (steps.Selector is { } selector && outer.Finds(selector.Body));

        // The collection of a SelectMany: a collection or skip navigation of an entity, or a GroupJoin's groups, each
        // filtered by Where only; otherwise a set slot composed with operators, read by a translation of its own.
        private Inner Collection(Expression body, ParameterExpression owner)
        {
            Expression node = body;
            List<LambdaExpression> filters = [];
            while (
                node is MethodCallExpression { Method.Name: nameof(Queryable.Where), Arguments.Count: 2 } where
                && IsSequence(where)
                && StripQuotes(where.Arguments[1]) is LambdaExpression { Parameters.Count: 1 } filter
            )
            {
                filters.Insert(0, filter);
                node = where.Arguments[0];
            }
            Expression root = body;
            while (root is MethodCallExpression { Arguments.Count: > 0 } call && IsSequence(call))
                root = call.Arguments[0];

            Inner? reached = null;
            if (root is MemberExpression { Expression: { } path } member && Resolve(path, owner) is EntityElement entity)
            {
                if (entity.Type.FindNavigation(member.Member.Name) is { IsCollection: true } navigation)
                    reached = NavigationInner(entity, navigation);
                else if (entity.Type.SkipNavigations.FirstOrDefault(skip => skip.Name == member.Member.Name) is { } skip)
                    reached = SkipInner(entity, skip);
            }
            else if (Resolve(root, owner) is GroupElement group)
            {
                Inner inner = InnerQuery(group.Call.Arguments[1], correlated: false);
                SqlExpression condition = GroupCondition(group, inner.Element);
                if (inner.Predicate is { } filter)
                    condition = And(condition, filter);
                reached = inner with { Predicate = condition };
            }

            if (reached is null)
            {
                bool correlated = new ParameterFinder([owner, .. scope.Keys]).Finds(body);
                return Scoped(() => InnerQuery(body, correlated), (owner, element));
            }
            if (node != root)
                throw Refused(body, "a SelectMany over a navigation composes only Where and DefaultIfEmpty.");
            SqlExpression? on = reached.Predicate;
            foreach (LambdaExpression filter in filters)
                on = And(on, Scoped(() => Predicate(filter), (owner, element), (filter.Parameters[0], reached.Element)));
            return reached with { Predicate = on };
        }

        // A collection navigation joins its target on the owner's key.
        private Inner NavigationInner(EntityElement owner, RuntimeNavigation navigation)
        {
            RuntimeForeignKey key = navigation.ForeignKey!;
            bool onDependent = ReferenceEquals(key.DependentToPrincipal, navigation);
            string alias = "t" + ++aliases;
            EntityElement target = TableElement(navigation.TargetType, alias, optional: false);
            SqlExpression on = onDependent
                ? KeyEquality(owner, key.Properties, target, key.PrincipalKey.Properties)
                : KeyEquality(owner, key.PrincipalKey.Properties, target, key.Properties);
            return new Inner(new SqlTableSource(TableOf(navigation.TargetType), alias), target, on);
        }

        // A skip navigation joins the join table and its target as one nested join, so a LEFT JOIN keeps a row with no
        // target whole.
        private Inner SkipInner(EntityElement owner, RuntimeSkipNavigation skip) => SkipInner(owner, skip, out _);

        private Inner SkipInner(EntityElement owner, RuntimeSkipNavigation skip, out EntityElement row) =>
            SkipInner(
                [.. skip.ForeignKey.PrincipalKey.Properties.Select(property => owner.Columns[property.Index])],
                skip,
                out row
            );

        // The same join for an owner known by its key columns only.
        private Inner SkipInner(SqlExpression[] owner, RuntimeSkipNavigation skip, out EntityElement row)
        {
            string rowAlias = "t" + ++aliases;
            string targetAlias = "t" + ++aliases;
            row = TableElement(skip.JoinType, rowAlias, optional: false);
            EntityElement target = TableElement(skip.TargetType, targetAlias, optional: false);
            RuntimeForeignKey inverse = skip.InverseForeignKey;
            var pair = new SqlJoinSource(
                new SqlTableSource(TableOf(skip.JoinType), rowAlias),
                new SqlTableSource(TableOf(skip.TargetType), targetAlias),
                SqlJoinKind.Inner,
                KeyEquality(row, inverse.Properties, target, inverse.PrincipalKey.Properties)
            );
            EntityElement joinRow = row;
            SqlExpression on = Equalities(
                owner,
                [.. skip.ForeignKey.Properties.Select(property => joinRow.Columns[property.Index])]
            );
            return new Inner(pair, target, on);
        }

        // Equal keys match and NULL matches nothing: the server's plain equality.
        private static SqlExpression KeyEquality(
            EntityElement owner,
            IReadOnlyList<RuntimeProperty> ownerKey,
            EntityElement target,
            IReadOnlyList<RuntimeProperty> targetKey
        )
        {
            SqlExpression? on = null;
            for (int i = 0; i < ownerKey.Count; i++)
            {
                var equal = new SqlBinary(
                    SqlOperator.Equal,
                    owner.Columns[ownerKey[i].Index] with
                    {
                        MayBeNull = false,
                    },
                    target.Columns[targetKey[i].Index] with
                    {
                        MayBeNull = false,
                    },
                    ScalarKind.Boolean,
                    "boolean",
                    false
                );
                on = And(on, equal);
            }
            return on!;
        }

        // An inner sequence read by a translation of its own, sharing the aliases, parameters and set slots: a table
        // and its Where predicate, or a derived table when it pages, is distinct or is grouped. A correlated inner
        // cannot be one.
        private Inner InnerQuery(Expression tree, bool correlated)
        {
            var inner = new Translation(model, rowTypes, dialect, expressions, sensitive)
            {
                ignoreIncludes = ignoreIncludes,
                aliases = aliases + 1,
                scope = new(scope),
                setSlots = setSlots,
            };
            inner.Apply(tree);
            if (inner.element is GroupingElement grouping)
                throw Refused(grouping.Source, GroupNeedsSelect);
            if (inner.Paged || inner.distinct || inner.Grouped)
            {
                if (correlated)
                    throw Refused(tree, "a correlated inner sequence composes only Where and Select.");
                inner.Wrap(keepOrderings: false);
            }
            aliases = inner.aliases;
            pagingWarning ??= inner.pagingWarning;
            return new Inner(inner.source, inner.element, inner.predicate);
        }

        // A reference navigation joins its target once per select: INNER when the relationship is required, the
        // navigation is on the dependent and its owner is always there; LEFT otherwise, and then every column the
        // target reads may be NULL.
        private EntityElement Join(EntityElement owner, RuntimeNavigation navigation)
        {
            if (joins.TryGetValue((owner.Columns, navigation), out EntityElement? known))
                return known;
            RuntimeForeignKey key = navigation.ForeignKey!;
            bool onDependent = ReferenceEquals(key.DependentToPrincipal, navigation);
            IReadOnlyList<RuntimeProperty> ownerKey = onDependent ? key.Properties : key.PrincipalKey.Properties;
            IReadOnlyList<RuntimeProperty> targetKey = onDependent ? key.PrincipalKey.Properties : key.Properties;
            bool optional = !(key.IsRequired && onDependent) || owner.Optional;
            RuntimeEntityType target = navigation.TargetType;
            string alias = "t" + ++aliases;
            EntityElement joined = TableElement(target, alias, optional);
            SqlExpression on = KeyEquality(owner, ownerKey, joined, targetKey);
            SqlJoinKind kind = optional ? SqlJoinKind.Left : SqlJoinKind.Inner;
            source = new SqlJoinSource(source, new SqlTableSource(TableOf(target), alias), kind, on);
            joins[(owner.Columns, navigation)] = joined;
            return joined;
        }
    }
}
