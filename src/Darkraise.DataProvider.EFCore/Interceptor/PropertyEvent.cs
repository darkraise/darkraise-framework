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
        var propertyName = ((MemberExpression)property.Body).Member.Name;
        _handlers[propertyName] = handler;

        return this;
    }
}
