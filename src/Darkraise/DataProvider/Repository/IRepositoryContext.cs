namespace Darkraise.DataProvider.Repository;

/// <summary>
/// Provides access to repositories and SQL execution.
/// </summary>
public interface IRepositoryContext
{
    IRepository<TEntity> Get<TEntity>(bool includeArchive = false)
        where TEntity : class;

    IRepository<TEntity> GetReadOnly<TEntity>(bool includeArchive = false)
        where TEntity : class;

    IDbExecutor SqlExecutor { get; }
}
