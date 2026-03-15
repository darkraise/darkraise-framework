using Darkraise.DataProvider.Repository;

namespace Darkraise.DataProvider.Interceptor.Arguments;

/// <summary>
/// Arguments for transaction completion events.
/// </summary>
public class TransactionChangeArgs(IRepositoryContext repoContext, ChangeSet changeSet)
{
    public IRepositoryContext RepositoryContext { get; } = repoContext;

    public ChangeSet ChangeSet { get; } = changeSet;
}
