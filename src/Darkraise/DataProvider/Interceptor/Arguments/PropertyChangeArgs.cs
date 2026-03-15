using System.Reflection;
using Darkraise.DataProvider.Repository;

namespace Darkraise.DataProvider.Interceptor.Arguments;

/// <summary>
/// Arguments for property change events.
/// </summary>
public class PropertyChangeArgs<TEntity, TProp>(
    IRepositoryContext repoContext,
    PropertyInfo property,
    IReadOnlyCollection<PropertyValueEntry<TEntity, TProp>> changeSet
)
{
    public IRepositoryContext RepositoryContext { get; } = repoContext;

    public PropertyInfo Property { get; } = property;

    public IReadOnlyCollection<PropertyValueEntry<TEntity, TProp>> ChangeSet { get; } = changeSet;
}
