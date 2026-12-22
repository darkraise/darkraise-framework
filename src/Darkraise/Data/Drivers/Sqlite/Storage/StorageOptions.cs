using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Storage;

// LockOffset moves SQLite's lock bytes (pending, reserved and the shared range) for tests of the lock-byte page; native
// SQLite always uses 0x40000000.
[Experimental("DRDATA001")]
internal sealed record StorageOptions
{
    public const long DefaultLockOffset = 0x40000000;

    public bool ReadOnly { get; init; }

    public TimeSpan BusyTimeout { get; init; } = TimeSpan.FromSeconds(5);

    public long LockOffset { get; init; } = DefaultLockOffset;
}
