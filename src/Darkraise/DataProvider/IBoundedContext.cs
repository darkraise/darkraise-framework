using Darkraise.DataProvider.Interceptor;
using Darkraise.DataProvider.Repository;

namespace Darkraise.DataProvider;

/// <summary>
/// Represents a DDD bounded context with repository access and data events.
/// </summary>
public interface IBoundedContext : IDisposable
{
    IRepositoryContext RepoContext { get; }

    IDataEvent Events { get; }

    int SaveChanges();

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
