namespace Darkraise.Win32UI.Controls.CodeHighlighting;

using System.Runtime.InteropServices;

/// <summary>
/// Minimal "copy text to the Windows clipboard" helper for <see cref="Darkraise.Win32UI.Controls.CodeDisplay"/>.
/// Self-contained Win32 interop so the UI framework keeps zero third-party dependencies.
/// </summary>
internal static partial class CodeClipboard
{
    private const uint GMEM_MOVEABLE = 0x0002;
    private const uint CF_UNICODETEXT = 13;

    /// <summary>Read Unicode text from the clipboard, or <c>null</c> when it holds no text.</summary>
    public static string? GetText()
    {
        if (!IsClipboardFormatAvailable(CF_UNICODETEXT) || !OpenClipboard(IntPtr.Zero))
            return null;

        try
        {
            IntPtr hMem = GetClipboardData(CF_UNICODETEXT);
            if (hMem == IntPtr.Zero)
                return null;

            IntPtr source = GlobalLock(hMem);
            if (source == IntPtr.Zero)
                return null;

            try
            {
                return Marshal.PtrToStringUni(source);
            }
            finally
            {
                GlobalUnlock(hMem);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>Place <paramref name="text"/> on the clipboard as Unicode text. Returns true on success.</summary>
    public static bool SetText(string text)
    {
        text ??= "";
        if (!OpenClipboard(IntPtr.Zero))
            return false;

        try
        {
            EmptyClipboard();

            int charCount = text.Length + 1; // include null terminator
            nuint bytes = (nuint)charCount * sizeof(char);
            IntPtr hMem = GlobalAlloc(GMEM_MOVEABLE, bytes);
            if (hMem == IntPtr.Zero)
                return false;

            IntPtr target = GlobalLock(hMem);
            if (target == IntPtr.Zero)
            {
                GlobalFree(hMem);
                return false;
            }

            try
            {
                var buffer = new char[charCount];
                text.CopyTo(0, buffer, 0, text.Length);
                buffer[text.Length] = '\0';
                Marshal.Copy(buffer, 0, target, charCount);
            }
            finally
            {
                GlobalUnlock(hMem);
            }

            // On success the system owns the memory block — do not free it.
            if (SetClipboardData(CF_UNICODETEXT, hMem) == IntPtr.Zero)
            {
                GlobalFree(hMem);
                return false;
            }

            return true;
        }
        finally
        {
            CloseClipboard();
        }
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenClipboard(IntPtr hWndNewOwner);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsClipboardFormatAvailable(uint format);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial IntPtr GetClipboardData(uint uFormat);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EmptyClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr GlobalAlloc(uint uFlags, nuint dwBytes);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr GlobalLock(IntPtr hMem);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(IntPtr hMem);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr GlobalFree(IntPtr hMem);
}
