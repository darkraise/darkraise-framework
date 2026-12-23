namespace Darkraise.Win32UI.Controls.CodeHighlighting;

using System.Diagnostics;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Core;

/// <summary>
/// Minimal "copy text to the Windows clipboard" helper for <see cref="Darkraise.Win32UI.Controls.CodeDisplay"/>.
/// The clipboard imports are the shared ones in <see cref="NativeMethods"/>.
/// </summary>
internal static class CodeClipboard
{
    private const uint GMEM_MOVEABLE = 0x0002;
    private const uint CF_UNICODETEXT = 13;

    // The clipboard is a single machine-global lock; another process (or the shell) can hold it for a few
    // milliseconds, so a failed OpenClipboard is routinely transient. Retry briefly before giving up.
    private const int OpenAttempts = 5;
    private const int OpenRetryDelayMs = 10;

    /// <summary>Read Unicode text from the clipboard, or <c>null</c> when it holds no text or cannot be read.</summary>
    public static string? GetText() => HasText() && Clipboard.TryGetText(out var text) ? text : null;

    /// <summary>
    /// Whether the clipboard holds Unicode text. Asks for the format without opening the clipboard, so
    /// it takes no machine-global lock and is cheap enough to ask each time a menu opens. Text that is
    /// present but empty still answers true.
    /// </summary>
    public static bool HasText() => NativeMethods.IsClipboardFormatAvailable(CF_UNICODETEXT);

    /// <summary>Place <paramref name="text"/> on the clipboard as Unicode text. Returns true on success.</summary>
    /// <param name="text">The text to publish.</param>
    /// <param name="owner">
    /// The window that owns the clipboard session: a real, thread-owned HWND. With <see cref="IntPtr.Zero"/>
    /// another program could take the clipboard away between <c>EmptyClipboard</c> and
    /// <c>SetClipboardData</c>, so nothing is written then.
    /// </param>
    public static bool SetText(string text, IntPtr owner)
    {
        // Refused up front, so a detached control never clears the user's clipboard as a side effect.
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
            NativeMethods.EmptyClipboard();

            int charCount = text.Length + 1; // include null terminator
            nuint bytes = (nuint)charCount * sizeof(char);
            IntPtr hMem = NativeMethods.GlobalAlloc(GMEM_MOVEABLE, bytes);
            if (hMem == IntPtr.Zero)
                return false;

            IntPtr target = NativeMethods.GlobalLock(hMem);
            if (target == IntPtr.Zero)
            {
                NativeMethods.GlobalFree(hMem);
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
                NativeMethods.GlobalUnlock(hMem);
            }

            // On success the system owns the memory block — do not free it.
            if (NativeMethods.SetClipboardData(CF_UNICODETEXT, hMem) == IntPtr.Zero)
            {
                NativeMethods.GlobalFree(hMem);
                return false;
            }

            return true;
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    private static bool TryOpenClipboard(IntPtr owner)
    {
        for (int attempt = 0; attempt < OpenAttempts; attempt++)
        {
            if (NativeMethods.OpenClipboard(owner))
                return true;
            if (attempt < OpenAttempts - 1)
                Thread.Sleep(OpenRetryDelayMs);
        }
        return false;
    }
}
