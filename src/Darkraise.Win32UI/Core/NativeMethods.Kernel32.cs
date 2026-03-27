using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

internal static partial class NativeMethods
{
    [LibraryImport("kernel32.dll")]
    internal static partial uint GetLastError();
}
