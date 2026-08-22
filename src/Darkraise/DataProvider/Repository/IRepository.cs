namespace Darkraise.DataProvider.Repository;

/// <summary>
/// Generic repository interface extending IQueryable for entity operations.
/// </summary>
public interface IRepository<TEntity> : IQueryable<TEntity>
    where TEntity : class
{
    IRepositoryContext RepositoryContext { get; }

    void Add(TEntity entity);
    void AddRange(IEnumerable<TEntity> entities);
    void AddRange(params TEntity[] entities);

    void Attach(TEntity entity);
    void AttachRange(IEnumerable<TEntity> entities);
    void AttachRange(params TEntity[] entities);

    TEntity? Find(params object[] keyValues);
    Task<TEntity?> FindAsync(object[] keyValues, CancellationToken cancellationToken = default);
    Task<TEntity?> FindAsync(params object[] keyValues);

    void Remove(TEntity entity);
    void RemoveRange(IEnumerable<TEntity> entities);
    void RemoveRange(params TEntity[] entities);

    void Update(TEntity entity);
    void UpdateRange(IEnumerable<TEntity> entities);
}
