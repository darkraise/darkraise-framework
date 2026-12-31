using System.Runtime.InteropServices;

namespace Darkraise.Samples.WebViewer;

internal static partial class Native
{
    [LibraryImport("kernel32.dll")]
    private static partial uint GetConsoleProcessList([Out] uint[] processes, uint count);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FreeConsole();

    // A console only this process uses was made for it (a start from Explorer): an interactive viewer lets it go.
    internal static void FreeOwnConsole()
    {
        if (GetConsoleProcessList(new uint[2], 2) == 1)
            FreeConsole();
    }
}
