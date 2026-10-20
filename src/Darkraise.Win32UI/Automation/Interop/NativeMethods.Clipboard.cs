using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Automation.Interop;

internal static partial class NativeMethods
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern uint RegisterClipboardFormatW(string lpszFormat);

    [LibraryImport("shell32.dll", EntryPoint = "DragQueryFileW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint DragQueryFileW(nint hDrop, uint iFile, [Out] char[]? lpszFile, uint cch);
}
