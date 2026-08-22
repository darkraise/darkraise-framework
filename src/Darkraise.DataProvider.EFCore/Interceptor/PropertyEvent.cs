using System.Linq.Expressions;
using Darkraise.DataProvider.Interceptor;
using Darkraise.DataProvider.Interceptor.Arguments;

namespace Darkraise.DataProvider.EFCore.Interceptor;

/// <summary>
/// Implementation of IPropertyEvent for property-level change tracking.
/// </summary>
public class PropertyEvent<TEntity>(Dictionary<string, Delegate> handlers) : IPropertyEvent<TEntity>
{
    private readonly Dictionary<string, Delegate> _handlers = handlers;

    internal IPropertyEvent<TEntity> Property(string propertyName, Action<PropertyChangeArgs<TEntity, object>> handler)
    {
        _handlers[propertyName] = handler;

        return this;
    }

    public IPropertyEvent<TEntity> Property<TProp>(
        Expression<Func<TEntity, TProp>> property,
        Action<PropertyChangeArgs<TEntity, TProp>> handler
    )
    {
        var propertyName = GetPropertyName(property);
        _handlers[propertyName] = handler;

        return this;
    }

    /// <summary>
    /// Extracts the property name from a selector. A value-typed property selected as object is
    /// wrapped in a Convert node, so the direct MemberExpression cast threw InvalidCastException
    /// at configuration time; a non-member expression got an unhelpful cast failure too.
    /// </summary>
    private static string GetPropertyName<TProp>(Expression<Func<TEntity, TProp>> property)
    {
        var body = property.Body;

        if (body is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } unary)
            body = unary.Operand;

        if (body is MemberExpression member)
            return member.Member.Name;

        throw new ArgumentException(
            $"Expected a property selector such as e => e.Name, but received '{property.Body}'.",
            nameof(property)
        );
    }
}
