using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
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
    /// <summary>
    /// The Warning logged when one level of the includes holds several collections and no split behaviour is set, whose
    /// rows repeat for each combination (spec §3.7); otherwise null.
    /// </summary>
    public string? IncludeWarning { get; init; }

    /// <summary>
    /// The Warning logged when the projection joins two or more collections side by side, whose rows multiply (spec
    /// §3.8); otherwise null. A query may carry it beside <see cref="IncludeWarning"/>.
    /// </summary>
    public string? CollectionWarning { get; init; }

    /// <summary>
    /// For a split query (spec §3.8), its include tree and the statements after <see cref="Select"/>, one per collection
    /// include in tree order; null for a query of one statement.
    /// </summary>
    public SplitTranslation? Split { get; init; }

    /// <summary>
    /// Whether the result's rows come from a <c>Database.SqlQuery</c> root, as the query's source or as an operand of a
    /// set operation: they are never tracked (spec §3.5, A30).
    /// </summary>
    public bool Untracked { get; init; }

    /// <summary>
    /// For <see cref="TerminalOperator.ExecuteUpdate"/>, the statement, which is the translation's text;
    /// <see cref="Select"/> then holds the translated source. Otherwise null.
    /// </summary>
    public UpdateExpression? Update { get; init; }

    /// <summary>For <see cref="TerminalOperator.ExecuteDelete"/>, the statement, as <see cref="Update"/>. Otherwise null.</summary>
    public DeleteExpression? Delete { get; init; }

    /// <summary>The plans in the order of <paramref name="generated"/>'s placeholders.</summary>
    /// <param name="generated">The text generated from <see cref="Select"/>, or from the bulk statement.</param>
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
internal static partial class QueryTranslator
{
    // DataQueryableExtensions and EF live in the root namespace, which the Query layer does not reference (G5).
    private const string ExtensionsType = "Darkraise.Data.DataQueryableExtensions";

    private const string FunctionsType = "Darkraise.Data.EF";

    // A collection navigation read where neither a reduction nor a projection's member takes it.
    private const string CollectionPosition =
        "a collection navigation is read as a sequence reduced to a value, or as a member of a Select's result.";

    private const string CollectionShape =
        "a collection in a projection holds entities or scalars, and is a direct member of the result.";

    private const string OrderAfterSelectMany = "order the result after the SelectMany.";

    // A carried collection is joined only when the result is produced: nothing after its Select reads it as rows.
    private const string FilterBeforeSelect = "filter on the navigation before the Select.";

    private const string CarriedOperator = " cannot follow a Select whose result holds a collection or a joined element.";

    private const string CarriedOperand = "an operand of a set operation cannot hold a collection or a joined element.";

    private const string NeedsLateral =
        "a paged sequence that reads the outer row needs LATERAL, which this module does not write.";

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

    // The groups of a GroupJoin (spec §3.6): the call, whose inner sequence each read of a group translates again under
    // aliases of its own, and the outer key's expressions, read from the outer row when the GroupJoin was applied.
    private sealed record GroupElement(MethodCallExpression Call, SqlExpression[] OuterKey) : Element;

    // The groups of a GroupBy (spec §3.2): the key's element, whose expressions are the select's GROUP BY, the element
    // of each group's rows, and the GroupBy call.
    private sealed record GroupingElement(Element Key, Element Rows, MethodCallExpression Source) : Element
    {
        // Once the grouped select is a derived table (spec §3.4 "A subquery in a lambda over groups"): the column of
        // each group aggregate read since, by the call that reads it. Null while the select is grouped.
        public Dictionary<Expression, Mapped>? Columns { get; init; }
    }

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

    private sealed partial class Translation(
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
        private List<SqlExpression> groupBy = [];
        private SqlExpression? having;
        private SqlColumnRef? occurrence;
        private int aliases;
        private string? pagingWarning;

        // The elements of lambda parameters other than an operator's own: a join's two sides, a correlated inner.
        private Dictionary<ParameterExpression, Element> scope = [];

        // The scalar and bulk terminals ignore includes (spec §3.7, A29): a Select may then drop an included entity.
        private bool ignoreIncludes;

        // The node the last Include or ThenInclude returned, from which a ThenInclude continues.
        private IncludeNode? lastInclude;

        // Whether AsSplitQuery or AsSingleQuery is written: only an unset behaviour warns of multiplied rows.
        private bool splitSet;

        private string? includeWarning;
        private string? collectionWarning;

        // Whether this translation reads a sequence inside a lambda, where a raw SQL root is refused (M8).
        private bool inLambda;

        // Whether the rows come from a Database.SqlQuery root.
        private bool untracked;

        // The effective splitting behaviour, and whether the context sets a default: either way the Warning is not due.
        internal bool SplitQuery { private get; init; }

        internal bool SplitDefaulted { private get; init; }

        // The join each reference navigation of an entity element added to the current select, by the element's columns.
        private Dictionary<(SqlExpression[] Owner, RuntimeNavigation Navigation), EntityElement> joins = [];

        private bool Paged => limit is not null || offset is not null;

        private bool Grouped => groupBy.Count > 0;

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
                        or TerminalOperator.Max
                        or TerminalOperator.ExecuteUpdate
                        or TerminalOperator.ExecuteDelete;
            if (terminal is TerminalOperator.ExecuteUpdate or TerminalOperator.ExecuteDelete)
                return Bulk(tree, terminal);
            Apply(tree);
            bool tested = element is GroupingElement grouping && OverGroups(grouping, terminal, all);
            composed |= terminal is not (TerminalOperator.ToList or TerminalOperator.ToArray or TerminalOperator.Stream);
            return terminal switch
            {
                TerminalOperator.ToList or TerminalOperator.ToArray or TerminalOperator.Stream => Result(),
                TerminalOperator.First or TerminalOperator.FirstOrDefault => Limited(terminal, SqlLiteralKind.One),
                TerminalOperator.Single or TerminalOperator.SingleOrDefault => Limited(terminal, SqlLiteralKind.Two),
                TerminalOperator.Any or TerminalOperator.All => Test(all, tested),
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
                case SlotExpression slot when SlotWalker.SetEntityType(slot.ValueType) is { } set:
                    rootType = set;
                    Start(set);
                    break;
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
                    )
                    {
                        Collation = p.Collation,
                    }),
                ],
                optional
            );

        // The text is a derived table "t0" whose holes are parameters; its columns are read by name: an entity's mapped
        // columns, a scalar's "Value", or an ad hoc row type's properties. The text may return NULL in any column a
        // reference or nullable type can hold.
        private void StartRaw(RawQueryRootExpression raw)
        {
            untracked |= raw.Origin == RawOrigin.SqlQuery;
            string alias = "t" + aliases;
            var holes = new SqlParameter[raw.Holes.Count];
            for (int i = 0; i < holes.Length; i++)
            {
                var slot = (SlotExpression)raw.Holes[i];
                ParameterPlan plan = ParameterPlan.ForRawHole(slot.Index, slot.Type, $"Hole {i} of the SQL text");
                ParameterPlan.CheckRawHole(plan, dialect);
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
                        )
                        {
                            Collation = p.Collation,
                        }),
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
            if (
                element is GroupingElement grouping
                && name
                    is not (
                        nameof(Queryable.Where)
                        or nameof(Queryable.OrderBy)
                        or nameof(Queryable.OrderByDescending)
                        or nameof(Queryable.ThenBy)
                        or nameof(Queryable.ThenByDescending)
                        or nameof(Queryable.Select)
                    )
            )
            {
                throw Refused(grouping.Source, GroupNeedsSelect);
            }
            if (
                name
                    is nameof(Queryable.Distinct)
                        or nameof(Queryable.GroupBy)
                        or nameof(Queryable.Join)
                        or nameof(Queryable.GroupJoin)
                        or nameof(Queryable.SelectMany)
                && Carries(element)
            )
            {
                throw Refused(call, name + CarriedOperator);
            }
            switch (name)
            {
                case nameof(Queryable.Where):
                    Where(Lambda(call, 1));
                    break;
                case nameof(Queryable.OrderBy) or nameof(Queryable.OrderByDescending):
                    LambdaExpression first = Lambda(call, 1);
                    if (Paged || distinct)
                        Wrap(keepOrderings: false);
                    WrapForSubquery(first);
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
                    WrapForSubquery(next);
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
                    foreach (SqlExpression item in Expressions(element))
                        expressions.Comparable(call, item);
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
                    WrapForSubquery(selector);
                    Element selected =
                        element is GroupingElement
                            ? ReadingGroups(() => Selected(selector, result: true))
                            : Selected(selector, result: true);
                    KeepIncluded([element], selected, name);
                    element = selected;
                    break;
                case nameof(Queryable.Join) or nameof(Queryable.GroupJoin):
                    JoinOperator(call);
                    break;
                case nameof(Queryable.SelectMany):
                    SelectMany(call);
                    break;
                case nameof(Queryable.GroupBy):
                    GroupBy(call);
                    break;
                case nameof(Queryable.Union)
                or nameof(Queryable.Concat)
                or nameof(Queryable.Intersect)
                or nameof(Queryable.Except):
                    SetOperation(call);
                    break;
                default:
                    throw Refused(call, name + " is not supported by Darkraise.Data queries.");
            }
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

        private void Warn(string op)
        {
            if (orderings.Count == 0)
            {
                pagingWarning ??=
                    $"{op} without OrderBy in a query of {QueryPrinter.TypeName(rootType)}: which rows it returns is not determined.";
            }
        }

        private static bool IsPropertyCall(Expression node, [NotNullWhen(true)] out MethodCallExpression? call)
        {
            call = node as MethodCallExpression;
            return call is { Method.Name: "Property", Arguments.Count: 2 }
                && call.Method.DeclaringType?.FullName == FunctionsType;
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
            return expressions.Translate(
                lambda.Body,
                node => Bind(node, parameter),
                (node, absent) => EntityTest(node, parameter, absent)
            );
        }

        // One part of a lambda's body, such as a member of a composite key.
        private SqlExpression Value(Expression body, ParameterExpression parameter)
        {
            return expressions
                .Translate(body, node => Bind(node, parameter), (node, absent) => EntityTest(node, parameter, absent))
                .Sql;
        }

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
}
