using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;

namespace Darkraise.Data.AotSpike;

public sealed class EntityModel
{
    private readonly Dictionary<string, string> _columns = [];

    public string Table { get; set; } = "";

    public void MapColumn(string property, string column) => _columns[property] = column;

    public string Column(string property) => _columns.TryGetValue(property, out var column) ? column : property;
}

/// <summary>EF-style fluent configuration: the property comes from the lambda's expression tree.</summary>
public sealed class EntityTypeBuilder<TEntity>(EntityModel model)
{
    public EntityTypeBuilder<TEntity> ToTable(string name)
    {
        model.Table = name;
        return this;
    }

    public PropertyBuilder Property<TProperty>(Expression<Func<TEntity, TProperty>> selector)
    {
        if (selector.Body is not MemberExpression { Member: PropertyInfo property })
        {
            throw new ArgumentException("The selector must be a property access.", nameof(selector));
        }

        return new PropertyBuilder(model, property.Name);
    }
}

public sealed class PropertyBuilder(EntityModel model, string property)
{
    public PropertyBuilder HasColumnName(string name)
    {
        model.MapColumn(property, name);
        return this;
    }
}

public sealed class SpikeQuery<T> : IOrderedQueryable<T>
{
    public SpikeQuery(SpikeProvider provider)
    {
        Provider = provider;
        Expression = Expression.Constant(this);
    }

    public SpikeQuery(SpikeProvider provider, Expression expression)
    {
        Provider = provider;
        Expression = expression;
    }

    public Type ElementType => typeof(T);

    public Expression Expression { get; }

    public IQueryProvider Provider { get; }

    public IEnumerator<T> GetEnumerator() => throw new NotSupportedException("The spike only translates.");

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class SpikeProvider : IQueryProvider
{
    // C# emits no operator method for decimal in an expression tree: the expression library finds op_* by name at run
    // time, and the trimmer removes what nothing references.
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(decimal))]
    public SpikeProvider() { }

    public IQueryable CreateQuery(Expression expression) => throw new NotSupportedException();

    public IQueryable<TElement> CreateQuery<TElement>(Expression expression) => new SpikeQuery<TElement>(this, expression);

    public object? Execute(Expression expression) => throw new NotSupportedException();

    public TResult Execute<TResult>(Expression expression) => throw new NotSupportedException();
}

public sealed class TranslatedQuery(string sql, List<object?> parameters)
{
    public string Sql { get; } = sql;

    public List<object?> Parameters { get; } = parameters;
}

/// <summary>Walks a Queryable expression tree into parameterized SQL without compiling anything.</summary>
public sealed class SqlTranslator(EntityModel model)
{
    private readonly List<string> _where = [];
    private readonly List<string> _order = [];
    private readonly List<object?> _parameters = [];
    private LambdaExpression? _projection;
    private int? _take;

    public TranslatedQuery Translate(Expression expression)
    {
        VisitSource(expression);
        var sql = new StringBuilder("SELECT ");
        sql.Append(_projection is null ? "*" : string.Join(", ", ProjectedProperties(_projection).Select(p => Quote(model.Column(p)))));
        sql.Append(" FROM ").Append(Quote(model.Table));
        if (_where.Count > 0)
        {
            sql.Append(" WHERE ").Append(string.Join(" AND ", _where));
        }

        if (_order.Count > 0)
        {
            sql.Append(" ORDER BY ").Append(string.Join(", ", _order));
        }

        if (_take is { } take)
        {
            sql.Append(" LIMIT ").Append(take.ToString(CultureInfo.InvariantCulture));
        }

        return new TranslatedQuery(sql.ToString(), _parameters);
    }

    public static List<string> ProjectedProperties(LambdaExpression projection)
    {
        var names = new List<string>();
        switch (projection.Body)
        {
            case MemberExpression member:
                names.Add(member.Member.Name);
                break;
            case NewExpression created:
                foreach (var argument in created.Arguments)
                {
                    names.Add(((MemberExpression)argument).Member.Name);
                }

                break;
            case MemberInitExpression init:
                foreach (var binding in init.Bindings)
                {
                    names.Add(((MemberExpression)((MemberAssignment)binding).Expression).Member.Name);
                }

                break;
            default:
                throw new NotSupportedException($"Projection {projection.Body.NodeType} is not supported.");
        }

        return names;
    }

    private static LambdaExpression Lambda(Expression expression) =>
        (LambdaExpression)(expression is UnaryExpression { NodeType: ExpressionType.Quote } quote ? quote.Operand : expression);

    private static string Quote(string name) => "\"" + name + "\"";

    private static object? Evaluate(Expression expression) =>
        expression switch
        {
            ConstantExpression constant => constant.Value,
            MemberExpression { Member: FieldInfo field } member => field.GetValue(
                member.Expression is null ? null : Evaluate(member.Expression)
            ),
            MemberExpression { Member: PropertyInfo property } member => property.GetValue(
                member.Expression is null ? null : Evaluate(member.Expression)
            ),
            UnaryExpression { NodeType: ExpressionType.Convert } convert => Evaluate(convert.Operand),
            _ => throw new NotSupportedException($"Cannot evaluate {expression.NodeType} without compiling."),
        };

    private static string Operator(ExpressionType type) =>
        type switch
        {
            ExpressionType.Equal => "=",
            ExpressionType.NotEqual => "<>",
            ExpressionType.GreaterThan => ">",
            ExpressionType.GreaterThanOrEqual => ">=",
            ExpressionType.LessThan => "<",
            ExpressionType.LessThanOrEqual => "<=",
            ExpressionType.AndAlso => "AND",
            ExpressionType.OrElse => "OR",
            _ => throw new NotSupportedException($"Operator {type} is not supported."),
        };

    private void VisitSource(Expression expression)
    {
        if (expression is ConstantExpression)
        {
            return;
        }

        if (expression is not MethodCallExpression call || call.Method.DeclaringType != typeof(Queryable))
        {
            throw new NotSupportedException($"Expression {expression.NodeType} is not supported.");
        }

        VisitSource(call.Arguments[0]);
        switch (call.Method.Name)
        {
            case nameof(Queryable.Where):
                _where.Add(Sql(Lambda(call.Arguments[1]).Body));
                break;
            case nameof(Queryable.OrderBy):
            case nameof(Queryable.ThenBy):
                _order.Add(Sql(Lambda(call.Arguments[1]).Body));
                break;
            case nameof(Queryable.OrderByDescending):
            case nameof(Queryable.ThenByDescending):
                _order.Add(Sql(Lambda(call.Arguments[1]).Body) + " DESC");
                break;
            case nameof(Queryable.Take):
                _take = (int)Evaluate(call.Arguments[1])!;
                break;
            case nameof(Queryable.Select):
                _projection = Lambda(call.Arguments[1]);
                break;
            default:
                throw new NotSupportedException($"Queryable.{call.Method.Name} is not supported.");
        }
    }

    private string Parameter(object? value)
    {
        _parameters.Add(value);
        return "$" + _parameters.Count.ToString(CultureInfo.InvariantCulture);
    }

    private string Sql(Expression expression)
    {
        switch (expression)
        {
            case BinaryExpression binary:
                if (binary.NodeType is ExpressionType.Equal or ExpressionType.NotEqual && binary.Right is ConstantExpression { Value: null })
                {
                    return $"({Sql(binary.Left)} IS {(binary.NodeType == ExpressionType.Equal ? "" : "NOT ")}NULL)";
                }

                return $"({Sql(binary.Left)} {Operator(binary.NodeType)} {Sql(binary.Right)})";
            case MemberExpression { Expression: ParameterExpression } column:
                return Quote(model.Column(column.Member.Name));
            case UnaryExpression { NodeType: ExpressionType.Convert } convert:
                return Sql(convert.Operand);
            case UnaryExpression { NodeType: ExpressionType.Not } negation:
                return $"(NOT {Sql(negation.Operand)})";
            case MethodCallExpression { Object: not null } call when call.Method.DeclaringType == typeof(string):
                var text = Evaluate(call.Arguments[0]) as string ?? "";
                var pattern = call.Method.Name switch
                {
                    nameof(string.Contains) => "%" + text + "%",
                    nameof(string.StartsWith) => text + "%",
                    nameof(string.EndsWith) => "%" + text,
                    _ => throw new NotSupportedException($"string.{call.Method.Name} is not supported."),
                };
                return $"({Sql(call.Object)} LIKE {Parameter(pattern)})";
            default:
                return Parameter(Evaluate(expression));
        }
    }
}
