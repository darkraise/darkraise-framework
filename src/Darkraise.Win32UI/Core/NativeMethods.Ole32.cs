namespace Darkraise.Win32UI.Core;

using System.Runtime.InteropServices;

internal static partial class NativeMethods
{
    [LibraryImport("ole32.dll")]
    internal static partial void ReleaseStgMedium(ref STGMEDIUM pmedium);

    /// <summary>
    /// Initializes OLE for the calling thread. Required before RegisterDragDrop, and distinct from
    /// CoInitialize: OLE drag-drop needs the full OLE layer, not just COM. Returns S_FALSE (1) when the
    /// thread was already initialized, which is a success and must not be treated as an error.
    /// </summary>
    [LibraryImport("ole32.dll")]
    internal static partial int OleInitialize(IntPtr pvReserved);

    [LibraryImport("ole32.dll")]
    internal static partial int RegisterDragDrop(IntPtr hwnd, IntPtr pDropTarget);

    [LibraryImport("ole32.dll")]
    internal static partial int RevokeDragDrop(IntPtr hwnd);

    [LibraryImport("shell32.dll")]
    internal static partial uint DragQueryFileW(IntPtr hDrop, uint iFile, IntPtr lpszFile, uint cch);

    [LibraryImport("shell32.dll", EntryPoint = "DragQueryFileW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint DragQueryFileW(nint hDrop, uint iFile, [Out] char[]? lpszFile, uint cch);
}
