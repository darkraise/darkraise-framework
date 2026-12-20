using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Data.Drivers.Sqlite.Pager;

[Experimental("DRDATA001")]
internal sealed record PagerOptions
{
    public int PageCachePages
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, nameof(PageCachePages));
            field = value;
        }
    } = 2_000;

    public DatabaseLimits Limits { get; init; } = new();

    // Where SQLite's lock bytes start; the page holding that byte is never used (fileformat2 §1.3).
    public long LockOffset { get; init; } = StorageOptions.DefaultLockOffset;
}
