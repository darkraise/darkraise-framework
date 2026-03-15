using Darkraise.DataProvider.Repository;
using Darkraise.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Darkraise.DataProvider.EFCore.Repository;

/// <summary>
/// Implementation of IRepositoryContext using Entity Framework Core.
/// </summary>
public class RepositoryContext : IRepositoryContext
{
    internal readonly DbContext DbContext;

    public RepositoryContext(DbContext dbContext)
    {
        DbContext = dbContext;
    }

    public IRepository<TEntity> Get<TEntity>(bool includeArchive = false)
        where TEntity : class
    {
        return new Repository<TEntity>(this, FilterOutSoftDeletedRecords<TEntity>(includeArchive));
    }

    public IRepository<TEntity> GetReadOnly<TEntity>(bool includeArchive = false)
        where TEntity : class
    {
        return new Repository<TEntity>(this, FilterOutSoftDeletedRecords<TEntity>(includeArchive), isReadonlyRepo: true);
    }

    /// <summary>
    /// Returns a new <see cref="IDbExecutor"/> that participates in the current transaction, if one is active.
    /// A fresh instance is created on each access so that transaction state is always up-to-date.
    /// </summary>
    public IDbExecutor SqlExecutor
    {
        get
        {
            var db = DbContext.Database;
            var tran = db.CurrentTransaction?.GetDbTransaction();
            return tran != null ? new DbExecutor(tran) : new DbExecutor(db.GetDbConnection());
        }
    }

    private IQueryable<T> FilterOutSoftDeletedRecords<T>(bool includeArchivedRecords)
        where T : class
    {
        var query = DbContext.Set<T>();
        return !includeArchivedRecords && typeof(ISoftDelete).IsAssignableFrom(typeof(T))
            ? query.Where(e => ((ISoftDelete)e).DeletedOn == null)
            : query;
    }
}
