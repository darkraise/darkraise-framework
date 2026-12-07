using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

internal static partial class QueryTranslator
{
    // A collection or one element of a projection (spec §3.8 "Carried, then joined"): carried by the element with the
    // owner's key as hidden columns, and joined when the result is produced. Single: an entity-valued First or
    // FirstOrDefault, one optional entity.
    private sealed record CollectionElement(
        SqlExpression[] Owner,
        SequenceSteps Steps,
        CollectionKind Kind,
        Type ResultType,
        bool Single
    ) : Element
    {
        // The collection or skip navigation the sequence starts at.
        public RuntimeNavigation? Navigation { get; init; }

        public RuntimeSkipNavigation? Skip { get; init; }

        // Or the groups of a GroupBy, whose source each read translates again (spec §3.8 "Per-group elements").
        public GroupingElement? Grouping { get; init; }

        // The result's identity when it is the key of the one keyed entity the Select read; null when the result is
        // numbered instead. Hidden columns, as the owner's key.
        public SqlExpression[]? Identity { get; init; }

        // The Where predicates of an unpaged sequence that read the outer row, written in the ON, with the Select's
        // parameter and its element, whose columns are hidden too.
        public IReadOnlyList<LambdaExpression> On { get; init; } = [];

        public ParameterExpression? OuterParameter { get; init; }

        public Element? Outer { get; init; }

        // The Select of a sequence with an ON predicate, applied over the joined rows after the ON: the predicate reads
        // the rows' columns, which a derived table of the selected values would not hold.
        public LambdaExpression? After { get; init; }

        public string Source { get; init; } = "";

        public Expression Node { get; init; } = null!;

        // Once joined: the element read from the joined rows and the columns that tell its elements apart.
        public Element? Target { get; init; }

        public SqlExpression[] TargetIdentity { get; init; } = [];
    }

    private sealed partial class Translation
    {
        // Set by a Select while it builds its result: the identity a collection of that result carries.
        private SqlExpression[]? selectIdentity;

        // A member of a projection, or its whole result, that is a navigation's sequence (spec §3.8): bare, composed by
        // SequenceSteps, ended by ToList or ToArray, or one element read by First or FirstOrDefault, through a
        // conversion C# inserts. Null for any other node.
        private CollectionElement? Carried(Expression body, ParameterExpression parameter, int depth)
        {
            Expression node = body;
            while (node is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.TypeAs } cast)
                node = cast.Operand;
            CollectionKind kind = CollectionKind.List;
            bool single = false;
            bool ended = false;
            Expression sequence = node;
            if (node is MethodCallExpression { Arguments.Count: 1 } end && IsSequence(end))
            {
                switch (end.Method.Name)
                {
                    case nameof(Enumerable.ToList):
                        ended = true;
                        sequence = end.Arguments[0];
                        break;
                    case nameof(Enumerable.ToArray):
                        ended = true;
                        kind = CollectionKind.Array;
                        sequence = end.Arguments[0];
                        break;
                    case nameof(Enumerable.First) or nameof(Enumerable.FirstOrDefault):
                        single = true;
                        sequence = end.Arguments[0];
                        break;
                }
            }
            if (
                single
                    ? model.FindEntityType(node.Type) is null
                    : node.Type == typeof(string) || !typeof(System.Collections.IEnumerable).IsAssignableFrom(node.Type)
            )
            {
                return null;
            }

            Expression start = sequence;
            while (start is MethodCallExpression { Arguments.Count: > 0 } call && IsSequence(call))
                start = call.Arguments[0];
            GroupingElement? grouping =
                start is ParameterExpression
                || (start is MemberExpression { Expression: { } holder } && Resolve(holder, parameter) is NewElement)
                    ? Resolve(start, parameter) as GroupingElement
                    : null;
            RuntimeNavigation? navigation = null;
            RuntimeSkipNavigation? skip = null;
            SqlExpression[] owner;
            if (grouping is not null)
            {
                ReadGroup(grouping, body);
                owner = Expressions(grouping.Key);
            }
            else
            {
                if (
                    start is not MemberExpression { Expression: { } path } member
                    || Resolve(path, parameter) is not EntityElement entity
                )
                    return null;
                navigation = entity.Type.FindNavigation(member.Member.Name) is { IsCollection: true } found ? found : null;
                skip = navigation is null
                    ? entity.Type.SkipNavigations.FirstOrDefault(candidate => candidate.Name == member.Member.Name)
                    : null;
                if (navigation is null && skip is null)
                    return null;
                IReadOnlyList<RuntimeProperty> principal =
                    skip?.ForeignKey.PrincipalKey.Properties ?? navigation!.ForeignKey!.PrincipalKey.Properties;
                owner = [.. principal.Select(property => entity.Columns[property.Index])];
            }
            if (depth > 1)
                throw Refused(body, CollectionShape);

            SequenceSteps steps = SequenceSteps.Read(sequence, out _, sensitive);
            if (steps.Selector is { } selector)
            {
                Type selected = selector.ReturnType;
                if (
                    Shaping.EnumOf(selected) is not null
                    || (
                        selected != typeof(string)
                        && selected != typeof(byte[])
                        && typeof(System.Collections.IEnumerable).IsAssignableFrom(selected)
                    )
                )
                {
                    throw Refused(body, CollectionShape);
                }
            }

            bool bare = !ended && !single && Empty(steps);
            var outer = new ParameterFinder([parameter, .. scope.Keys]);
            List<LambdaExpression> on = [];
            if (steps.Filters.Any(filter => outer.Finds(filter.Body)))
            {
                if (steps.Pages || single)
                    throw Refused(body, NeedsLateral);
                if (grouping is not null)
                    throw Refused(body, GroupFilterReadsGroup);
                on = [.. steps.Filters.Where(filter => new ParameterFinder([parameter, .. scope.Keys]).Finds(filter.Body))];
                steps = steps with { Filters = [.. steps.Filters.Except(on)] };
            }
            LambdaExpression? after = on.Count > 0 ? steps.Selector : null;
            if (after is not null)
                steps = steps with { Selector = null };
            if (
                steps.Orderings.Any(ordering => new ParameterFinder([parameter, .. scope.Keys]).Finds(ordering.Key.Body))
                || (steps.Selector is { } read && new ParameterFinder([parameter, .. scope.Keys]).Finds(read.Body))
                || (steps.Skip is { } skipped && new ParameterFinder([parameter, .. scope.Keys]).Finds(skipped))
                || (steps.Take is { } taken && new ParameterFinder([parameter, .. scope.Keys]).Finds(taken))
            )
            {
                throw Refused(body, NeedsLateral);
            }

            if (bare && navigation is not null)
                kind = CollectionKind.Navigation;
            if (bare && grouping is not null)
                throw Refused(body, GroupElementForms);
            return new CollectionElement(owner, steps, kind, body.Type, single)
            {
                Navigation = navigation,
                Skip = skip,
                Grouping = grouping,
                // A grouped result is told apart by its key, NULL equal to NULL.
                Identity = grouping is not null ? owner : selectIdentity,
                On = on,
                OuterParameter = on.Count > 0 ? parameter : null,
                After = after,
                Outer = on.Count > 0 ? Resolve(parameter, parameter) : null,
                Source = QueryPrinter.Print(body, sensitive),
                Node = body,
            };
        }

        // Whether the element carries a collection or one element: it is one, or a member of the result is.
        private static bool Carries(Element result) => CarriedOf(result).Any();

        private static IEnumerable<CollectionElement> CarriedOf(Element result) =>
            result switch
            {
                CollectionElement collection => [collection],
                NewElement creation =>
                [
                    .. creation.Arguments.OfType<CollectionElement>(),
                    .. creation.Bindings.Select(binding => binding.Value).OfType<CollectionElement>(),
                ],
                _ => [],
            };

        // A scalar terminal reads no member of the result (spec §3.8): its carried elements are dropped, keeping no
        // hidden column, so a derived table the terminal wraps does not list them.
        private static Element Uncarried(Element result) =>
            result switch
            {
                CollectionElement collection => Dropped(collection),
                NewElement creation when Carries(creation) => creation with
                {
                    Arguments =
                    [
                        .. creation.Arguments.Select(argument =>
                            argument is CollectionElement collection ? Dropped(collection) : argument
                        ),
                    ],
                    Bindings =
                    [
                        .. creation.Bindings.Select(binding =>
                            (
                                binding.Property,
                                binding.Value is CollectionElement collection ? Dropped(collection) : binding.Value
                            )
                        ),
                    ],
                },
                _ => result,
            };

        private static CollectionElement Dropped(CollectionElement collection) =>
            collection with
            {
                Owner = [],
                Identity = null,
                Outer = null,
            };

        // The result with its carried elements joined (spec §3.8): a root that pages is a derived table first, so the
        // page counts results; a result with no key to tell it apart is numbered; each carried element is a LEFT JOIN,
        // ordered after the query's orderings and the result's identity by its own orderings and key.
        private TranslatedQuery CarriedResult()
        {
            if (Paged || distinct)
                Wrap(keepOrderings: true);
            element = Included(element, [], top: false);
            List<CollectionElement> carried = [.. CarriedOf(element)];
            bool collects = carried.Any(collection => !collection.Single);
            SqlExpression[] identity = [];
            if (collects)
            {
                if (carried.First(collection => !collection.Single).Identity is { } key)
                {
                    identity = key;
                    orderings = Merged(orderings, [.. key.Select(column => new SqlOrdering(column, false))]);
                }
                else
                {
                    Wrap(keepOrderings: true, numbered: true);
                    identity = [occurrence!];
                    occurrence = null;
                }
            }

            List<SqlOrdering> keys = [];
            element = element switch
            {
                CollectionElement collection => Joined(collection, keys),
                NewElement creation => creation with
                {
                    Arguments =
                    [
                        .. creation.Arguments.Select(argument =>
                            argument is CollectionElement collection ? Joined(collection, keys) : argument
                        ),
                    ],
                    Bindings =
                    [
                        .. creation.Bindings.Select(binding =>
                            (
                                binding.Property,
                                binding.Value is CollectionElement collection ? Joined(collection, keys) : binding.Value
                            )
                        ),
                    ],
                },
                _ => throw new UnreachableException(),
            };
            orderings = Merged(orderings, keys);

            SqlExpression[] items = Expressions(element);
            int next = 0;
            ProjectionPlan plan = Plan(element, ref next);
            if (collects)
            {
                var rowIdentity = new RowIdentity(
                    [.. Enumerable.Range(items.Length, identity.Length)],
                    [.. identity.Select(column => column.Kind)]
                );
                items = [.. items, .. identity];
                plan = plan switch
                {
                    NewProjection creation => creation with { Identity = rowIdentity },
                    CollectionProjection whole => whole with { Result = rowIdentity },
                    _ => throw new UnreachableException(),
                };
                List<string> members =
                [
                    .. Members(element).Where(member => !member.Collection.Single).Select(member => member.Name),
                ];
                if (members.Count > 1)
                {
                    collectionWarning =
                        $"The query projects the collections {string.Join(", ", members)} side by side, which multiplies rows;"
                        + " load one collection per query.";
                }
                else if (SplitQuery && members.Count == 1)
                {
                    collectionWarning =
                        $"AsSplitQuery does not split the projected collection {members[0]}: it loads in the same statement.";
                }
            }
            return Done(Current([.. items.Select(item => new SqlProjection(item, null))]), plan);
        }

        // The carried elements of the result with the names of the members that hold them.
        private static IEnumerable<(string Name, CollectionElement Collection)> Members(Element result)
        {
            if (result is CollectionElement whole)
            {
                yield return (whole.Source, whole);
                yield break;
            }
            if (result is not NewElement creation)
                yield break;
            ParameterInfo[] parameters = creation.Constructor.GetParameters();
            for (int i = 0; i < creation.Arguments.Length; i++)
            {
                if (creation.Arguments[i] is CollectionElement collection)
                    yield return (creation.Members?[i].Name ?? parameters[i].Name ?? "?", collection);
            }
            foreach ((PropertyInfo property, Element value) in creation.Bindings)
            {
                if (value is CollectionElement collection)
                    yield return (property.Name, collection);
            }
        }

        // One carried element joined: a bare navigation to its target's table (a skip navigation through its join
        // table), anything composed to the numbered builder's derived table, numbered when it pages or reads one
        // element; an unpaged Where that reads the outer row is in the ON.
        private CollectionElement Joined(CollectionElement collection, List<SqlOrdering> keys)
        {
            List<SqlOrdering> own = [];
            Inner inner;
            SqlExpression[] identity;
            bool composed = collection.Single || !Empty(collection.Steps);
            if (collection.Grouping is { } grouping)
            {
                inner = Replayed(collection.Owner, grouping, collection.Steps, own, out identity, collection.Single);
            }
            else if (!composed && collection.Skip is { } skip)
            {
                inner = SkipInner(collection.Owner, skip, out _);
                identity = [.. KeyOrdering((EntityElement)inner.Element).Select(ordering => ordering.Expression)];
                own.AddRange(KeyOrdering((EntityElement)inner.Element));
            }
            else if (!composed)
            {
                RuntimeEntityType targetType = collection.Navigation!.TargetType;
                IReadOnlyList<RuntimeProperty> dependentKey = collection.Navigation.ForeignKey!.Properties;
                string alias = "t" + ++aliases;
                EntityElement table = TableElement(targetType, alias, optional: false);
                inner = new Inner(
                    new SqlTableSource(TableOf(targetType), alias),
                    table,
                    Equalities(collection.Owner, [.. dependentKey.Select(property => table.Columns[property.Index])])
                );
                identity = [.. KeyOrdering(table).Select(ordering => ordering.Expression)];
                own.AddRange(KeyOrdering(table));
            }
            else
            {
                inner = NavigationNumbered(
                    collection.Owner,
                    collection.Navigation,
                    collection.Skip,
                    collection.Steps,
                    own,
                    out _,
                    out identity,
                    collection.Single
                );
            }
            SqlExpression? on = inner.Predicate;
            foreach (LambdaExpression filter in collection.On)
            {
                SqlExpression read = Scoped(
                    () => Predicate(filter),
                    (filter.Parameters[0], inner.Element),
                    (collection.OuterParameter!, collection.Outer!)
                );
                on = And(on, read);
            }
            source = new SqlJoinSource(source, inner.Source, SqlJoinKind.Left, on);
            // After the join, so a reference navigation the Select reads joins after the rows it starts from.
            if (collection.After is { } selector)
            {
                Element rows = inner.Element is EntityElement read ? Absent(read) : inner.Element;
                inner = inner with
                {
                    Element = Scoped(() => Build(selector.Body, selector.Parameters[0]), (selector.Parameters[0], rows)),
                };
            }
            if (inner.Element is not (EntityElement or ScalarElement))
                throw Refused(collection.Node, CollectionShape);
            if (!collection.Single)
            {
                // A step that orders by the key would sort by it twice.
                foreach (SqlOrdering key in own)
                {
                    if (!keys.Any(known => known.Expression.Equals(key.Expression)))
                        keys.Add(key);
                }
            }
            Element target = inner.Element switch
            {
                EntityElement entity => Absent(entity),
                ScalarElement scalar => scalar with
                {
                    Value = scalar.Value with { Sql = scalar.Value.Sql with { MayBeNull = true } },
                },
                _ => throw new UnreachableException(),
            };
            return collection with { Target = target, TargetIdentity = identity };
        }

        // A carried element's columns: hidden until joined (the owner's key, the result's identity less the owner's key
        // columns it repeats, the outer element an ON predicate reads), then the joined element's, followed by its
        // identity columns it does not hold.
        private static SqlExpression[] CarriedExpressions(CollectionElement collection)
        {
            if (collection.Target is { } target)
            {
                SqlExpression[] own = Expressions(target);
                return [.. own, .. collection.TargetIdentity.Where(column => IndexOfColumn(own, column) < 0)];
            }
            return
            [
                .. collection.Owner,
                .. (collection.Identity ?? []).Where(column => IndexOfColumn(collection.Owner, column) < 0),
                .. collection.Outer is { } outer ? Expressions(outer) : [],
            ];
        }

        private static CollectionElement RemapCarried(CollectionElement collection, SqlExpression[] columns, ref int next)
        {
            Debug.Assert(collection.Target is null, "A carried element is remapped before it is joined.");
            SqlExpression[] owner = columns[next..(next + collection.Owner.Length)];
            next += owner.Length;
            SqlExpression[]? identity = null;
            if (collection.Identity is { } key)
            {
                identity = new SqlExpression[key.Length];
                for (int i = 0; i < key.Length; i++)
                {
                    int held = IndexOfColumn(collection.Owner, key[i]);
                    identity[i] = held >= 0 ? owner[held] : columns[next++];
                }
            }
            Element? outer = collection.Outer is { } read ? Remap(read, columns, ref next) : null;
            return collection with { Owner = owner, Identity = identity, Outer = outer };
        }

        // The plan of a joined carried element: one optional entity, or the collection with its element's identity.
        private ProjectionPlan CarriedPlan(CollectionElement collection, ref int next)
        {
            int first = next;
            SqlExpression[] columns = CarriedExpressions(collection);
            ProjectionPlan element = Plan(collection.Target!, ref next);
            next = first + columns.Length;
            if (collection.Single)
                return element;
            return new CollectionProjection(
                element,
                collection.Kind,
                collection.ResultType,
                new RowIdentity(
                    [.. collection.TargetIdentity.Select(column => first + IndexOfColumn(columns, column))],
                    [.. collection.TargetIdentity.Select(column => column.Kind)]
                ),
                collection.Source
            )
            {
                Navigation = collection.Kind == CollectionKind.Navigation ? collection.Navigation : null,
            };
        }

        private static bool Empty(SequenceSteps steps) =>
            steps.Filters.Count == 0
            && steps.Orderings.Count == 0
            && steps.Skip is null
            && steps.Take is null
            && steps.Selector is null;

        // A LEFT JOIN makes a joined column nullable: a column is found whatever its MayBeNull says.
        private static int IndexOfColumn(SqlExpression[] columns, SqlExpression column)
        {
            SqlExpression plain = column with { MayBeNull = false };
            for (int i = 0; i < columns.Length; i++)
            {
                if ((columns[i] with { MayBeNull = false }).Equals(plain))
                    return i;
            }
            return -1;
        }

        // Equal keys match and NULL matches nothing: the server's plain equality, part by part.
        private static SqlExpression Equalities(SqlExpression[] owner, SqlExpression[] target)
        {
            SqlExpression? on = null;
            for (int i = 0; i < owner.Length; i++)
            {
                var equal = new SqlBinary(
                    SqlOperator.Equal,
                    owner[i] with
                    {
                        MayBeNull = false,
                    },
                    target[i] with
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
    }
}
