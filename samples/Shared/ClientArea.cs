using System.Runtime.InteropServices;

namespace Darkraise.Samples;

/// <summary>Gives the client area of a hidden window the size a capture asks for.</summary>
internal static partial class ClientArea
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

    internal static (int Width, int Height) SizeOf(nint window) =>
        GetClientRect(window, out RECT client) ? (client.Right - client.Left, client.Bottom - client.Top) : (0, 0);

    // The outer size that gives the client area the size asked, tried a few times: the frame can change with the size.
    internal static void Resize(nint window, int width, int height)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            (int w, int h) = SizeOf(window);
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

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetClientRect(nint window, out RECT rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out RECT rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
}
