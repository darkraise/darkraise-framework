using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

internal static partial class NativeMethods
{
    /// <summary>A read-write <c>IStream</c> over a copy of <paramref name="length"/> bytes; null when out of memory.</summary>
    [LibraryImport("shlwapi.dll")]
    internal static unsafe partial nint SHCreateMemStream(byte* init, uint length);
}
