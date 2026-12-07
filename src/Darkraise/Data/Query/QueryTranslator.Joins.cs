using System.Linq.Expressions;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

internal static partial class QueryTranslator
{
    private sealed partial class Translation
    {
        // Join adds an INNER JOIN on the keys; GroupJoin keeps the same join as a group for the next SelectMany.
        private void JoinOperator(MethodCallExpression call)
        {
            if (call.Arguments.Count != 5)
                throw Overload(call);
            LambdaExpression outerKey = ArgumentLambda(call, 2, 1);
            LambdaExpression innerKey = ArgumentLambda(call, 3, 1);
            LambdaExpression result = ArgumentLambda(call, 4, 2);
            if (Paged || distinct || Grouped)
                Wrap(keepOrderings: true);
            Inner inner = InnerQuery(call.Arguments[1], correlated: false, setRoots);
            SqlExpression on = KeyCondition(outerKey, innerKey, inner.Element);
            if (inner.Predicate is { } filter)
                on = And(on, filter);
            if (call.Method.Name == nameof(Queryable.GroupJoin))
            {
                pendingGroup = new GroupElement(inner.Source, inner.Element, on, call);
                Element grouped = Scoped(
                    () => Selected(result),
                    (result.Parameters[0], element),
                    (result.Parameters[1], pendingGroup)
                );
                KeepIncluded([element, inner.Element], grouped, call.Method.Name);
                element = grouped;
                return;
            }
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
            bool composite =
                outerKey.Body is NewExpression { Members: not null } && innerKey.Body is NewExpression { Members: not null };
            Expression[] outerParts = composite ? [.. ((NewExpression)outerKey.Body).Arguments] : [outerKey.Body];
            Expression[] innerParts = composite ? [.. ((NewExpression)innerKey.Body).Arguments] : [innerKey.Body];
            if (outerParts.Length != innerParts.Length)
                throw Refused(innerKey, "the two keys of a join have different members.");
            SqlExpression? on = null;
            for (int i = 0; i < outerParts.Length; i++)
            {
                SqlExpression left = Scoped(
                    () => Value(outerParts[i], outerKey.Parameters[0]),
                    (outerKey.Parameters[0], element)
                );
                SqlExpression right = Scoped(() => Value(innerParts[i], innerKey.Parameters[0]), (innerKey.Parameters[0], inner));
                if (!composite)
                {
                    left = left with { MayBeNull = false };
                    right = right with { MayBeNull = false };
                }
                var equal = new SqlBinary(
                    SqlOperator.Equal,
                    left,
                    right,
                    ScalarKind.Boolean,
                    "boolean",
                    left.MayBeNull || right.MayBeNull
                );
                on = And(on, equal);
            }
            return on!;
        }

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
            RefusePaging(body);
            Inner inner = Collection(body, collection.Parameters[0]);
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
            if (pendingGroup is { } group)
                throw Refused(group.Call, GroupJoinAlone);
        }

        // An inner sequence of a SelectMany never orders, skips or takes: a join would lose it.
        private void RefusePaging(Expression body)
        {
            for (
                Expression node = body;
                node is MethodCallExpression { Arguments.Count: > 0 } call && IsSequence(call);
                node = call.Arguments[0]
            )
            {
                if (
                    call.Method.Name
                    is nameof(Queryable.OrderBy)
                        or nameof(Queryable.OrderByDescending)
                        or nameof(Queryable.ThenBy)
                        or nameof(Queryable.ThenByDescending)
                        or nameof(Queryable.Skip)
                        or nameof(Queryable.Take)
                        or nameof(Queryable.SkipWhile)
                        or nameof(Queryable.TakeWhile)
                )
                {
                    throw Refused(body, "the inner sequence of a SelectMany cannot order, skip or take.");
                }
            }
        }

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
                pendingGroup = null;
                reached = new Inner(group.Source, group.Inner, group.On);
            }

            if (reached is null)
            {
                bool correlated = new ParameterFinder([owner, .. scope.Keys]).Finds(body);
                return Scoped(() => InnerQuery(body, correlated, setRoot: true), (owner, element));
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

        private Inner SkipInner(EntityElement owner, RuntimeSkipNavigation skip, out EntityElement row)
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
            SqlExpression on = KeyEquality(owner, skip.ForeignKey.PrincipalKey.Properties, row, skip.ForeignKey.Properties);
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
        private Inner InnerQuery(Expression tree, bool correlated, bool setRoot)
        {
            var inner = new Translation(model, rowTypes, dialect, expressions, sensitive)
            {
                ignoreIncludes = ignoreIncludes,
                aliases = aliases + 1,
                scope = new(scope),
                setSlots = setSlots,
                setRoots = setRoot,
            };
            inner.Apply(tree);
            if (inner.pendingGroup is { } group)
                throw Refused(group.Call, GroupJoinAlone);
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
