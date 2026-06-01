using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Automation.Interop;

namespace Darkraise.Automation.Input;

/// <summary>
/// Static class for clipboard operations.
/// </summary>
public static class Clipboard
{
    // Lazy-initialized registered format ID for the "HTML Format" clipboard type.
    static uint _cfHtml;

    static CancellationTokenSource? _restoreCts;

    /// <summary>Gets or sets the clipboard text.</summary>
    public static string Text
    {
        get => GetText();
        set => SetText(value);
    }

    /// <summary>Clears the clipboard.</summary>
    public static void Clear()
    {
        if (!NativeMethods.OpenClipboard(0))
            return;
        try
        {
            NativeMethods.EmptyClipboard();
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    /// <summary>
    /// Sends Ctrl+C (or Ctrl+X) and returns the clipboard text.
    /// </summary>
    public static string Copy(bool cut = false)
    {
        var opts = AutomationSettings.Keyboard;
        string? saved = opts.RestoreClipboard ? GetText() : null;

        Clear();
        Keyboard.SendKeyCombo(ModifierKeys.Ctrl, cut ? KeyCode.X : KeyCode.C);
        Thread.Sleep(50);

        var result = GetText();

        if (saved is not null && opts.RestoreClipboard)
            DeferRestore(saved);

        return result;
    }

    /// <summary>
    /// Sets the clipboard text and sends Ctrl+V to paste.
    /// </summary>
    public static void Paste(string text)
    {
        var opts = AutomationSettings.Keyboard;
        string? saved = opts.RestoreClipboard ? GetText() : null;

        SetText(text);
        Keyboard.SendKeyCombo(ModifierKeys.Ctrl, KeyCode.V);
        Thread.Sleep(50);

        if (saved is not null && opts.RestoreClipboard)
            DeferRestore(saved);
    }

    static void DeferRestore(string text)
    {
        // Cancel any pending restore to avoid interleaving, then dispose the old token source to release OS handles.
        var oldCts = Interlocked.Exchange(ref _restoreCts, new CancellationTokenSource());
        oldCts?.Cancel();
        oldCts?.Dispose();
        var cts = _restoreCts!;

        _ = Task.Run(
            async () =>
            {
                try
                {
                    await Task.Delay(200, cts.Token);
                    SetText(text);
                }
                catch (OperationCanceledException) { }
            },
            cts.Token
        );
    }

    /// <summary>Checks if the clipboard contains text.</summary>
    public static bool ContainsText() =>
        NativeMethods.IsClipboardFormatAvailable(NativeConstants.CF_UNICODETEXT)
        || NativeMethods.IsClipboardFormatAvailable(NativeConstants.CF_TEXT);

    /// <summary>Checks if the clipboard contains an image.</summary>
    public static bool ContainsImage() =>
        NativeMethods.IsClipboardFormatAvailable(NativeConstants.CF_BITMAP)
        || NativeMethods.IsClipboardFormatAvailable(NativeConstants.CF_DIB);

    /// <summary>Checks if the clipboard contains file drop list.</summary>
    public static bool ContainsFiles() => NativeMethods.IsClipboardFormatAvailable(NativeConstants.CF_HDROP);

    // -------------------------------------------------------------------------
    // Image support (CF_DIB - raw Device Independent Bitmap bytes)
    // -------------------------------------------------------------------------

    /// <summary>
    /// Gets the CF_DIB clipboard data as a raw byte array, or null if no image is present.
    /// The returned bytes include the BITMAPINFOHEADER followed by the pixel data.
    /// </summary>
    public static byte[]? GetImageBytes()
    {
        if (!NativeMethods.OpenClipboard(0))
            return null;
        try
        {
            var hData = NativeMethods.GetClipboardData(NativeConstants.CF_DIB);
            if (hData == 0)
                return null;

            var ptr = NativeMethods.GlobalLock(hData);
            if (ptr == 0)
                return null;

            try
            {
                var size = (int)NativeMethods.GlobalSize(hData);
                if (size <= 0)
                    return null;

                var bytes = new byte[size];
                Marshal.Copy(ptr, bytes, 0, size);
                return bytes;
            }
            finally
            {
                NativeMethods.GlobalUnlock(hData);
            }
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    /// <summary>
    /// Sets CF_DIB clipboard data from a raw DIB byte array (BITMAPINFOHEADER + pixel data).
    /// </summary>
    public static void SetImageBytes(byte[] dibData)
    {
        ArgumentNullException.ThrowIfNull(dibData);
        if (!NativeMethods.OpenClipboard(0))
            return;
        try
        {
            NativeMethods.EmptyClipboard();

            var hGlobal = NativeMethods.GlobalAlloc(NativeConstants.GHND, (nuint)dibData.Length);
            if (hGlobal == 0)
                return;

            var ptr = NativeMethods.GlobalLock(hGlobal);
            if (ptr == 0)
            {
                NativeMethods.GlobalFree(hGlobal);
                return;
            }

            try
            {
                Marshal.Copy(dibData, 0, ptr, dibData.Length);
            }
            finally
            {
                NativeMethods.GlobalUnlock(hGlobal);
            }

            if (NativeMethods.SetClipboardData(NativeConstants.CF_DIB, hGlobal) == 0)
                NativeMethods.GlobalFree(hGlobal);
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    // -------------------------------------------------------------------------
    // File drop list (CF_HDROP)
    // -------------------------------------------------------------------------

    /// <summary>
    /// Gets the list of file paths from the CF_HDROP clipboard format,
    /// or null if no file drop list is present.
    /// </summary>
    public static string[]? GetFiles()
    {
        if (!NativeMethods.IsClipboardFormatAvailable(NativeConstants.CF_HDROP))
            return null;

        if (!NativeMethods.OpenClipboard(0))
            return null;
        try
        {
            var hDrop = NativeMethods.GetClipboardData(NativeConstants.CF_HDROP);
            if (hDrop == 0)
                return null;

            // DragQueryFileW(hDrop, 0xFFFFFFFF, null, 0) returns the file count.
            var count = NativeMethods.DragQueryFileW(hDrop, 0xFFFFFFFF, null, 0);
            if (count == 0)
                return [];

            var files = new string[count];
            for (uint i = 0; i < count; i++)
            {
                // First call: get the required buffer length (return value is char count, excl. null).
                var needed = NativeMethods.DragQueryFileW(hDrop, i, null, 0);
                var buf = new char[needed + 1];
                NativeMethods.DragQueryFileW(hDrop, i, buf, (uint)buf.Length);
                files[i] = new string(buf, 0, (int)needed);
            }
            return files;
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    /// <summary>
    /// Sets CF_HDROP clipboard data from an array of file paths.
    /// </summary>
    public static void SetFiles(params string[] filePaths)
    {
        ArgumentNullException.ThrowIfNull(filePaths);
        if (filePaths.Length == 0)
            return;

        // DROPFILES structure layout (20 bytes):
        //   pFiles  (DWORD  - offset from start to the file list)
        //   pt.x    (LONG)
        //   pt.y    (LONG)
        //   fNC     (BOOL  - non-client coords, always false here)
        //   fWide   (BOOL  - Unicode strings, true)
        const int dropfilesSize = 20;

        // Build the file list: each path is null-terminated UTF-16, followed by an extra null.
        var sb = new StringBuilder();
        foreach (var path in filePaths)
        {
            sb.Append(path);
            sb.Append('\0');
        }
        sb.Append('\0'); // double-null terminator

        var pathChars = sb.ToString().ToCharArray();
        var pathBytes = pathChars.Length * 2; // UTF-16: 2 bytes per char
        var totalBytes = dropfilesSize + pathBytes;

        if (!NativeMethods.OpenClipboard(0))
            return;
        try
        {
            NativeMethods.EmptyClipboard();

            var hGlobal = NativeMethods.GlobalAlloc(NativeConstants.GHND, (nuint)totalBytes);
            if (hGlobal == 0)
                return;

            var ptr = NativeMethods.GlobalLock(hGlobal);
            if (ptr == 0)
            {
                NativeMethods.GlobalFree(hGlobal);
                return;
            }

            try
            {
                // Write DROPFILES header using Marshal.
                // pFiles = dropfilesSize (offset to the path list)
                Marshal.WriteInt32(ptr, 0, dropfilesSize); // pFiles
                Marshal.WriteInt32(ptr, 4, 0); // pt.x
                Marshal.WriteInt32(ptr, 8, 0); // pt.y
                Marshal.WriteInt32(ptr, 12, 0); // fNC  (false)
                Marshal.WriteInt32(ptr, 16, 1); // fWide (true = Unicode)

                // Write the null-terminated UTF-16 path list.
                Marshal.Copy(pathChars, 0, ptr + dropfilesSize, pathChars.Length);
            }
            finally
            {
                NativeMethods.GlobalUnlock(hGlobal);
            }

            if (NativeMethods.SetClipboardData(NativeConstants.CF_HDROP, hGlobal) == 0)
                NativeMethods.GlobalFree(hGlobal);
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    // -------------------------------------------------------------------------
    // HTML format (CF_HTML)
    // -------------------------------------------------------------------------

    /// <summary>
    /// Gets the "HTML Format" clipboard data as a string,
    /// or null if the format is not present.
    /// The returned string is the raw CF_HTML payload including its header.
    /// </summary>
    public static string? GetHtml()
    {
        var cfHtml = GetCfHtml();
        if (!NativeMethods.IsClipboardFormatAvailable(cfHtml))
            return null;

        if (!NativeMethods.OpenClipboard(0))
            return null;
        try
        {
            var hData = NativeMethods.GetClipboardData(cfHtml);
            if (hData == 0)
                return null;

            var ptr = NativeMethods.GlobalLock(hData);
            if (ptr == 0)
                return null;

            try
            {
                // CF_HTML is a UTF-8 encoded null-terminated string.
                var size = (int)NativeMethods.GlobalSize(hData);
                if (size <= 0)
                    return null;

                var bytes = new byte[size];
                Marshal.Copy(ptr, bytes, 0, size);

                // Find the actual null terminator to strip padding.
                var nullPos = Array.IndexOf(bytes, (byte)0);
                var length = nullPos >= 0 ? nullPos : size;
                return Encoding.UTF8.GetString(bytes, 0, length);
            }
            finally
            {
                NativeMethods.GlobalUnlock(hData);
            }
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    /// <summary>
    /// Sets clipboard HTML using the "HTML Format" CF_HTML encoding.
    /// A well-formed CF_HTML header is generated automatically wrapping the provided HTML fragment.
    /// </summary>
    public static void SetHtml(string html)
    {
        ArgumentNullException.ThrowIfNull(html);

        var cfHtml = GetCfHtml();
        var payload = BuildCfHtmlPayload(html);
        var payloadBytes = Encoding.UTF8.GetBytes(payload + '\0'); // include null terminator

        if (!NativeMethods.OpenClipboard(0))
            return;
        try
        {
            NativeMethods.EmptyClipboard();

            var hGlobal = NativeMethods.GlobalAlloc(NativeConstants.GHND, (nuint)payloadBytes.Length);
            if (hGlobal == 0)
                return;

            var ptr = NativeMethods.GlobalLock(hGlobal);
            if (ptr == 0)
            {
                NativeMethods.GlobalFree(hGlobal);
                return;
            }

            try
            {
                Marshal.Copy(payloadBytes, 0, ptr, payloadBytes.Length);
            }
            finally
            {
                NativeMethods.GlobalUnlock(hGlobal);
            }

            if (NativeMethods.SetClipboardData(cfHtml, hGlobal) == 0)
                NativeMethods.GlobalFree(hGlobal);
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    // -------------------------------------------------------------------------
    // Generic format support
    // -------------------------------------------------------------------------

    /// <summary>Returns true if the specified clipboard format is currently available.</summary>
    public static bool HasFormat(uint format) => NativeMethods.IsClipboardFormatAvailable(format);

    /// <summary>
    /// Registers a named clipboard format and returns its format ID.
    /// Repeated calls with the same name return the same ID.
    /// </summary>
    public static uint RegisterFormat(string formatName)
    {
        ArgumentException.ThrowIfNullOrEmpty(formatName);
        return NativeMethods.RegisterClipboardFormatW(formatName);
    }

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

    static string GetText()
    {
        if (!NativeMethods.OpenClipboard(0))
            return "";
        try
        {
            var hData = NativeMethods.GetClipboardData(NativeConstants.CF_UNICODETEXT);
            if (hData == 0)
                return "";

            var ptr = NativeMethods.GlobalLock(hData);
            if (ptr == 0)
                return "";

            try
            {
                return Marshal.PtrToStringUni(ptr) ?? "";
            }
            finally
            {
                NativeMethods.GlobalUnlock(hData);
            }
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    static void SetText(string text)
    {
        if (!NativeMethods.OpenClipboard(0))
            return;
        try
        {
            NativeMethods.EmptyClipboard();

            var bytes = (nuint)((text.Length + 1) * 2);
            var hGlobal = NativeMethods.GlobalAlloc(NativeConstants.GHND, bytes);
            if (hGlobal == 0)
                return;

            var ptr = NativeMethods.GlobalLock(hGlobal);
            if (ptr == 0)
            {
                NativeMethods.GlobalFree(hGlobal);
                return;
            }

            try
            {
                Marshal.Copy(text.ToCharArray(), 0, ptr, text.Length);
            }
            finally
            {
                NativeMethods.GlobalUnlock(hGlobal);
            }

            if (NativeMethods.SetClipboardData(NativeConstants.CF_UNICODETEXT, hGlobal) == 0)
                NativeMethods.GlobalFree(hGlobal);
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    static uint GetCfHtml()
    {
        var value = Volatile.Read(ref _cfHtml);
        if (value != 0)
            return value;
        value = NativeMethods.RegisterClipboardFormatW("HTML Format");
        Interlocked.CompareExchange(ref _cfHtml, value, 0);
        return Volatile.Read(ref _cfHtml);
    }

    /// <summary>
    /// Builds a well-formed CF_HTML payload string with the required header fields.
    /// Spec: https://docs.microsoft.com/en-us/windows/win32/dataxchg/html-clipboard-format
    /// </summary>
    static string BuildCfHtmlPayload(string htmlFragment)
    {
        // The CF_HTML header uses fixed-width decimal fields (10 digits each) so that
        // byte offsets can be patched in-place after the header length is known.
        const string htmlOpen = "<html><body><!--StartFragment-->";
        const string htmlClose = "<!--EndFragment--></body></html>";

        var fullHtml = htmlOpen + htmlFragment + htmlClose;

        // Placeholder header with dummy offsets (10-digit padded decimals).
        // We'll calculate real offsets after encoding the header itself.
        const string headerTemplate =
            "Version:0.9\r\n"
            + "StartHTML:0000000000\r\n"
            + "EndHTML:0000000000\r\n"
            + "StartFragment:0000000000\r\n"
            + "EndFragment:0000000000\r\n";

        // Calculate byte offsets (UTF-8).
        var headerBytes = Encoding.UTF8.GetByteCount(headerTemplate);
        var startHtml = headerBytes;
        var startFragment = headerBytes + Encoding.UTF8.GetByteCount(htmlOpen);
        var endFragment = startFragment + Encoding.UTF8.GetByteCount(htmlFragment);
        var endHtml = headerBytes + Encoding.UTF8.GetByteCount(fullHtml);

        var header =
            "Version:0.9\r\n"
            + $"StartHTML:{startHtml:D10}\r\n"
            + $"EndHTML:{endHtml:D10}\r\n"
            + $"StartFragment:{startFragment:D10}\r\n"
            + $"EndFragment:{endFragment:D10}\r\n";

        return header + fullHtml;
    }
}
