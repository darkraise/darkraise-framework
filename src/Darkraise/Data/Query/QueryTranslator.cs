using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

/// <summary>A translated query: its SQL tree, how rows become results, its parameters and its paging Warning.</summary>
/// <param name="Select">The outermost select.</param>
/// <param name="Projection">How a row of the outermost select list becomes a result.</param>
/// <param name="Parameters">One plan per distinct parameter key and store type, in no particular order.</param>
/// <param name="PagingWarning">Warning W1 when the query pages rows whose order is not determined; otherwise null.</param>
/// <param name="Composed">
/// Whether an operator or a terminal other than a list, an array or a stream was applied; a raw SQL source that is not
/// composed is sent as its text alone.
/// </param>
[Experimental("DRDATA001")]
internal sealed record TranslatedQuery(
    SelectExpression Select,
    ProjectionPlan Projection,
    IReadOnlyList<ParameterPlan> Parameters,
    string? PagingWarning,
    bool Composed
)
{
    /// <summary>The slots read as sets: each value must be a set of the context that runs the query (spec §3.6, R4).</summary>
    public IReadOnlyList<int> SetSlots { get; init; } = [];

    /// <summary>
    /// The Warning logged when one level of the includes holds several collections and no split behaviour is set, whose
    /// rows repeat for each combination (spec §3.7); otherwise null.
    /// </summary>
    public string? IncludeWarning { get; init; }

    /// <summary>
    /// For a split query (spec §3.8), its include tree and the statements after <see cref="Select"/>, one per collection
    /// include in tree order; null for a query of one statement.
    /// </summary>
    public SplitTranslation? Split { get; init; }

    /// <summary>The plans in the order of <paramref name="generated"/>'s placeholders.</summary>
    /// <param name="generated">The text generated from <see cref="Select"/>.</param>
    /// <returns>Plan <c>i</c> writes placeholder <c>$i+1</c>.</returns>
    public IReadOnlyList<ParameterPlan> InPlaceholderOrder(GeneratedQuery generated)
    {
        ArgumentNullException.ThrowIfNull(generated);
        Dictionary<(ParameterKey, string), ParameterPlan> byKey = Parameters.ToDictionary(plan => (plan.Key, plan.StoreType));
        return [.. generated.Placeholders.Select(placeholder => byKey[(placeholder.Key, placeholder.StoreType)])];
    }
}

/// <summary>The statements of a split query after its first: each select with the plan its rows are shaped by.</summary>
/// <param name="Root">The include tree of the entities the first statement returns.</param>
/// <param name="Statements">One per collection include, in tree order.</param>
[Experimental("DRDATA001")]
internal sealed record SplitTranslation(IncludeNode Root, IReadOnlyList<(SelectExpression Select, SplitPlan Plan)> Statements);

/// <summary>
/// Translates a query's shape into one select (spec §3.5): the operators are applied from the root outwards, each
/// wrapping the select built so far into a derived table first when its place in the chain needs it.
/// </summary>
[Experimental("DRDATA001")]
internal static class QueryTranslator
{
    // DataQueryableExtensions and EF live in the root namespace, which the Query layer does not reference (G5).
    private const string ExtensionsType = "Darkraise.Data.DataQueryableExtensions";

    private const string FunctionsType = "Darkraise.Data.EF";

    private const string CollectionsLater = "Collection navigations in queries arrive with epic 17.";

    private const string GroupJoinAlone = "GroupJoin translates only when the next operator is a SelectMany over its groups.";

    /// <summary>Translates <paramref name="key"/>'s tree and terminal operator.</summary>
    /// <param name="key">The query's shape.</param>
    /// <param name="nullPattern">Which of the query's values are null (<see cref="NullPattern"/>).</param>
    /// <param name="model">The context's model.</param>
    /// <param name="rowTypes">The model's ad hoc row types, for a raw SQL query of a type in no model.</param>
    /// <param name="dialect">The provider's dialect.</param>
    /// <param name="sensitive">Whether a printed expression may carry values (sensitive data logging).</param>
    /// <returns>The translation.</returns>
    /// <exception cref="NotSupportedException">An operator or expression the module does not translate.</exception>
    /// <exception cref="InvalidOperationException">
    /// The query's entity type is not in the model, or a raw SQL query's type is neither in it, a scalar nor a row type.
    /// </exception>
    public static TranslatedQuery Translate(
        ShapeKey key,
        ulong[] nullPattern,
        RuntimeModel model,
        RowTypes rowTypes,
        SqlDialect dialect,
        bool sensitive
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(nullPattern);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(rowTypes);
        ArgumentNullException.ThrowIfNull(dialect);
        var expressions = new ExpressionTranslator(dialect, key.Slots, nullPattern, sensitive);
        return new Translation(model, rowTypes, dialect, expressions, sensitive)
        {
            SplitQuery = key.SplitQuery,
            SplitDefaulted = key.SplitDefault is not null,
        }.Run(key.Tree, key.Terminal);
    }

    /// <summary>A NotSupportedException naming <paramref name="node"/> and the reason.</summary>
    internal static NotSupportedException Refused(Expression node, string reason, bool sensitive) =>
        new(QueryPrinter.Print(node, sensitive) + ": " + reason);

    // The current result of the query: an entity's columns in model order, or one scalar.
    private abstract record Element;

    // Optional: read through a LEFT JOIN, so a row may hold no entity and every column may be NULL.
    private sealed record EntityElement(RuntimeEntityType Type, SqlExpression[] Columns, bool Optional = false) : Element
    {
        // The navigations the query includes with this entity (spec §3.7); null when it includes none.
        public IncludeNode? Includes { get; init; }

        // The includes joined into the result's select, read after the entity's own columns; null until then.
        public IReadOnlyList<IncludedElement>? Included { get; init; }
    }

    // An include joined into the select: its node, its target and, for a skip navigation, the join row it crosses.
    private sealed record IncludedElement(IncludeNode Node, EntityElement Target, EntityElement? Row);

    private sealed record ScalarElement(Mapped Value, Type ClrType, string Source) : Element;

    // The groups of a GroupJoin, which the next SelectMany joins: the inner source, its element and the key condition.
    private sealed record GroupElement(SqlSource Source, Element Inner, SqlExpression On, MethodCallExpression Call) : Element;

    // An inner sequence of a join: its source, its element and the predicate its Where operators make.
    private sealed record Inner(SqlSource Source, Element Element, SqlExpression? Predicate);

    // An anonymous type, a record or a DTO: constructor arguments, then member assignments, each an element.
    private sealed record NewElement(
        ConstructorInfo Constructor,
        Element[] Arguments,
        IReadOnlyList<MemberInfo>? Members,
        (PropertyInfo Property, Element Value)[] Bindings,
        Type ClrType,
        string Source
    ) : Element;

    private sealed class Translation(
        RuntimeModel model,
        RowTypes rowTypes,
        SqlDialect dialect,
        ExpressionTranslator expressions,
        bool sensitive
    )
    {
        private RuntimeEntityType entityType = null!;
        private Type rootType = null!;
        private bool composed;
        private Element element = null!;
        private SqlSource source = null!;
        private SqlExpression? predicate;
        private List<SqlOrdering> orderings = [];
        private SqlExpression? limit;
        private SqlExpression? offset;
        private bool distinct;
        private SqlColumnRef? occurrence;
        private int aliases;
        private string? pagingWarning;

        // The elements of lambda parameters other than an operator's own: a join's two sides, a correlated inner.
        private Dictionary<ParameterExpression, Element> scope = [];

        // The slots read as sets, shared with the translations of inner sequences.
        private List<int> setSlots = [];

        // Whether a set slot may be a root: only as the inner sequence of a SelectMany (spec §3.6, R4).
        private bool setRoots;

        private GroupElement? pendingGroup;

        // The scalar terminals ignore includes (spec §3.7, A29): a Select may then drop an included entity.
        private bool ignoreIncludes;

        // The node the last Include or ThenInclude returned, from which a ThenInclude continues.
        private IncludeNode? lastInclude;

        // Whether AsSplitQuery or AsSingleQuery is written: only an unset behaviour warns of multiplied rows.
        private bool splitSet;

        private string? includeWarning;

        // The effective splitting behaviour, and whether the context sets a default: either way the Warning is not due.
        internal bool SplitQuery { private get; init; }

        internal bool SplitDefaulted { private get; init; }

        // The join each reference navigation of an entity element added to the current select, by the element's columns.
        private Dictionary<(SqlExpression[] Owner, RuntimeNavigation Navigation), EntityElement> joins = [];

        private bool Paged => limit is not null || offset is not null;

        public TranslatedQuery Run(Expression tree, TerminalOperator terminal)
        {
            LambdaExpression? all = null;
            if (terminal == TerminalOperator.All)
            {
                // AllAsync composes its predicate as the query's last Where.
                if (tree is not MethodCallExpression { Method.Name: nameof(Queryable.Where) } where || !IsQueryable(where))
                    throw Refused(tree, "All needs a predicate.");
                all = Lambda(where, 1);
                tree = where.Arguments[0];
            }

            ignoreIncludes =
                terminal
                    is TerminalOperator.Any
                        or TerminalOperator.All
                        or TerminalOperator.Count
                        or TerminalOperator.LongCount
                        or TerminalOperator.Sum
                        or TerminalOperator.Average
                        or TerminalOperator.Min
                        or TerminalOperator.Max;
            Apply(tree);
            if (pendingGroup is { } group)
                throw Refused(group.Call, GroupJoinAlone);
            composed |= terminal is not (TerminalOperator.ToList or TerminalOperator.ToArray or TerminalOperator.Stream);
            return terminal switch
            {
                TerminalOperator.ToList or TerminalOperator.ToArray or TerminalOperator.Stream => Result(),
                TerminalOperator.First or TerminalOperator.FirstOrDefault => Limited(terminal, SqlLiteralKind.One),
                TerminalOperator.Single or TerminalOperator.SingleOrDefault => Limited(terminal, SqlLiteralKind.Two),
                TerminalOperator.Any or TerminalOperator.All => Test(all),
                _ => Aggregate(tree, terminal),
            };
        }

        private void Apply(Expression node)
        {
            switch (node)
            {
                case QueryRootExpression root:
                    Start(root);
                    break;
                case SlotExpression slot when setRoots && SlotWalker.SetEntityType(slot.ValueType) is { } set:
                    setSlots.Add(slot.Index);
                    rootType = set;
                    Start(set);
                    break;
                case SlotExpression slot when typeof(IQueryable).IsAssignableFrom(slot.ValueType):
                    throw Refused(slot, ExpressionTranslator.Subqueries);
                case MethodCallExpression call when IsNoTracking(call) || IsSplitting(call):
                    splitSet |= IsSplitting(call);
                    Apply(call.Arguments[0]);
                    break;
                case MethodCallExpression call when IncludeTree.IsInclude(call):
                    Apply(call.Arguments[0]);
                    Include(call);
                    break;
                case UnaryExpression cast when IsQueryCast(cast):
                    Apply(cast.Operand);
                    break;
                case MethodCallExpression call when IsQueryable(call):
                    Apply(call.Arguments[0]);
                    Operator(call);
                    break;
                case MethodCallExpression call:
                    throw Refused(call, call.Method.Name + " is not supported by Darkraise.Data queries.");
                default:
                    throw Refused(node, "a query starts at a DbSet<T> and composes the operators of System.Linq.Queryable.");
            }
        }

        private void Start(QueryRootExpression root)
        {
            rootType = root.EntityType;
            if (root is RawQueryRootExpression raw)
            {
                StartRaw(raw);
                return;
            }
            Start(root.EntityType);
        }

        private void Start(Type type)
        {
            entityType =
                model.FindEntityType(type)
                ?? throw new InvalidOperationException($"The entity type {type.Name} is not in the model.");
            string alias = "t" + aliases;
            source = new SqlTableSource(TableOf(entityType), alias);
            element = TableElement(entityType, alias, optional: false);
        }

        // A table's columns, every one of which may be NULL when the table is optional (read through a LEFT JOIN).
        private static EntityElement TableElement(RuntimeEntityType type, string alias, bool optional) =>
            new(
                type,
                [
                    .. type.Properties.Select(p => new SqlColumnRef(
                        alias,
                        p.Column,
                        p.Kind,
                        p.StoreType,
                        p.IsNullable || optional
                    )),
                ],
                optional
            );

        // The text is a derived table "t0" whose holes are parameters; its columns are read by name: an entity's mapped
        // columns, a scalar's "Value", or an ad hoc row type's properties. The text may return NULL in any column a
        // reference or nullable type can hold.
        private void StartRaw(RawQueryRootExpression raw)
        {
            string alias = "t" + aliases;
            var holes = new SqlParameter[raw.Holes.Count];
            for (int i = 0; i < holes.Length; i++)
            {
                var slot = (SlotExpression)raw.Holes[i];
                ParameterPlan plan = ParameterPlan.ForRawHole(slot.Index, slot.Type, $"Hole {i} of the SQL text");
                expressions.Plan(plan);
                holes[i] = new SqlParameter(plan.Key, plan.Kind, plan.StoreType, slot.Type == typeof(object));
            }
            source = new SqlRawSource(RawSqlText.Parse(raw.Text, holes.Length).Segments, holes, alias);

            if (model.FindEntityType(raw.EntityType) is { } entity)
            {
                entityType = entity;
                element = new EntityElement(
                    entity,
                    [
                        .. entity.Properties.Select(p => new SqlColumnRef(
                            alias,
                            p.Column,
                            p.Kind,
                            p.StoreType,
                            MayHoldNull(p.ClrType)
                        )),
                    ]
                );
            }
            else if (ScalarTypes.TryClassify(raw.EntityType, out ScalarType scalar))
            {
                var value = new SqlColumnRef(
                    alias,
                    "Value",
                    scalar.Kind,
                    dialect.WrittenType(scalar.Kind),
                    MayHoldNull(raw.EntityType)
                );
                element = new ScalarElement(
                    new Mapped(value, scalar.EnumType, null),
                    raw.EntityType,
                    "SqlQuery<" + QueryPrinter.TypeName(raw.EntityType) + ">"
                );
            }
            else
            {
                element = RowElement(raw.RowType(rowTypes), alias);
            }
        }

        // Each property is one column of the text, named as ColumnRules names a mapped property's.
        private NewElement RowElement(NewProjection row, string alias)
        {
            string typeName = QueryPrinter.TypeName(row.ResultType);
            var bindings = new (PropertyInfo, Element)[row.Bindings.Count];
            for (int i = 0; i < bindings.Length; i++)
            {
                (PropertyInfo property, ProjectionPlan plan) = row.Bindings[i];
                ScalarKind kind = ((ScalarProjection)plan).Kind;
                var column = new SqlColumnRef(
                    alias,
                    ColumnRules.ColumnName(property, null),
                    kind,
                    dialect.WrittenType(kind),
                    MayHoldNull(property.PropertyType)
                );
                var mapped = new Mapped(column, Shaping.EnumOf(property.PropertyType), typeName + "." + property.Name);
                bindings[i] = (property, new ScalarElement(mapped, property.PropertyType, row.Source));
            }
            return new NewElement(row.Constructor, [], null, bindings, row.ResultType, row.Source);
        }

        private static bool MayHoldNull(Type type) => !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;

        private static SqlTable TableOf(RuntimeEntityType type)
        {
            if (!type.HasView)
                return new SqlTable(type.Schema, type.Table);
            if (type.View is { } view)
                return new SqlTable(type.ViewSchema, view);
            throw new InvalidOperationException(
                $"The entity type {type.DisplayName} has no table or view (ToView(null)); read it with FromSql or Database.SqlQuery."
            );
        }

        private void Operator(MethodCallExpression call)
        {
            composed = true;
            string name = call.Method.Name;
            if (pendingGroup is { } group && name != nameof(Queryable.SelectMany))
                throw Refused(group.Call, GroupJoinAlone);
            switch (name)
            {
                case nameof(Queryable.Where):
                    LambdaExpression filter = Lambda(call, 1);
                    if (Paged || distinct)
                        Wrap(keepOrderings: true);
                    predicate = And(predicate, Predicate(filter));
                    break;
                case nameof(Queryable.OrderBy) or nameof(Queryable.OrderByDescending):
                    LambdaExpression first = Lambda(call, 1);
                    if (Paged || distinct)
                        Wrap(keepOrderings: false);
                    orderings = [new SqlOrdering(Body(first).Sql, name == nameof(Queryable.OrderByDescending))];
                    break;
                case nameof(Queryable.ThenBy) or nameof(Queryable.ThenByDescending):
                    LambdaExpression next = Lambda(call, 1);
                    if (!FollowsOrdering(call))
                    {
                        throw Refused(
                            call,
                            name + " applies only directly after OrderBy, OrderByDescending, ThenBy or ThenByDescending."
                        );
                    }
                    orderings.Add(new SqlOrdering(Body(next).Sql, name == nameof(Queryable.ThenByDescending)));
                    break;
                case nameof(Queryable.Skip):
                    Expression skipped = CountArgument(call);
                    Warn(name);
                    if (Paged)
                        Wrap(keepOrderings: true);
                    offset = Count(skipped);
                    break;
                case nameof(Queryable.Take):
                    Expression taken = CountArgument(call);
                    Warn(name);
                    if (limit is not null)
                        Wrap(keepOrderings: true);
                    limit = Count(taken);
                    break;
                case nameof(Queryable.Distinct):
                    if (call.Arguments.Count != 1)
                        throw Overload(call);
                    if (Paged)
                        Wrap(keepOrderings: false);
                    else
                        orderings = [];
                    distinct = true;
                    break;
                case nameof(Queryable.Select):
                    LambdaExpression selector = Lambda(call, 1);
                    if (distinct)
                        Wrap(keepOrderings: true);
                    Element selected = Selected(selector);
                    KeepIncluded([element], selected, name);
                    element = selected;
                    break;
                case nameof(Queryable.Join) or nameof(Queryable.GroupJoin):
                    JoinOperator(call);
                    break;
                case nameof(Queryable.SelectMany):
                    SelectMany(call);
                    break;
                default:
                    throw Refused(call, name + " is not supported by Darkraise.Data queries.");
            }
        }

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

        // Join adds an INNER JOIN on the keys; GroupJoin keeps the same join as a group for the next SelectMany.
        private void JoinOperator(MethodCallExpression call)
        {
            if (call.Arguments.Count != 5)
                throw Overload(call);
            LambdaExpression outerKey = ArgumentLambda(call, 2, 1);
            LambdaExpression innerKey = ArgumentLambda(call, 3, 1);
            LambdaExpression result = ArgumentLambda(call, 4, 2);
            if (Paged || distinct)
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
            if (Paged || distinct)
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
        // and its Where predicate, or a derived table when it pages or is distinct. A correlated inner cannot be one.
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
            if (inner.Paged || inner.distinct)
            {
                if (correlated)
                    throw Refused(tree, "a correlated inner sequence composes only Where and Select.");
                inner.Wrap(keepOrderings: false);
            }
            aliases = inner.aliases;
            pagingWarning ??= inner.pagingWarning;
            return new Inner(inner.source, inner.element, inner.predicate);
        }

        private T Scoped<T>(Func<T> body, params (ParameterExpression Parameter, Element Element)[] bindings)
        {
            Dictionary<ParameterExpression, Element> saved = scope;
            scope = new(scope);
            foreach ((ParameterExpression parameter, Element bound) in bindings)
                scope[parameter] = bound;
            try
            {
                return body();
            }
            finally
            {
                scope = saved;
            }
        }

        // The select built so far becomes a derived table read by a new, empty select. Its orderings stay inside when
        // it pages, and are repeated outside when keepOrderings says so; one not in the inner list becomes a hidden
        // column the outer select list does not read (R3).
        private void Wrap(bool keepOrderings, bool numbered = false)
        {
            SqlExpression[] items = Expressions(element);
            string alias = "t" + ++aliases;
            List<SqlProjection> projection = [];
            Dictionary<SqlExpression, SqlColumnRef> columns = [];
            SqlColumnRef Column(SqlExpression expression)
            {
                string name = "c" + projection.Count;
                projection.Add(new SqlProjection(expression, name));
                var column = new SqlColumnRef(alias, name, expression.Kind, expression.StoreType, expression.MayBeNull);
                columns.TryAdd(expression, column);
                return column;
            }

            SqlExpression[] mapped = [.. items.Select(Column)];
            List<SqlOrdering> outer = [];
            if (keepOrderings)
            {
                foreach (SqlOrdering ordering in orderings)
                {
                    SqlColumnRef column = columns.TryGetValue(ordering.Expression, out SqlColumnRef? known)
                        ? known
                        : Column(ordering.Expression);
                    outer.Add(new SqlOrdering(column, ordering.Descending));
                }
            }

            // Numbered rows tell apart the occurrences of an entity the joins repeat: each is one result of its own.
            if (numbered)
            {
                occurrence = Column(new SqlRowNumber([], [.. orderings]));
                outer.Add(new SqlOrdering(occurrence, Descending: false));
            }
            var inner = new SelectExpression(source, predicate, Paged ? orderings : [], limit, offset, distinct, projection);
            source = new SqlDerivedSource(inner, alias);
            joins = [];
            predicate = null;
            orderings = outer;
            limit = null;
            offset = null;
            distinct = false;
            int next = 0;
            element = Remap(element, mapped, ref next);
        }

        // The element read back from a derived table's columns, which are its expressions in flattening order.
        private static Element Remap(Element element, SqlExpression[] columns, ref int next)
        {
            switch (element)
            {
                case EntityElement entity:
                    SqlExpression[] own = columns[next..(next + entity.Columns.Length)];
                    next += own.Length;
                    return entity with { Columns = own };
                case ScalarElement scalar:
                    return scalar with { Value = scalar.Value with { Sql = columns[next++] } };
                case NewElement creation:
                    var arguments = new Element[creation.Arguments.Length];
                    for (int i = 0; i < arguments.Length; i++)
                        arguments[i] = Remap(creation.Arguments[i], columns, ref next);
                    var bindings = new (PropertyInfo, Element)[creation.Bindings.Length];
                    for (int i = 0; i < bindings.Length; i++)
                        bindings[i] = (creation.Bindings[i].Property, Remap(creation.Bindings[i].Value, columns, ref next));
                    return creation with { Arguments = arguments, Bindings = bindings };
                case GroupElement:
                    return element;
                default:
                    throw new UnreachableException();
            }
        }

        private TranslatedQuery Result()
        {
            if (SplitQuery && element is EntityElement { Includes: { } split } entities && Collects(split))
                return SplitResult(entities, split);
            // A root that pages or is distinct is a derived table before its collections join, so the page counts roots.
            // A root the joins before it can repeat (a navigation's principal, a SelectMany, a Join) also numbers its
            // rows there, so that its collection rows group per occurrence rather than per key.
            bool collects = element is EntityElement { Includes: { } tree } && Collects(tree);
            bool repeats = collects && !distinct && source is SqlJoinSource;
            if (collects && (Paged || distinct || repeats))
                Wrap(keepOrderings: true, numbered: repeats);
            List<SqlOrdering> keys = [];
            element = Included(element, keys, top: true);
            if (keys.Count > 0)
                orderings = Merged(orderings, keys);
            SqlExpression[] items = Expressions(element);
            int next = 0;
            ProjectionPlan plan = Plan(element, ref next);
            if (occurrence is not null)
            {
                plan = ((EntityProjection)plan) with { Occurrence = items.Length };
                items = [.. items, occurrence];
            }
            return Done(Current([.. items.Select(item => new SqlProjection(item, null))]), plan);
        }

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

        // Orderings followed by keys, less any key the orderings already sort by.
        private static List<SqlOrdering> Merged(List<SqlOrdering> orderings, List<SqlOrdering> keys) =>
            [.. orderings, .. keys.Where(key => !orderings.Any(ordering => ordering.Expression.Equals(key.Expression)))];

        private readonly record struct State(
            SqlSource Source,
            SqlExpression? Predicate,
            List<SqlOrdering> Orderings,
            SqlExpression? Limit,
            SqlExpression? Offset,
            bool Distinct,
            Element Element,
            Dictionary<(SqlExpression[] Owner, RuntimeNavigation Navigation), EntityElement> Joins,
            int Aliases
        );

        private State Save() => new(source, predicate, [.. orderings], limit, offset, distinct, element, new(joins), aliases);

        private void Restore(State state)
        {
            source = state.Source;
            predicate = state.Predicate;
            orderings = [.. state.Orderings];
            limit = state.Limit;
            offset = state.Offset;
            distinct = state.Distinct;
            element = state.Element;
            joins = new(state.Joins);
            aliases = state.Aliases;
        }

        // A filtered collection is a derived table of its dependents holding the filter's Where; when the filter pages,
        // each row is numbered within its owner by the filter's orderings, then the target's key, and the join keeps the
        // page's numbers (spec §3.7, decision 14). The filter's orderings order the collection ahead of the key.
        private Inner Filtered(EntityElement owner, IncludeNode child, List<SqlOrdering> keys, out EntityElement? row)
        {
            var inner = new Translation(model, rowTypes, dialect, expressions, sensitive)
            {
                ignoreIncludes = true,
                aliases = aliases,
                setSlots = setSlots,
                rootType = child.Target.ClrType,
                entityType = child.Target,
            };
            EntityElement? crossed = null;
            IReadOnlyList<RuntimeProperty> ownerKey;
            IReadOnlyList<RuntimeProperty> dependentKey;
            if (child.SkipNavigation is { } skip)
            {
                Inner pair = inner.SkipInner(owner, skip, out EntityElement joinRow);
                crossed = joinRow;
                inner.source = pair.Source;
                inner.element = pair.Element;
                ownerKey = skip.ForeignKey.PrincipalKey.Properties;
                dependentKey = skip.ForeignKey.Properties;
            }
            else
            {
                string table = "t" + ++inner.aliases;
                inner.source = new SqlTableSource(TableOf(child.Target), table);
                inner.element = TableElement(child.Target, table, optional: false);
                ownerKey = child.Navigation!.ForeignKey!.PrincipalKey.Properties;
                dependentKey = child.Navigation.ForeignKey.Properties;
            }
            var dependents = (EntityElement)inner.element;
            EntityElement side = crossed ?? dependents;

            foreach (MethodCallExpression step in child.Filter)
            {
                string name = step.Method.Name;
                switch (name)
                {
                    case nameof(Enumerable.Where):
                        inner.predicate = And(inner.predicate, inner.Predicate((LambdaExpression)StripQuotes(step.Arguments[1])));
                        break;
                    case nameof(Enumerable.OrderBy)
                    or nameof(Enumerable.OrderByDescending)
                    or nameof(Enumerable.ThenBy)
                    or nameof(Enumerable.ThenByDescending):
                        if (name.StartsWith("OrderBy", StringComparison.Ordinal))
                            inner.orderings = [];
                        SqlExpression by = inner.Body((LambdaExpression)StripQuotes(step.Arguments[1])).Sql;
                        inner.orderings.Add(new SqlOrdering(by, name.EndsWith("Descending", StringComparison.Ordinal)));
                        break;
                    case nameof(Enumerable.Skip):
                        inner.offset = inner.Count(step.Arguments[1]);
                        break;
                    default:
                        inner.limit = inner.Count(step.Arguments[1]);
                        break;
                }
            }

            string alias = "t" + ++inner.aliases;
            List<SqlProjection> projection = [];
            Dictionary<SqlExpression, SqlColumnRef> columns = [];
            SqlColumnRef Column(SqlExpression expression, string? name = null)
            {
                name ??= "c" + projection.Count;
                projection.Add(new SqlProjection(expression, name));
                var column = new SqlColumnRef(alias, name, expression.Kind, expression.StoreType, expression.MayBeNull);
                columns.TryAdd(expression, column);
                return column;
            }

            SqlExpression[] mapped =
            [
                .. dependents.Columns.Select(column => Column(column)),
                .. (crossed?.Columns ?? []).Select(column => Column(column)),
            ];
            List<SqlOrdering> ordered = [];
            foreach (SqlOrdering ordering in inner.orderings)
            {
                SqlColumnRef column = columns.TryGetValue(ordering.Expression, out SqlColumnRef? known)
                    ? known
                    : Column(ordering.Expression);
                ordered.Add(new SqlOrdering(column, ordering.Descending));
            }

            SqlExpression? kept = null;
            if (inner.limit is not null || inner.offset is not null)
            {
                SqlExpression[] partition = [.. dependentKey.Select(property => side.Columns[property.Index])];
                SqlColumnRef number = Column(new SqlRowNumber(partition, [.. inner.orderings, .. KeyOrdering(dependents)]), "rn");
                if (inner.offset is { } skipped)
                    kept = Compare(SqlOperator.Greater, number, skipped);
                if (inner.limit is { } taken)
                {
                    SqlExpression last = inner.offset is { } before
                        ? new SqlBinary(SqlOperator.Add, before, taken, taken.Kind, taken.StoreType, false)
                        : taken;
                    kept = And(kept, Compare(SqlOperator.LessOrEqual, number, last));
                }
            }

            var select = new SelectExpression(inner.source, inner.predicate, [], null, null, false, projection);
            aliases = inner.aliases;
            int next = 0;
            var target = (EntityElement)Remap(dependents, mapped, ref next);
            row = crossed is null ? null : (EntityElement)Remap(crossed, mapped, ref next);
            SqlExpression on = KeyEquality(owner, ownerKey, row ?? target, dependentKey);
            keys.AddRange(ordered);
            keys.AddRange(KeyOrdering(target));
            return new Inner(new SqlDerivedSource(select, alias), target, kept is null ? on : And(on, kept));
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

        // The shaper reads by ordinal only: each element's plan names the columns it reads in the outermost select list.
        private ProjectionPlan Plan(Element element, ref int next)
        {
            switch (element)
            {
                case EntityElement entity:
                    return EntityPlan(entity, ref next);
                case ScalarElement scalar:
                    return new ScalarProjection(scalar.Value.Sql.Kind, next++, scalar.ClrType, scalar.Source);
                case NewElement creation:
                    var arguments = new ProjectionPlan[creation.Arguments.Length];
                    for (int i = 0; i < arguments.Length; i++)
                        arguments[i] = Plan(creation.Arguments[i], ref next);
                    var bindings = new (PropertyInfo, ProjectionPlan)[creation.Bindings.Length];
                    for (int i = 0; i < bindings.Length; i++)
                        bindings[i] = (creation.Bindings[i].Property, Plan(creation.Bindings[i].Value, ref next));
                    return new NewProjection(creation.Constructor, arguments, bindings, creation.ClrType, creation.Source);
                case GroupElement group:
                    throw Refused(group.Call, "the groups of a GroupJoin cannot be part of a query's result.");
                default:
                    throw new UnreachableException();
            }
        }

        // An entity's columns, then each include's target with its own includes, then the join row it crosses.
        private static EntityProjection EntityPlan(EntityElement entity, ref int next)
        {
            int[] ordinals = [.. Enumerable.Range(next, entity.Columns.Length)];
            next += ordinals.Length;
            List<IncludePlan> includes = [];
            foreach (IncludedElement included in entity.Included ?? [])
            {
                EntityProjection target = EntityPlan(included.Target, ref next);
                EntityProjection? row = null;
                if (included.Row is { } crossed)
                {
                    row = new EntityProjection(
                        crossed.Type,
                        [.. Enumerable.Range(next, crossed.Columns.Length)],
                        crossed.Type.DisplayName
                    )
                    {
                        Optional = true,
                    };
                    next += crossed.Columns.Length;
                }
                includes.Add(
                    new IncludePlan(included.Node, target, row, InternalEntry.LoadedSlot(entity.Type, included.Node.Name))
                );
            }
            return new EntityProjection(entity.Type, ordinals, entity.Type.DisplayName)
            {
                Optional = entity.Optional,
                Includes = includes,
            };
        }

        private TranslatedQuery Limited(TerminalOperator terminal, SqlLiteralKind rows)
        {
            if (terminal is TerminalOperator.First or TerminalOperator.FirstOrDefault && predicate is null)
                Warn(terminal.ToString());
            if (limit is not null)
                Wrap(keepOrderings: true);
            limit = new SqlLiteral(rows);
            return Result();
        }

        // Any and All test whether a row exists; neither needs the select's orderings.
        private TranslatedQuery Test(LambdaExpression? all)
        {
            Unordered();
            if (all is not null)
                predicate = And(predicate, ExpressionTranslator.Not(Predicate(all)));
            SqlExpression exists = new SqlExists(Current([new SqlProjection(new SqlLiteral(SqlLiteralKind.One), null)]));
            if (all is not null)
                exists = ExpressionTranslator.Not(exists);
            var select = new SelectExpression(null, null, [], null, null, false, [new SqlProjection(exists, null)]);
            string name = all is null ? nameof(Queryable.Any) : nameof(Queryable.All);
            return Done(select, new ScalarProjection(ScalarKind.Boolean, 0, typeof(bool), name));
        }

        private TranslatedQuery Aggregate(Expression tree, TerminalOperator terminal)
        {
            Unordered();
            string name = terminal.ToString();
            SqlAggregate aggregate;
            Type result;
            if (terminal is TerminalOperator.Count or TerminalOperator.LongCount)
            {
                aggregate = new SqlAggregate(
                    SqlAggregateKind.Count,
                    null,
                    ScalarKind.Int64,
                    dialect.WrittenType(ScalarKind.Int64),
                    false
                );
                result = terminal == TerminalOperator.Count ? typeof(int) : typeof(long);
            }
            else
            {
                if (element is not ScalarElement scalar)
                    throw Refused(tree, name + " needs a scalar: select one first.");
                if (terminal is TerminalOperator.Min or TerminalOperator.Max && scalar.Value.EnumType is not null)
                    throw Refused(tree, name + " of an enum is not supported.");
                SqlExpression operand = scalar.Value.Sql;
                result = scalar.ClrType;
                switch (terminal)
                {
                    case TerminalOperator.Sum:
                        aggregate = new SqlAggregate(
                            SqlAggregateKind.Sum,
                            operand,
                            operand.Kind,
                            dialect.WrittenType(operand.Kind),
                            false
                        );
                        break;
                    case TerminalOperator.Average:
                        Type underlying = Nullable.GetUnderlyingType(result) ?? result;
                        bool integer = underlying == typeof(int) || underlying == typeof(long);
                        ScalarKind kind = integer ? ScalarKind.Double : operand.Kind;
                        if (integer)
                            result = underlying == result ? typeof(double) : typeof(double?);
                        aggregate = new SqlAggregate(SqlAggregateKind.Average, operand, kind, dialect.WrittenType(kind), true);
                        break;
                    default:
                        SqlAggregateKind extreme = terminal == TerminalOperator.Min ? SqlAggregateKind.Min : SqlAggregateKind.Max;
                        aggregate = new SqlAggregate(extreme, operand, operand.Kind, operand.StoreType, true);
                        break;
                }
            }

            SelectExpression select = Current([new SqlProjection(aggregate, null)]);
            return Done(select, new ScalarProjection(aggregate.Kind, 0, result, name));
        }

        // An aggregate or test removes the select's orderings; a paged or distinct select keeps its own inside a
        // derived table (R4).
        private void Unordered()
        {
            if (Paged || distinct)
                Wrap(keepOrderings: false);
            else
                orderings = [];
        }

        private SelectExpression Current(IReadOnlyList<SqlProjection> projection) =>
            new(source, predicate, orderings, limit, offset, distinct, projection);

        private TranslatedQuery Done(SelectExpression select, ProjectionPlan projection) =>
            new(NullSemantics.Rewrite(select), projection, [.. expressions.Plans], pagingWarning, composed)
            {
                SetSlots = setSlots,
                IncludeWarning = includeWarning,
            };

        private void Warn(string op)
        {
            if (orderings.Count == 0)
            {
                pagingWarning ??=
                    $"{op} without OrderBy in a query of {QueryPrinter.TypeName(rootType)}: which rows it returns is not determined.";
            }
        }

        private Element Selected(LambdaExpression selector)
        {
            RefuseCollections(selector.Body);
            return Build(selector.Body, selector.Parameters[0]);
        }

        // A selector's body becomes the new element: an object creation keeps its parts, a path into the current
        // element keeps what it reaches, and anything else is one translated value.
        private Element Build(Expression body, ParameterExpression parameter)
        {
            string printed = QueryPrinter.Print(body, sensitive);
            if (Resolve(body, parameter) is { } reached)
                return reached is ScalarElement scalar ? scalar with { Source = printed } : reached;
            switch (body)
            {
                case NewExpression creation:
                    return New(creation, [], parameter, printed);
                case MemberInitExpression init:
                    var bindings = new (PropertyInfo, Element)[init.Bindings.Count];
                    for (int i = 0; i < bindings.Length; i++)
                    {
                        if (init.Bindings[i] is not MemberAssignment { Member: PropertyInfo property } assignment)
                            throw Refused(init, "an initializer translates only property assignments.");
                        bindings[i] = (property, Build(assignment.Expression, parameter));
                    }
                    return New(init.NewExpression, bindings, parameter, printed);
                default:
                    Mapped value = expressions.Translate(
                        body,
                        node => Bind(node, parameter),
                        (node, absent) => EntityTest(node, parameter, absent)
                    );
                    return new ScalarElement(value, body.Type, printed);
            }
        }

        private NewElement New(
            NewExpression creation,
            (PropertyInfo, Element)[] bindings,
            ParameterExpression parameter,
            string printed
        )
        {
            ConstructorInfo constructor =
                creation.Constructor
                ?? throw Refused(creation, "a value type created without a constructor cannot be projected.");
            Element[] arguments = [.. creation.Arguments.Select(argument => Build(argument, parameter))];
            return new NewElement(constructor, arguments, creation.Members, bindings, creation.Type, printed);
        }

        // The element a path from the lambda's parameter reaches: the current element, a part of a projection made
        // earlier, an entity's column or the entity a reference navigation joins; null for any other node.
        private Element? Resolve(Expression node, ParameterExpression parameter)
        {
            if (node is ParameterExpression bound && scope.TryGetValue(bound, out Element? scoped))
                return scoped;
            if (node == parameter)
                return element;
            if (IsPropertyCall(node, out MethodCallExpression? call))
            {
                if (Resolve(call.Arguments[0], parameter) is not EntityElement owner)
                    return null;
                if (call.Arguments[1] is not ConstantExpression { Value: string name })
                    throw Refused(call, "the property name of EF.Property must be a constant.");
                Element reachedByName =
                    Member(owner, name, call)
                    ?? throw Refused(
                        call,
                        $"the entity type {owner.Type.DisplayName} has no property or navigation of that name."
                    );
                return Typed(call, reachedByName);
            }
            if (node is not MemberExpression { Expression: { } path } member || Resolve(path, parameter) is not { } reached)
                return null;
            switch (reached)
            {
                case EntityElement entity:
                    return Member(entity, member.Member.Name, node) ?? throw Refused(node, "the property is not mapped.");
                case NewElement creation:
                    return Part(creation, member.Member) ?? throw Refused(node, "the member is not set by the projection.");
                default:
                    return null;
            }
        }

        // EF.Property<T> reads a property as T: its own type or that type's Nullable<T>, or a type the navigation's
        // target is.
        private Element Typed(MethodCallExpression call, Element reached)
        {
            Type requested = call.Type;
            switch (reached)
            {
                case ScalarElement scalar:
                    Type own = Nullable.GetUnderlyingType(scalar.ClrType) ?? scalar.ClrType;
                    if ((Nullable.GetUnderlyingType(requested) ?? requested) != own)
                        throw Mistyped(call, scalar.ClrType);
                    return scalar with { ClrType = requested };
                case EntityElement entity when !requested.IsAssignableFrom(entity.Type.ClrType):
                    throw Mistyped(call, entity.Type.ClrType);
                default:
                    return reached;
            }
        }

        private NotSupportedException Mistyped(MethodCallExpression call, Type actual) =>
            Refused(call, $"the property's type is {QueryPrinter.TypeName(actual)}, not {QueryPrinter.TypeName(call.Type)}.");

        // A property's column, or the entity a reference navigation joins; null for a name the type does not have.
        private Element? Member(EntityElement entity, string name, Expression node)
        {
            int index = IndexOf(entity.Type, name);
            if (index >= 0)
            {
                RuntimeProperty property = entity.Type.Properties[index];
                Type clrType = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                string column = entity.Type.DisplayName + "." + property.Name;
                var mapped = new Mapped(entity.Columns[index], clrType.IsEnum ? clrType : null, column);
                return new ScalarElement(mapped, property.ClrType, column);
            }
            if (entity.Type.FindNavigation(name) is { } navigation)
                return navigation.IsCollection ? throw Refused(node, CollectionsLater) : Join(entity, navigation);
            if (entity.Type.SkipNavigations.Any(skip => skip.Name == name))
                throw Refused(node, CollectionsLater);
            return null;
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

        // `x == null` for an entity x: a dependent's reference navigation tests the foreign key, with no join; any
        // other entity tests its key, which only a LEFT JOIN that found no row leaves NULL. Null for a scalar.
        private SqlExpression? EntityTest(Expression node, ParameterExpression parameter, bool absent)
        {
            if (
                node is MemberExpression { Expression: { } path } member
                && Resolve(path, parameter) is EntityElement owner
                && owner.Type.FindNavigation(member.Member.Name) is { IsCollection: false, ForeignKey: { } key } navigation
                && ReferenceEquals(key.DependentToPrincipal, navigation)
            )
            {
                return NullTest([.. key.Properties.Select(p => owner.Columns[p.Index])], absent);
            }
            if (Resolve(node, parameter) is EntityElement { Type.Key: { } entityKey } entity)
                return NullTest([entity.Columns[entityKey.Properties[0].Index]], absent);
            return null;
        }

        // Absent: some column is NULL; present: none is.
        private static SqlExpression NullTest(SqlExpression[] columns, bool absent)
        {
            SqlExpression? test = null;
            foreach (SqlExpression column in columns)
            {
                var check = new SqlUnary(
                    absent ? SqlUnaryOperator.IsNull : SqlUnaryOperator.IsNotNull,
                    column,
                    ScalarKind.Boolean,
                    "boolean",
                    false
                );
                test = test is null
                    ? check
                    : ExpressionTranslator.Logical(absent ? SqlOperator.Or : SqlOperator.And, test, check);
            }
            return test!;
        }

        // A collection or many-to-many navigation anywhere in a lambda's body is refused before it is translated.
        private void RefuseCollections(Expression body)
        {
            var finder = new CollectionFinder(model);
            finder.Visit(body);
            if (finder.Found is { } found)
                throw Refused(found, CollectionsLater);
        }

        private static bool IsPropertyCall(Expression node, [NotNullWhen(true)] out MethodCallExpression? call)
        {
            call = node as MethodCallExpression;
            return call is { Method.Name: "Property", Arguments.Count: 2 }
                && call.Method.DeclaringType?.FullName == FunctionsType;
        }

        // An anonymous type's member is its constructor argument; a record's or DTO's property is the constructor
        // parameter of the same name (case ignored) or its assignment.
        private static Element? Part(NewElement creation, MemberInfo member)
        {
            if (creation.Members is { } members)
            {
                for (int i = 0; i < members.Count; i++)
                {
                    if (members[i].Name == member.Name)
                        return creation.Arguments[i];
                }
            }
            foreach ((PropertyInfo property, Element value) in creation.Bindings)
            {
                if (property.Name == member.Name)
                    return value;
            }
            ParameterInfo[] parameters = creation.Constructor.GetParameters();
            for (int i = 0; i < parameters.Length; i++)
            {
                if (string.Equals(parameters[i].Name, member.Name, StringComparison.OrdinalIgnoreCase))
                    return creation.Arguments[i];
            }
            return null;
        }

        private SqlParameter Count(Expression argument)
        {
            if (argument is not SlotExpression slot)
                throw Refused(argument, ExpressionTranslator.Untranslatable);
            var key = new ParameterKey(slot.Index, (int)ValueTransform.ClampCount);
            string storeType = dialect.WrittenType(ScalarKind.Int64);
            expressions.Plan(
                new ParameterPlan(
                    key,
                    ValueTransform.ClampCount,
                    ScalarKind.Int64,
                    storeType,
                    QueryPrinter.Print(slot, sensitive)
                )
            );
            return new SqlParameter(key, ScalarKind.Int64, storeType, false);
        }

        private SqlExpression Predicate(LambdaExpression lambda)
        {
            SqlExpression body = Body(lambda).Sql;
            return body.Kind == ScalarKind.Boolean ? body : throw Refused(lambda.Body, "a predicate must be a bool.");
        }

        private Mapped Body(LambdaExpression lambda)
        {
            ParameterExpression parameter = lambda.Parameters[0];
            RefuseCollections(lambda.Body);
            return expressions.Translate(
                lambda.Body,
                node => Bind(node, parameter),
                (node, absent) => EntityTest(node, parameter, absent)
            );
        }

        // One part of a lambda's body, such as a member of a composite key.
        private SqlExpression Value(Expression body, ParameterExpression parameter)
        {
            RefuseCollections(body);
            return expressions
                .Translate(body, node => Bind(node, parameter), (node, absent) => EntityTest(node, parameter, absent))
                .Sql;
        }

        // The lambda's parameter is the current element: a scalar is its value; an entity or an object is read through
        // its members.
        private Mapped? Bind(Expression node, ParameterExpression parameter) =>
            Resolve(node, parameter) switch
            {
                null => null,
                ScalarElement scalar => scalar.Value,
                EntityElement => throw Refused(node, "an entity cannot be used as a value."),
                _ => throw Refused(node, "an object cannot be used as a value."),
            };

        private NotSupportedException Refused(Expression node, string reason) => QueryTranslator.Refused(node, reason, sensitive);

        private NotSupportedException Overload(MethodCallExpression call) =>
            Refused(call, "the overload taking an index, a comparer or a Range is not supported.");

        // The operator's lambda, refusing the overloads that take an index or a comparer.
        private LambdaExpression Lambda(MethodCallExpression call, int parameters)
        {
            if (
                call.Arguments.Count != 2
                || StripQuotes(call.Arguments[1]) is not LambdaExpression lambda
                || lambda.Parameters.Count != parameters
            )
            {
                throw Overload(call);
            }
            return lambda;
        }

        private LambdaExpression ArgumentLambda(MethodCallExpression call, int index, int parameters) =>
            StripQuotes(call.Arguments[index]) is LambdaExpression lambda && lambda.Parameters.Count == parameters
                ? lambda
                : throw Overload(call);

        private Expression CountArgument(MethodCallExpression call) =>
            call.Arguments.Count == 2 && call.Arguments[1].Type == typeof(int) ? call.Arguments[1] : throw Overload(call);

        private static Expression StripQuotes(Expression node) =>
            node is UnaryExpression { NodeType: ExpressionType.Quote } quote ? quote.Operand : node;

        private static bool FollowsOrdering(MethodCallExpression call)
        {
            Expression previous = call.Arguments[0];
            while (true)
            {
                if (previous is MethodCallExpression inner && IsNoTracking(inner))
                    previous = inner.Arguments[0];
                else if (previous is UnaryExpression cast && IsQueryCast(cast))
                    previous = cast.Operand;
                else
                    break;
            }
            return previous
                    is MethodCallExpression
                    {
                        Method.Name: nameof(Queryable.OrderBy)
                            or nameof(Queryable.OrderByDescending)
                            or nameof(Queryable.ThenBy)
                            or nameof(Queryable.ThenByDescending),
                    } ordering
                && IsQueryable(ordering);
        }

        // A cast between query interfaces, as one to IOrderedQueryable<T> that calls ThenBy on an unordered query.
        private static bool IsQueryCast(UnaryExpression cast) =>
            cast.NodeType == ExpressionType.Convert
            && typeof(IQueryable).IsAssignableFrom(cast.Type)
            && typeof(IQueryable).IsAssignableFrom(cast.Operand.Type);

        private static bool IsQueryable(MethodCallExpression call) => call.Method.DeclaringType == typeof(Queryable);

        // An operator over a set or over a navigation's collection.
        private static bool IsSequence(MethodCallExpression call) =>
            call.Method.DeclaringType == typeof(Queryable) || call.Method.DeclaringType == typeof(Enumerable);

        private static bool IsNoTracking(MethodCallExpression call) =>
            call.Method.Name == "AsNoTracking" && call.Method.DeclaringType?.FullName == ExtensionsType;

        // The splitting behaviour is read into the shape (ShapeKey.SplitQuery); the operator adds nothing to the select.
        private static bool IsSplitting(MethodCallExpression call) =>
            call.Method.Name is "AsSplitQuery" or "AsSingleQuery" && call.Method.DeclaringType?.FullName == ExtensionsType;

        private static int IndexOf(RuntimeEntityType type, string member)
        {
            for (int i = 0; i < type.Properties.Count; i++)
            {
                if (type.Properties[i].Name == member)
                    return i;
            }
            return -1;
        }

        private static SqlExpression[] Expressions(Element element) =>
            element switch
            {
                EntityElement { Included: { } included } entity =>
                [
                    .. entity.Columns,
                    .. included.SelectMany(include =>
                        (SqlExpression[])[.. Expressions(include.Target), .. include.Row?.Columns ?? []]
                    ),
                ],
                EntityElement entity => entity.Columns,
                ScalarElement scalar => [scalar.Value.Sql],
                NewElement creation =>
                [
                    .. creation.Arguments.SelectMany(Expressions),
                    .. creation.Bindings.SelectMany(binding => Expressions(binding.Value)),
                ],
                GroupElement => [],
                _ => throw new UnreachableException(),
            };

        private static SqlExpression And(SqlExpression? left, SqlExpression right) =>
            left is null ? right : ExpressionTranslator.Logical(SqlOperator.And, left, right);
    }

    // Whether a tree reads one of the given lambda parameters.
    private sealed class ParameterFinder(IReadOnlyCollection<ParameterExpression> parameters) : ExpressionVisitor
    {
        private bool found;

        public bool Finds(Expression tree)
        {
            Visit(tree);
            return found;
        }

        protected override Expression VisitParameter(ParameterExpression node)
        {
            found |= parameters.Contains(node);
            return node;
        }
    }

    private sealed class CollectionFinder(RuntimeModel model) : ExpressionVisitor
    {
        public Expression? Found { get; private set; }

        public override Expression? Visit(Expression? node)
        {
            if (Found is not null || node is null)
                return node;
            if (
                node is MemberExpression { Expression: { } owner } member
                && model.FindEntityType(owner.Type) is { } type
                && (
                    type.FindNavigation(member.Member.Name) is { IsCollection: true }
                    || type.SkipNavigations.Any(skip => skip.Name == member.Member.Name)
                )
            )
            {
                Found = node;
                return node;
            }
            return base.Visit(node);
        }
    }
}
