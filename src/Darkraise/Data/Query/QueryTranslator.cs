using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

/// <summary>A translated query: its SQL tree, how rows become results, its parameters and its paging Warning.</summary>
/// <param name="Select">The outermost select.</param>
/// <param name="Projection">How a row of the outermost select list becomes a result.</param>
/// <param name="Parameters">One plan per distinct parameter key and store type, in no particular order.</param>
/// <param name="PagingWarning">Warning W1 when the query pages rows whose order is not determined; otherwise null.</param>
[Experimental("DRDATA001")]
internal sealed record TranslatedQuery(
    SelectExpression Select,
    ProjectionPlan Projection,
    IReadOnlyList<ParameterPlan> Parameters,
    string? PagingWarning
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
    // DataQueryableExtensions lives in the root namespace, which the Query layer does not reference (G5).
    private const string ExtensionsType = "Darkraise.Data.DataQueryableExtensions";

    private const string Untranslatable = "the expression cannot be translated to SQL.";

    /// <summary>Translates <paramref name="key"/>'s tree and terminal operator.</summary>
    /// <param name="key">The query's shape.</param>
    /// <param name="nullPattern">Which of the query's values are null (<see cref="NullPattern"/>).</param>
    /// <param name="model">The context's model.</param>
    /// <param name="dialect">The provider's dialect.</param>
    /// <param name="sensitive">Whether messages and plans may carry values (sensitive data logging).</param>
    /// <returns>The translation.</returns>
    /// <exception cref="NotSupportedException">An operator or expression the module does not translate.</exception>
    /// <exception cref="InvalidOperationException">The query's entity type is not in the model.</exception>
    public static TranslatedQuery Translate(
        ShapeKey key,
        ulong[] nullPattern,
        RuntimeModel model,
        SqlDialect dialect,
        bool sensitive
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(nullPattern);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(dialect);
        return new Translation(model, dialect, sensitive).Run(key.Tree, key.Terminal);
    }

    /// <summary>A NotSupportedException naming <paramref name="node"/> and the reason.</summary>
    internal static NotSupportedException Refused(Expression node, string reason, bool sensitive) =>
        new(QueryPrinter.Print(node, sensitive) + ": " + reason);

    // The current result of the query: an entity's columns in model order, or one scalar.
    private abstract record Element;

    private sealed record EntityElement(RuntimeEntityType Type, SqlExpression[] Columns) : Element;

    private sealed record ScalarElement(SqlExpression Expression, Type ClrType, string Source) : Element;

    private sealed class Translation(RuntimeModel model, SqlDialect dialect, bool sensitive)
    {
        private readonly Dictionary<(ParameterKey, string), ParameterPlan> plans = [];
        private RuntimeEntityType entityType = null!;
        private Element element = null!;
        private SqlSource source = null!;
        private SqlExpression? predicate;
        private List<SqlOrdering> orderings = [];
        private SqlExpression? limit;
        private SqlExpression? offset;
        private bool distinct;
        private int aliases;
        private string? pagingWarning;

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
            entityType =
                model.FindEntityType(root.EntityType)
                ?? throw new InvalidOperationException($"The entity type {root.EntityType.Name} is not in the model.");
            const string alias = "t0";
            source = new SqlTableSource(new SqlTable(entityType.Schema, entityType.Table), alias);
            element = new EntityElement(
                entityType,
                [.. entityType.Properties.Select(p => new SqlColumnRef(alias, p.Column, p.Kind, p.StoreType, p.IsNullable))]
            );
        }

        private void Operator(MethodCallExpression call)
        {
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
                    orderings = [new SqlOrdering(Body(first), name == nameof(Queryable.OrderByDescending))];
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
                    orderings.Add(new SqlOrdering(Body(next), name == nameof(Queryable.ThenByDescending)));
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
            predicate = null;
            orderings = outer;
            limit = null;
            offset = null;
            distinct = false;
            element = element switch
            {
                EntityElement entity => entity with { Columns = mapped },
                ScalarElement scalar => scalar with { Expression = mapped[0] },
                _ => throw new UnreachableException(),
            };
        }

        private TranslatedQuery Result()
        {
            SqlExpression[] items = Expressions(element);
            ProjectionPlan plan = element switch
            {
                EntityElement entity => new EntityProjection(
                    entity.Type,
                    [.. Enumerable.Range(0, items.Length)],
                    entity.Type.ClrType.Name
                ),
                ScalarElement scalar => new ScalarProjection(scalar.Expression.Kind, 0, scalar.ClrType, scalar.Source),
                _ => throw new UnreachableException(),
            };
            return Done(Current([.. items.Select(item => new SqlProjection(item, null))]), plan);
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
                predicate = And(predicate, Not(Predicate(all)));
            SqlExpression exists = new SqlExists(Current([new SqlProjection(new SqlLiteral(SqlLiteralKind.One), null)]));
            if (all is not null)
                exists = Not(exists);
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
                SqlExpression operand = scalar.Expression;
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
            new(select, projection, [.. plans.Values], pagingWarning);

        private void Warn(string op)
        {
            if (orderings.Count == 0)
            {
                pagingWarning ??=
                    $"{op} without OrderBy in a query of {entityType.ClrType.Name}: which rows it returns is not determined.";
            }
        }

        private Element Selected(LambdaExpression selector)
        {
            if (selector.Body == selector.Parameters[0])
                return element;
            return new ScalarElement(Body(selector), selector.Body.Type, QueryPrinter.Print(selector.Body, sensitive));
        }

        private SqlParameter Count(Expression argument)
        {
            if (argument is not SlotExpression slot)
                throw Refused(argument, Untranslatable);
            var key = new ParameterKey(slot.Index, (int)ValueTransform.ClampCount);
            string storeType = dialect.WrittenType(ScalarKind.Int64);
            Plan(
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
            SqlExpression body = Body(lambda);
            return body.Kind == ScalarKind.Boolean ? body : throw Refused(lambda.Body, "a predicate must be a bool.");
        }

        private SqlExpression Body(LambdaExpression lambda)
        {
            RefuseSubqueries(lambda.Body);
            return Translate(lambda.Body, lambda.Parameters[0], null, null);
        }

        private SqlExpression Translate(
            Expression node,
            ParameterExpression parameter,
            SqlExpression? partner,
            Expression? partnerNode
        )
        {
            switch (node)
            {
                case ParameterExpression self when self == parameter:
                    return element is ScalarElement scalar
                        ? scalar.Expression
                        : throw Refused(node, "an entity cannot be used as a value.");
                case MemberExpression { Expression: ParameterExpression owner } member
                    when owner == parameter && element is EntityElement entity:
                    int index = IndexOf(entity.Type, member.Member.Name);
                    return index >= 0 ? entity.Columns[index] : throw Refused(node, "the property is not mapped.");
                case SlotExpression slot:
                    return Parameter(slot, partner, partnerNode, parameter);
                case BinaryExpression { NodeType: ExpressionType.AndAlso or ExpressionType.OrElse } logical:
                {
                    SqlExpression left = Bool(logical.Left, parameter);
                    SqlExpression right = Bool(logical.Right, parameter);
                    SqlOperator op = logical.NodeType == ExpressionType.AndAlso ? SqlOperator.And : SqlOperator.Or;
                    return new SqlBinary(op, left, right, ScalarKind.Boolean, "boolean", left.MayBeNull || right.MayBeNull);
                }
                case BinaryExpression comparison when Comparison(comparison.NodeType) is { } op:
                {
                    // A value takes the mapping of what it is compared with, so that side is translated first.
                    bool valueLeft = comparison.Left is SlotExpression && comparison.Right is not SlotExpression;
                    SqlExpression left;
                    SqlExpression right;
                    if (valueLeft)
                    {
                        right = Translate(comparison.Right, parameter, null, null);
                        left = Translate(comparison.Left, parameter, right, comparison.Right);
                    }
                    else
                    {
                        left = Translate(comparison.Left, parameter, null, null);
                        right = Translate(comparison.Right, parameter, left, comparison.Left);
                    }
                    return new SqlBinary(op, left, right, ScalarKind.Boolean, "boolean", left.MayBeNull || right.MayBeNull);
                }
                case UnaryExpression { NodeType: ExpressionType.Not } not when not.Type == typeof(bool):
                    return Not(Bool(not.Operand, parameter));
                default:
                    throw Refused(node, Untranslatable);
            }
        }

        private SqlExpression Bool(Expression node, ParameterExpression parameter)
        {
            SqlExpression translated = Translate(node, parameter, null, null);
            return translated.Kind == ScalarKind.Boolean ? translated : throw Refused(node, Untranslatable);
        }

        private SqlParameter Parameter(
            SlotExpression slot,
            SqlExpression? partner,
            Expression? partnerNode,
            ParameterExpression parameter
        )
        {
            ScalarKind kind;
            string storeType;
            if (partner is not null)
            {
                kind = partner.Kind;
                storeType = partner.StoreType;
            }
            else if (ScalarTypes.TryClassify(slot.ValueType, out ScalarType scalar))
            {
                kind = scalar.Kind;
                storeType = dialect.WrittenType(kind);
            }
            else
            {
                throw Refused(slot, "the value has no type a parameter can carry.");
            }

            string named =
                partnerNode is MemberExpression { Expression: ParameterExpression owner } member
                && owner == parameter
                && element is EntityElement
                    ? entityType.ClrType.Name + "." + member.Member.Name
                    : QueryPrinter.Print(slot, sensitive);
            var key = new ParameterKey(slot.Index, (int)ValueTransform.None);
            Plan(new ParameterPlan(key, ValueTransform.None, kind, storeType, named) { Sensitive = sensitive });
            bool mayBeNull = !slot.ValueType.IsValueType || Nullable.GetUnderlyingType(slot.ValueType) is not null;
            return new SqlParameter(key, kind, storeType, mayBeNull);
        }

        private void Plan(ParameterPlan plan) => plans.TryAdd((plan.Key, plan.StoreType), plan);

        // A set or a captured query inside a lambda would be a subquery.
        private void RefuseSubqueries(Expression body)
        {
            var finder = new SubqueryFinder();
            finder.Visit(body);
            if (finder.Found is { } found)
                throw Refused(found, "a query reads one set; subqueries arrive with epic 17.");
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
                ScalarElement scalar => [scalar.Expression],
                _ => throw new UnreachableException(),
            };

        private static SqlOperator? Comparison(ExpressionType type) =>
            type switch
            {
                ExpressionType.Equal => SqlOperator.Equal,
                ExpressionType.NotEqual => SqlOperator.NotEqual,
                ExpressionType.LessThan => SqlOperator.Less,
                ExpressionType.LessThanOrEqual => SqlOperator.LessOrEqual,
                ExpressionType.GreaterThan => SqlOperator.Greater,
                ExpressionType.GreaterThanOrEqual => SqlOperator.GreaterOrEqual,
                _ => null,
            };

        private static SqlExpression And(SqlExpression? left, SqlExpression right) =>
            left is null
                ? right
                : new SqlBinary(SqlOperator.And, left, right, ScalarKind.Boolean, "boolean", left.MayBeNull || right.MayBeNull);

        private static SqlUnary Not(SqlExpression operand) =>
            new(SqlUnaryOperator.Not, operand, ScalarKind.Boolean, "boolean", operand.MayBeNull);
    }

    private sealed class SubqueryFinder : ExpressionVisitor
    {
        public Expression? Found { get; private set; }

        public override Expression? Visit(Expression? node)
        {
            if (Found is not null || node is null)
                return node;
            if (node is QueryRootExpression || node is SlotExpression slot && typeof(IQueryable).IsAssignableFrom(slot.ValueType))
            {
                Found = node;
                return node;
            }
            return base.Visit(node);
        }
    }
}
