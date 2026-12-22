using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Pager;

// The pages a cursor or the integrity check reads: the committed database (PageStore, ReadTransaction) or a write
// transaction's view of it, its own changes included.
[Experimental("DRDATA001")]
internal interface IPageSource
{
    uint PageCount { get; }

    int UsableSize { get; }

    DatabaseLimits Limits { get; }

    uint LockBytePage { get; }

    ValueTask<byte[]> GetPageAsync(uint number, CancellationToken cancellationToken);
}
