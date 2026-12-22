using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Storage;

// What a power loss does to the operations after a file's last sync (FaultFileSystem.Crash).
[Experimental("DRDATA001")]
internal enum LossPattern
{
    KeepUnsynced,
    DropUnsynced,
    Seeded,
    DirectoryLoss,
}
