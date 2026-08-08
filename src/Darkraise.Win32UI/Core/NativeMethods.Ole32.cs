namespace Darkraise.Win32UI.Core;

using System.Runtime.InteropServices;

internal static partial class NativeMethods
{
    [LibraryImport("ole32.dll")]
    internal static partial void ReleaseStgMedium(ref STGMEDIUM pmedium);

    [LibraryImport("shell32.dll")]
    internal static partial uint DragQueryFileW(IntPtr hDrop, uint iFile, IntPtr lpszFile, uint cch);
}
