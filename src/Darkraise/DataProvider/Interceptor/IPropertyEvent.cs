using System.Linq.Expressions;
using Darkraise.DataProvider.Interceptor.Arguments;

namespace Darkraise.DataProvider.Interceptor;

/// <summary>
/// Provides property-level change tracking for a specific entity type.
/// </summary>
public interface IPropertyEvent<TEntity>
{
    IPropertyEvent<TEntity> Property<TProp>(
        Expression<Func<TEntity, TProp>> property,
        Action<PropertyChangeArgs<TEntity, TProp>> handler
    );
}
