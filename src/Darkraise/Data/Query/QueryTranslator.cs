using System.Diagnostics;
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
        return new Translation(model, rowTypes, dialect, expressions, sensitive).Run(key.Tree, key.Terminal);
    }

    /// <summary>A NotSupportedException naming <paramref name="node"/> and the reason.</summary>
    internal static NotSupportedException Refused(Expression node, string reason, bool sensitive) =>
        new(QueryPrinter.Print(node, sensitive) + ": " + reason);

    // The current result of the query: an entity's columns in model order, or one scalar.
    private abstract record Element;

    // Optional: read through a LEFT JOIN, so a row may hold no entity and every column may be NULL.
    private sealed record EntityElement(RuntimeEntityType Type, SqlExpression[] Columns, bool Optional = false) : Element;

    private sealed record ScalarElement(Mapped Value, Type ClrType, string Source) : Element;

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
        private int aliases;
        private string? pagingWarning;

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

            Apply(tree);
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
                case MethodCallExpression call when IsNoTracking(call):
                    Apply(call.Arguments[0]);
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
            entityType =
                model.FindEntityType(root.EntityType)
                ?? throw new InvalidOperationException($"The entity type {root.EntityType.Name} is not in the model.");
            const string alias = "t0";
            source = new SqlTableSource(TableOf(entityType), alias);
            element = new EntityElement(
                entityType,
                [.. entityType.Properties.Select(p => new SqlColumnRef(alias, p.Column, p.Kind, p.StoreType, p.IsNullable))]
            );
        }

        // The text is a derived table "t0" whose holes are parameters; its columns are read by name: an entity's mapped
        // columns, a scalar's "Value", or an ad hoc row type's properties. The text may return NULL in any column a
        // reference or nullable type can hold.
        private void StartRaw(RawQueryRootExpression raw)
        {
            const string alias = "t0";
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
                    element = Selected(selector);
                    break;
                default:
                    throw Refused(call, name + " is not supported by Darkraise.Data queries.");
            }
        }

        // The select built so far becomes a derived table read by a new, empty select. Its orderings stay inside when
        // it pages, and are repeated outside when keepOrderings says so; one not in the inner list becomes a hidden
        // column the outer select list does not read (R3).
        private void Wrap(bool keepOrderings)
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
                default:
                    throw new UnreachableException();
            }
        }

        private TranslatedQuery Result()
        {
            SqlExpression[] items = Expressions(element);
            int next = 0;
            ProjectionPlan plan = Plan(element, ref next);
            return Done(Current([.. items.Select(item => new SqlProjection(item, null))]), plan);
        }

        // The shaper reads by ordinal only: each element's plan names the columns it reads in the outermost select list.
        private static ProjectionPlan Plan(Element element, ref int next)
        {
            switch (element)
            {
                case EntityElement entity:
                    int[] ordinals = [.. Enumerable.Range(next, entity.Columns.Length)];
                    next += ordinals.Length;
                    return new EntityProjection(entity.Type, ordinals, entity.Type.DisplayName) { Optional = entity.Optional };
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
                default:
                    throw new UnreachableException();
            }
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
            new(NullSemantics.Rewrite(select), projection, [.. expressions.Plans], pagingWarning, composed);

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

            // Equal keys match, and NULL matches nothing: the condition is the server's plain equality.
            SqlExpression? on = null;
            for (int i = 0; i < ownerKey.Count; i++)
            {
                SqlExpression left = owner.Columns[ownerKey[i].Index] is SqlColumnRef column
                    ? column with
                    {
                        MayBeNull = false,
                    }
                    : owner.Columns[ownerKey[i].Index];
                RuntimeProperty right = targetKey[i];
                var equal = new SqlBinary(
                    SqlOperator.Equal,
                    left,
                    new SqlColumnRef(alias, right.Column, right.Kind, right.StoreType, false),
                    ScalarKind.Boolean,
                    "boolean",
                    false
                );
                on = And(on, equal);
            }

            SqlJoinKind kind = optional ? SqlJoinKind.Left : SqlJoinKind.Inner;
            source = new SqlJoinSource(source, new SqlTableSource(TableOf(target), alias), kind, on);
            var joined = new EntityElement(
                target,
                [
                    .. target.Properties.Select(p => new SqlColumnRef(
                        alias,
                        p.Column,
                        p.Kind,
                        p.StoreType,
                        p.IsNullable || optional
                    )),
                ],
                optional
            );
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

        private static bool IsNoTracking(MethodCallExpression call) =>
            call.Method.Name == "AsNoTracking" && call.Method.DeclaringType?.FullName == ExtensionsType;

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
                EntityElement entity => entity.Columns,
                ScalarElement scalar => [scalar.Value.Sql],
                NewElement creation =>
                [
                    .. creation.Arguments.SelectMany(Expressions),
                    .. creation.Bindings.SelectMany(binding => Expressions(binding.Value)),
                ],
                _ => throw new UnreachableException(),
            };

        private static SqlExpression And(SqlExpression? left, SqlExpression right) =>
            left is null ? right : ExpressionTranslator.Logical(SqlOperator.And, left, right);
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
