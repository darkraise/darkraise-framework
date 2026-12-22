using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Storage;

// Who owns a byte-range lock: the process (POSIX record locks, which any close or open of the file in the process can
// drop), the handle (Windows), or nobody, where the system offers no byte-range lock to .NET (macOS).
[Experimental("DRDATA001")]
internal enum LockScope
{
    Process,
    Handle,
    None,
}
