using Darkraise.DataProvider.Repository;

namespace Darkraise.DataProvider.Interceptor.Arguments;

/// <summary>
/// Arguments for entity change events (add, update, delete).
/// </summary>
public class EntityChangeArgs<TEntity>(IRepositoryContext repoContext, IReadOnlyCollection<TEntity> entities)
{
    public IRepositoryContext RepositoryContext { get; } = repoContext;

    public IReadOnlyCollection<TEntity> Entities { get; } = entities;
}
