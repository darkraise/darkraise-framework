namespace Darkraise.Win32UI.Controls.CodeHighlighting;

using System.Diagnostics;
using System.Runtime.InteropServices;

/// <summary>
/// Minimal "copy text to the Windows clipboard" helper for <see cref="Darkraise.Win32UI.Controls.CodeDisplay"/>.
/// Self-contained Win32 interop so the UI framework keeps zero third-party dependencies.
/// </summary>
internal static partial class CodeClipboard
{
    private const uint GMEM_MOVEABLE = 0x0002;
    private const uint CF_UNICODETEXT = 13;

    // The clipboard is a single machine-global lock; another process (or the shell) can hold it for a few
    // milliseconds, so a failed OpenClipboard is routinely transient. Retry briefly before giving up.
    private const int OpenAttempts = 5;
    private const int OpenRetryDelayMs = 10;

    /// <summary>Read Unicode text from the clipboard, or <c>null</c> when it holds no text.</summary>
    /// <param name="owner">Window that owns the clipboard session; may be <see cref="IntPtr.Zero"/> for reads.</param>
    public static string? GetText(IntPtr owner = default)
    {
        if (!IsClipboardFormatAvailable(CF_UNICODETEXT) || !TryOpenClipboard(owner))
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

    /// <summary>
    /// Whether the clipboard holds Unicode text. Asks for the format without opening the clipboard, so
    /// it takes no machine-global lock and is cheap enough to ask each time a menu opens. Text that is
    /// present but empty still answers true.
    /// </summary>
    public static bool HasText() => IsClipboardFormatAvailable(CF_UNICODETEXT);

    /// <summary>Place <paramref name="text"/> on the clipboard as Unicode text. Returns true on success.</summary>
    /// <param name="text">The text to publish.</param>
    /// <param name="owner">
    /// The window that owns the clipboard session. Passing <see cref="IntPtr.Zero"/> makes
    /// <c>EmptyClipboard</c> set the clipboard owner to NULL, which in turn causes <c>SetClipboardData</c>
    /// to fail — so a real, thread-owned HWND must be supplied for the write to succeed.
    /// </param>
    public static bool SetText(string text, IntPtr owner)
    {
        // A NULL owner would make EmptyClipboard wipe the real clipboard and then fail the write anyway;
        // refuse it up front so a detached control never clears the user's clipboard as a side effect.
        if (owner == IntPtr.Zero)
        {
            Debug.WriteLine("CodeClipboard.SetText: no owner window supplied; refusing to touch the clipboard.");
            return false;
        }

        if (TrySetText(text ?? "", owner))
            return true;

        // One place surfaces every caller's failure (keyboard Ctrl+C, copy button, Cut) instead of
        // letting it vanish silently — the write can fail when another process holds the clipboard.
        Debug.WriteLine(
            "CodeClipboard.SetText: the clipboard write did not complete (the clipboard may be held by another process)."
        );
        return false;
    }

    private static bool TrySetText(string text, IntPtr owner)
    {
        if (!TryOpenClipboard(owner))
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

    private static bool TryOpenClipboard(IntPtr owner)
    {
        for (int attempt = 0; attempt < OpenAttempts; attempt++)
        {
            if (OpenClipboard(owner))
                return true;
            if (attempt < OpenAttempts - 1)
                Thread.Sleep(OpenRetryDelayMs);
        }
        return false;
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
