using System.Linq.Expressions;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

internal static partial class QueryTranslator
{
    private sealed partial class Translation
    {
        // An include attaches its tree to the entity the query returns at that point; the tree is translated by the
        // entity terminals and dropped by the scalar ones.
        private void Include(MethodCallExpression call)
        {
            if (element is not EntityElement entity)
                throw Refused(call, "Include applies to a query whose element is an entity.");
            IncludeNode root = entity.Includes ?? IncludeNode.Root(entity.Type);
            lastInclude = IncludeTree.Apply(root, lastInclude, call, sensitive);
            if (entity.Includes is null)
                element = entity with { Includes = root };
        }

        // A Select, a Join or a SelectMany keeps an included entity in its result, alone or inside a projection, or the
        // include has nothing to load into (spec §3.7, decision 16). The scalar terminals ignore includes.
        private void KeepIncluded(IEnumerable<Element> before, Element after, string operation)
        {
            if (ignoreIncludes)
                return;
            List<IncludeNode> kept = [.. Entities(after).Select(entity => entity.Includes).OfType<IncludeNode>()];
            foreach (EntityElement entity in before.SelectMany(Entities))
            {
                if (entity.Includes is { } tree && !kept.Any(node => ReferenceEquals(node, tree)))
                {
                    throw new NotSupportedException(
                        $"Include applies to the entity the query returns; the {operation} drops {tree.Children[0].Path}."
                    );
                }
            }
        }

        private static IEnumerable<EntityElement> Entities(Element element) =>
            element switch
            {
                EntityElement entity => [entity],
                NewElement creation =>
                [
                    .. creation.Arguments.SelectMany(Entities),
                    .. creation.Bindings.SelectMany(binding => Entities(binding.Value)),
                ],
                _ => [],
            };

        // The includes of every entity of the result joined into the select (spec §3.7). The entity the query returns alone
        // orders its rows by its key, then each collection's key, so that one entity's rows are consecutive; an entity
        // inside a projection includes references only.
        private Element Included(Element result, List<SqlOrdering> keys, bool top)
        {
            switch (result)
            {
                case EntityElement { Includes: { Children.Count: > 0 } tree } entity:
                    bool collects = Collects(tree);
                    if (collects && !top)
                    {
                        throw new NotSupportedException(
                            "Include of a collection applies to the entity the query returns alone; "
                                + CollectionPaths(tree)[0]
                                + " is included with an entity inside a projection."
                        );
                    }
                    if (collects)
                        keys.AddRange(KeyOrdering(entity));
                    if (!splitSet && !SplitDefaulted)
                        includeWarning ??= MultipleCollections(tree);
                    return Joined(entity, tree, keys);
                case NewElement creation:
                    return creation with
                    {
                        Arguments = [.. creation.Arguments.Select(argument => Included(argument, keys, top: false))],
                        Bindings =
                        [
                            .. creation.Bindings.Select(binding => (binding.Property, Included(binding.Value, keys, top: false))),
                        ],
                    };
                default:
                    return result;
            }
        }

        // The joins of a node's includes: a reference by the navigation-access join, a collection by a LEFT JOIN to its
        // dependents, a skip navigation by a LEFT JOIN to the nested join of the join table and the target.
        // A split query's statements join the references only: each collection is a statement of its own.
        private EntityElement Joined(EntityElement owner, IncludeNode node, List<SqlOrdering> keys, bool collections = true)
        {
            List<IncludedElement> included = [];
            foreach (IncludeNode child in node.Children)
            {
                EntityElement target;
                EntityElement? row = null;
                if (child.IsCollection && !collections)
                    continue;
                if (child.IsCollection)
                    target = Collection(owner, child, keys, SqlJoinKind.Left, out row);
                else
                    target = Join(owner, child.Navigation!);
                included.Add(new IncludedElement(child, Joined(target, child, keys, collections), row));
            }
            return owner with { Included = included };
        }

        // A collection's dependents joined to their owner, with the join row a skip navigation crosses; a LEFT JOIN keeps an
        // owner with none. The collection's orderings, then its key, are added to the keys.
        private EntityElement Collection(
            EntityElement owner,
            IncludeNode child,
            List<SqlOrdering> keys,
            SqlJoinKind kind,
            out EntityElement? row
        )
        {
            row = null;
            Inner inner;
            if (child.Filter.Count > 0)
            {
                inner = Filtered(owner, child, keys, out row);
            }
            else if (child.SkipNavigation is { } skip)
            {
                inner = SkipInner(owner, skip, out EntityElement crossed);
                row = crossed;
            }
            else
            {
                inner = NavigationInner(owner, child.Navigation!);
            }
            source = new SqlJoinSource(source, inner.Source, kind, inner.Predicate);
            var target = (EntityElement)inner.Element;
            if (child.Filter.Count == 0)
                keys.AddRange(KeyOrdering(target));
            if (kind != SqlJoinKind.Left)
                return target;
            row = row is null ? null : Absent(row);
            return Absent(target);
        }

        // The entities with their reference includes, then one statement per collection include in tree order: the root
        // query (a derived table when it pages or is distinct) joined along the include path to the collection, each row
        // led by its owner's key and ordered by the root key and each collection level's key (spec §3.8). A page is
        // ordered by the root key last, so that every statement reads the same roots.
        private TranslatedQuery SplitResult(EntityElement root, IncludeNode tree)
        {
            if (Paged)
                orderings = Merged(orderings, [.. KeyOrdering(root)]);
            State entities = Save();
            List<SqlOrdering> keys = [.. KeyOrdering(root)];
            EntityElement shaped = Joined(root, tree, keys, collections: false);
            orderings = Merged(orderings, keys);
            int next = 0;
            ProjectionPlan plan = Plan(shaped, ref next);
            SelectExpression first = Current([.. Expressions(shaped).Select(item => new SqlProjection(item, null))]);

            Restore(entities);
            if (Paged || distinct)
                Wrap(keepOrderings: true);
            var wrapped = (EntityElement)element;
            State common = Save();
            List<(SelectExpression, SplitPlan)> statements = [];
            foreach ((IncludeNode owner, IReadOnlyList<IncludeNode> path) in SplitPaths(tree, []))
            {
                Restore(common);
                statements.Add(SplitStatement(wrapped, owner, path));
            }
            // The split run reads its rows by position, so a raw text must be a derived table whose columns are named here.
            composed |= entities.Source is SqlRawSource;
            return Done(first, plan) with { Split = new SplitTranslation(tree, statements) };
        }

        // The collection at the end of the path: the joins of the path's references and collections, the owner's key,
        // then the collection's entity with its references and the join row a skip navigation crosses.
        private (SelectExpression, SplitPlan) SplitStatement(
            EntityElement root,
            IncludeNode owner,
            IReadOnlyList<IncludeNode> path
        )
        {
            List<SqlOrdering> keys = [.. KeyOrdering(root)];
            EntityElement current = root;
            for (int i = 0; i < path.Count - 1; i++)
            {
                current = path[i].IsCollection
                    ? Collection(current, path[i], keys, SqlJoinKind.Inner, out _)
                    : Join(current, path[i].Navigation!);
            }
            IncludeNode node = path[^1];
            SqlExpression[] ownerKey =
            [
                .. current.Type.RequiredKey.Properties.Select(property => current.Columns[property.Index]),
            ];
            EntityElement target = Collection(current, node, keys, SqlJoinKind.Inner, out EntityElement? row);
            EntityElement shaped = Joined(target, node, keys, collections: false);
            orderings = Merged(orderings, keys);
            SqlExpression[] items = [.. ownerKey, .. Expressions(shaped), .. row?.Columns ?? []];
            SelectExpression select = Current([.. items.Select(item => new SqlProjection(item, null))]);

            int[] keyOrdinals = new int[current.Type.Properties.Count];
            for (int i = 0; i < ownerKey.Length; i++)
                keyOrdinals[current.Type.RequiredKey.Properties[i].Index] = i;
            int next = ownerKey.Length;
            EntityProjection targetPlan = EntityPlan(shaped, ref next);
            EntityProjection? rowPlan = row is null
                ? null
                : new EntityProjection(row.Type, [.. Enumerable.Range(next, row.Columns.Length)], row.Type.DisplayName);
            var include = new IncludePlan(node, targetPlan, rowPlan, InternalEntry.LoadedSlot(current.Type, node.Name));
            var plan = new SplitPlan(owner, new EntityProjection(current.Type, keyOrdinals, current.Type.DisplayName), include);
            return (NullSemantics.Rewrite(select), plan);
        }

        // Each collection include under node, in tree order, with the node whose entities own it and its path from the root.
        private static IEnumerable<(IncludeNode Owner, IReadOnlyList<IncludeNode> Path)> SplitPaths(
            IncludeNode node,
            IReadOnlyList<IncludeNode> path
        )
        {
            foreach (IncludeNode child in node.Children)
            {
                IReadOnlyList<IncludeNode> reached = [.. path, child];
                if (child.IsCollection)
                    yield return (node, reached);
                foreach ((IncludeNode Owner, IReadOnlyList<IncludeNode> Path) nested in SplitPaths(child, reached))
                    yield return nested;
            }
        }

        // A filtered collection is the numbered builder's derived table of its dependents, joined on the owner's key
        // (spec §3.7, decision 14). The filter's orderings order the collection ahead of the key.
        private Inner Filtered(EntityElement owner, IncludeNode child, List<SqlOrdering> keys, out EntityElement? row) =>
            NavigationNumbered(
                owner,
                child.Navigation,
                child.SkipNavigation,
                SequenceSteps.OfFilter(child.Filter),
                keys,
                out row
            );

        // The derived table of a collection or skip navigation's targets under the steps, joined on the owner's key; a
        // skip navigation's join row is in the table too, and partitions it.
        private Inner NavigationNumbered(
            EntityElement owner,
            RuntimeNavigation? navigation,
            RuntimeSkipNavigation? skip,
            SequenceSteps steps,
            List<SqlOrdering> keys,
            out EntityElement? row
        )
        {
            IReadOnlyList<RuntimeProperty> ownerKey =
                skip?.ForeignKey.PrincipalKey.Properties ?? navigation!.ForeignKey!.PrincipalKey.Properties;
            return NavigationNumbered(
                [.. ownerKey.Select(property => owner.Columns[property.Index])],
                navigation,
                skip,
                steps,
                keys,
                out row,
                out _,
                single: false
            );
        }

        // The same table for an owner known by its key columns; identity receives the columns that tell the table's
        // rows apart within one owner, and single numbers it for the one element First reads.
        private Inner NavigationNumbered(
            SqlExpression[] owner,
            RuntimeNavigation? navigation,
            RuntimeSkipNavigation? skip,
            SequenceSteps steps,
            List<SqlOrdering> keys,
            out EntityElement? row,
            out SqlExpression[] identity,
            bool single
        )
        {
            RuntimeEntityType targetType = skip?.TargetType ?? navigation!.TargetType;
            IReadOnlyList<RuntimeProperty> dependentKey = skip?.ForeignKey.Properties ?? navigation!.ForeignKey!.Properties;
            EntityElement? crossed = null;
            Inner numbered = Numbered(
                steps,
                inner =>
                {
                    inner.rootType = targetType.ClrType;
                    inner.entityType = targetType;
                    if (skip is not null)
                    {
                        Inner pair = inner.SkipInner(owner, skip, out EntityElement joinRow);
                        crossed = joinRow;
                        inner.source = pair.Source;
                        return (pair.Element, joinRow);
                    }
                    string table = "t" + ++inner.aliases;
                    inner.source = new SqlTableSource(TableOf(targetType), table);
                    return (TableElement(targetType, table, optional: false), null);
                },
                dependents =>
                    [.. dependentKey.Select(property => (crossed ?? (EntityElement)dependents).Columns[property.Index])],
                keys,
                out row,
                out SqlExpression[] partitioned,
                out identity,
                single
            );
            SqlExpression on = Equalities(owner, partitioned);
            return numbered with { Predicate = numbered.Predicate is { } kept ? And(on, kept) : on };
        }

        // The one builder of a numbered derived table (spec §3.8): start positions a nested translation on the
        // sequence's rows (an entity element, and a join row when it crosses one); the steps' filters, orderings and
        // selector apply inside it, so a reference navigation a step reads joins there; when the steps page, each row is
        // numbered within the partition by the orderings, then the entity's key. The Inner's predicate keeps the page,
        // and keys receives the orderings, then the key, over the derived table's columns. Numbered: every row is
        // numbered, and the number is the row's identity and its key, for rows with no key of their own (a group's).
        private Inner Numbered(
            SequenceSteps steps,
            Func<Translation, (Element Element, EntityElement? Row)> start,
            Func<Element, IReadOnlyList<SqlExpression>> partition,
            List<SqlOrdering> keys,
            out EntityElement? row,
            out SqlExpression[] partitioned,
            out SqlExpression[] identity,
            bool single = false,
            bool numbered = false
        )
        {
            var inner = new Translation(model, rowTypes, dialect, expressions, sensitive)
            {
                ignoreIncludes = true,
                aliases = aliases,
            };
            (Element dependents, EntityElement? crossed) = start(inner);
            inner.element = dependents;
            foreach (LambdaExpression filter in steps.Filters)
                inner.predicate = And(inner.predicate, inner.Predicate(filter));
            foreach ((LambdaExpression key, bool descending) in steps.Orderings)
                inner.orderings.Add(new SqlOrdering(inner.Body(key).Sql, descending));
            if (steps.Skip is { } skip)
                inner.offset = inner.Count(skip);
            if (steps.Take is { } take)
                inner.limit = inner.Count(take);
            Element shaped = steps.Selector is { } selector ? inner.Selected(selector) : dependents;

            string alias = "t" + ++inner.aliases;
            List<SqlProjection> projection = [];
            Dictionary<SqlExpression, SqlColumnRef> columns = [];
            SqlColumnRef Column(SqlExpression expression, string? name = null)
            {
                name ??= "c" + projection.Count;
                projection.Add(new SqlProjection(expression, name));
                var column = new SqlColumnRef(alias, name, expression.Kind, expression.StoreType, expression.MayBeNull)
                {
                    Collation = (expression as SqlColumnRef)?.Collation,
                };
                columns.TryAdd(expression, column);
                return column;
            }
            SqlColumnRef Known(SqlExpression expression) =>
                columns.TryGetValue(expression, out SqlColumnRef? known) ? known : Column(expression);

            SqlExpression[] mapped =
            [
                .. Expressions(shaped).Select(column => Column(column)),
                .. (crossed?.Columns ?? []).Select(column => Column(column)),
            ];
            List<SqlOrdering> ordered =
            [
                .. inner.orderings.Select(ordering => new SqlOrdering(Known(ordering.Expression), ordering.Descending)),
            ];
            List<SqlOrdering> own = dependents is EntityElement entity ? [.. KeyOrdering(entity)] : [];
            List<SqlOrdering> byKey =
                shaped == dependents
                    ? []
                    : [.. own.Select(ordering => new SqlOrdering(Known(ordering.Expression), ordering.Descending))];
            partitioned = [.. partition(dependents).Select(Known)];

            SqlExpression? kept = null;
            bool limited = inner.limit is not null;
            if (single && !limited)
                inner.limit = new SqlLiteral(SqlLiteralKind.One);
            SqlColumnRef? rowNumber = null;
            if (numbered || inner.limit is not null || inner.offset is not null)
            {
                SqlColumnRef number = Column(new SqlRowNumber(partition(dependents), [.. inner.orderings, .. own]), "rn");
                rowNumber = number;
                if (inner.offset is { } skipped)
                    kept = Compare(SqlOperator.Greater, number, skipped);
                if (inner.limit is { } taken)
                {
                    SqlExpression last = inner.offset is { } before
                        ? new SqlBinary(SqlOperator.Add, before, taken, taken.Kind, taken.StoreType, false)
                        : taken;
                    kept = And(kept, Compare(SqlOperator.LessOrEqual, number, last));
                }
                if (single && limited)
                {
                    SqlExpression one = new SqlLiteral(SqlLiteralKind.One);
                    SqlExpression last = inner.offset is { } before
                        ? new SqlBinary(SqlOperator.Add, before, one, before.Kind, before.StoreType, false)
                        : one;
                    kept = And(kept, Compare(SqlOperator.LessOrEqual, number, last));
                }
            }

            var select = new SelectExpression(inner.source, inner.predicate, [], null, null, false, projection);
            aliases = inner.aliases;
            int next = 0;
            Element target = Remap(shaped, mapped, ref next);
            row = crossed is null ? null : (EntityElement)Remap(crossed, mapped, ref next);
            if (numbered)
            {
                identity = [rowNumber!];
                keys.Add(new SqlOrdering(rowNumber!, Descending: false));
                return new Inner(new SqlDerivedSource(select, alias), target, kept);
            }
            identity =
            [
                .. (shaped == dependents ? KeyOrdering((EntityElement)target) : byKey).Select(ordering => ordering.Expression),
            ];
            keys.AddRange(ordered);
            keys.AddRange(shaped == dependents ? KeyOrdering((EntityElement)target) : byKey);
            return new Inner(new SqlDerivedSource(select, alias), target, kept);
        }

        private static SqlBinary Compare(SqlOperator comparison, SqlExpression left, SqlExpression right) =>
            new(comparison, left, right, ScalarKind.Boolean, "boolean", false);

        // A table read through a LEFT JOIN: a row may hold none of it.
        private static EntityElement Absent(EntityElement entity) =>
            entity with
            {
                Columns = [.. entity.Columns.Select(column => column with { MayBeNull = true })],
                Optional = true,
            };

        // Where a NULL key sorts changes nothing: only one entity's rows being consecutive matters.
        private static IEnumerable<SqlOrdering> KeyOrdering(EntityElement entity) =>
            entity.Type.RequiredKey.Properties.Select(property => new SqlOrdering(
                entity.Columns[property.Index] with
                {
                    MayBeNull = false,
                },
                false
            ));

        private static bool Collects(IncludeNode node) => node.Children.Any(child => child.IsCollection || Collects(child));

        private static List<string> CollectionPaths(IncludeNode node) =>
            [
                .. node.Children.SelectMany(child =>
                    child.IsCollection ? [child.Path, .. CollectionPaths(child)] : CollectionPaths(child)
                ),
            ];

        // EF Core's MultipleCollectionIncludeWarning: sibling collections multiply each other's rows (critic M4).
        private string? MultipleCollections(IncludeNode node)
        {
            List<string> siblings = [.. node.Children.Where(child => child.IsCollection).Select(child => child.Path)];
            if (siblings.Count > 1)
            {
                string named = string.Join(", ", siblings.Take(siblings.Count - 1)) + " and " + siblings[^1];
                return $"The query of {QueryPrinter.TypeName(rootType)} loads the collections {named} in one statement, whose rows"
                    + " repeat for each combination of them; AsSplitQuery loads each collection in a statement of its own.";
            }
            return node.Children.Select(MultipleCollections).FirstOrDefault(warning => warning is not null);
        }
    }
}
