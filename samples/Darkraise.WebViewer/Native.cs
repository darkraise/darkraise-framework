using System.Runtime.InteropServices;

namespace Darkraise.Samples.WebViewer;

internal static partial class Native
{
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetClientRect(nint window, out RECT rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out RECT rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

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

    internal static (int Width, int Height) ClientSize(nint window) =>
        GetClientRect(window, out RECT client) ? (client.Right - client.Left, client.Bottom - client.Top) : (0, 0);

    // The outer size that gives the client area the size asked, tried a few times: the frame can change with the size.
    internal static void ResizeClient(nint window, int width, int height)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            (int w, int h) = ClientSize(window);
            if ((w, h) == (width, height) || !GetWindowRect(window, out RECT outer))
                return;
            SetWindowPos(
                window,
                0,
                0,
                0,
                outer.Right - outer.Left + width - w,
                outer.Bottom - outer.Top + height - h,
                SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE
            );
        }
    }
}
