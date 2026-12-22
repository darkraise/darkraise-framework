using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Input;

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

    /// <summary>Sets the clipboard text and says whether it took: false when the clipboard stayed locked by another
    /// process, in which case the old contents are untouched. <see cref="Text"/> discards that answer.</summary>
    public static bool TrySetText(string text) => SetText(text);

    /// <summary>
    /// Reads the clipboard text and says whether it could be read, where <see cref="Text"/> answers an empty string both
    /// for a clipboard without text and for one it could not open.
    /// </summary>
    /// <param name="text">The text, or null when the clipboard holds none; null as well when the call fails.</param>
    /// <returns>
    /// False when another process kept the clipboard locked, or when the program that owns its text did not deliver it.
    /// </returns>
    public static bool TryGetText(out string? text)
    {
        text = null;
        if (!TryOpenClipboard())
            return false;
        try
        {
            var hData = NativeMethods.GetClipboardData(NativeConstants.CF_UNICODETEXT);
            if (hData == 0)
                return !NativeMethods.IsClipboardFormatAvailable(NativeConstants.CF_UNICODETEXT);

            var ptr = NativeMethods.GlobalLock(hData);
            if (ptr == 0)
                return false;

            try
            {
                text = Marshal.PtrToStringUni(ptr);
                return true;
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
    /// Windows' count of clipboard changes: any program's write or clear changes it, a read does not. Compare it with the
    /// value after a write to tell whether the clipboard still holds what was written.
    /// </summary>
    public static uint SequenceNumber => NativeMethods.GetClipboardSequenceNumber();

    /// <summary>Clears the clipboard. Returns true on success.</summary>
    public static bool Clear()
    {
        if (!TryOpenClipboard())
        {
            Debug.WriteLine("Clipboard.Clear: OpenClipboard failed (clipboard busy).");
            return false;
        }
        try
        {
            return NativeMethods.EmptyClipboard();
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    /// <summary>
    /// Sends Ctrl+C (or Ctrl+X) and returns the clipboard text, for which it waits up to a second.
    /// </summary>
    public static string Copy(bool cut = false)
    {
        // Before the clipboard is touched: refused keys would leave it cleared, and the saved text would never return.
        InputSink.ThrowIfRefused();
        var opts = AutomationSettings.Keyboard;
        string? saved = opts.RestoreClipboard ? GetText() : null;

        Clear();
        // Read after Clear, which changes the number itself.
        var sequenceBefore = NativeMethods.GetClipboardSequenceNumber();
        try
        {
            Keyboard.SendKeyCombo(ModifierKeys.Ctrl, cut ? KeyCode.X : KeyCode.C);
            WaitForClipboardChange(sequenceBefore);
            return GetText();
        }
        finally
        {
            // Also when Windows blocks the keys.
            if (saved is not null && opts.RestoreClipboard)
                DeferRestore(saved);
        }
    }

    /// <summary>
    /// Sets the clipboard text and sends Ctrl+V to paste.
    /// Does nothing (and sends no keystroke) if the clipboard write fails, so a transient lock
    /// never results in pasting stale clipboard content instead of <paramref name="text"/>.
    /// </summary>
    public static void Paste(string text)
    {
        InputSink.ThrowIfRefused();
        var opts = AutomationSettings.Keyboard;
        string? saved = opts.RestoreClipboard ? GetText() : null;

        if (!SetText(text))
            return;

        try
        {
            Keyboard.SendKeyCombo(ModifierKeys.Ctrl, KeyCode.V);

            // The paste itself does not change the clipboard, so there is no sequence number to
            // watch here — give the target window a moment to consume the keystroke.
            Thread.Sleep(ClipboardSettleMs);
        }
        finally
        {
            // Also when Windows blocks the keys.
            if (saved is not null && opts.RestoreClipboard)
                DeferRestore(saved);
        }
    }

    private const int ClipboardSettleMs = 50;
    private const int ClipboardWaitTimeoutMs = 1000;
    private const int ClipboardPollMs = 5;

    /// <summary>
    /// Waits until the OS reports a new clipboard sequence number, meaning the copy actually
    /// landed. A fixed sleep either wasted time on a fast machine or read a stale clipboard on
    /// a slow one.
    /// </summary>
    private static void WaitForClipboardChange(uint sequenceBefore)
    {
        var deadline = Environment.TickCount64 + ClipboardWaitTimeoutMs;

        while (Environment.TickCount64 < deadline)
        {
            if (NativeMethods.GetClipboardSequenceNumber() != sequenceBefore)
                return;

            Thread.Sleep(ClipboardPollMs);
        }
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
        if (!TryOpenClipboard())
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
    /// Returns true on success. The clipboard is only opened/emptied once the payload is fully
    /// prepared, so a failed write never leaves the clipboard cleared with nothing to replace it.
    /// </summary>
    public static bool SetImageBytes(byte[] dibData)
    {
        ArgumentNullException.ThrowIfNull(dibData);

        var hGlobal = NativeMethods.GlobalAlloc(NativeConstants.GHND, (nuint)dibData.Length);
        if (hGlobal == 0)
        {
            Debug.WriteLine("Clipboard.SetImageBytes: GlobalAlloc failed.");
            return false;
        }

        var ptr = NativeMethods.GlobalLock(hGlobal);
        if (ptr == 0)
        {
            NativeMethods.GlobalFree(hGlobal);
            Debug.WriteLine("Clipboard.SetImageBytes: GlobalLock failed.");
            return false;
        }

        try
        {
            Marshal.Copy(dibData, 0, ptr, dibData.Length);
        }
        finally
        {
            NativeMethods.GlobalUnlock(hGlobal);
        }

        if (!TryOpenClipboard())
        {
            NativeMethods.GlobalFree(hGlobal);
            Debug.WriteLine("Clipboard.SetImageBytes: OpenClipboard failed (clipboard busy); original contents left untouched.");
            return false;
        }

        try
        {
            NativeMethods.EmptyClipboard();

            if (NativeMethods.SetClipboardData(NativeConstants.CF_DIB, hGlobal) == 0)
            {
                NativeMethods.GlobalFree(hGlobal);
                Debug.WriteLine("Clipboard.SetImageBytes: SetClipboardData failed.");
                return false;
            }

            return true;
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    /// <summary>
    /// Puts an image on the clipboard as a PNG file (the registered format "PNG", which keeps transparency) and as a
    /// 32-bit bitmap with alpha (CF_DIBV5, from which Windows makes CF_DIB and CF_BITMAP), in one update. The pixels are
    /// premultiplied BGRA8 rows, top-down, unpadded; both forms carry them with straight alpha. Returns false, leaving the
    /// clipboard as it was, when a block cannot be prepared or the clipboard stays busy.
    /// </summary>
    /// <exception cref="ArgumentException">The pixels are not <paramref name="width"/> by <paramref name="height"/>.</exception>
    public static bool SetImage(ReadOnlySpan<byte> bgraPremultiplied, int width, int height)
    {
        byte[] png = ClipboardImage.Png(bgraPremultiplied, width, height);
        byte[] dib = ClipboardImage.DibV5(bgraPremultiplied, width, height);
        uint pngFormat = RegisterFormat("PNG");
        return pngFormat != 0 && SetBlocks([(pngFormat, png), (NativeConstants.CF_DIBV5, dib)]);
    }

    // Every block is prepared before the clipboard is opened, so a failure there leaves the clipboard untouched.
    private static bool SetBlocks((uint Format, byte[] Data)[] blocks)
    {
        var handles = new nint[blocks.Length];
        for (int i = 0; i < blocks.Length; i++)
        {
            handles[i] = GlobalBlock(blocks[i].Data);
            if (handles[i] != 0)
                continue;

            for (int j = 0; j < i; j++)
                NativeMethods.GlobalFree(handles[j]);
            Debug.WriteLine("Clipboard.SetBlocks: a block could not be prepared; nothing written.");
            return false;
        }

        if (!TryOpenClipboard())
        {
            foreach (nint handle in handles)
                NativeMethods.GlobalFree(handle);
            Debug.WriteLine("Clipboard.SetBlocks: OpenClipboard failed (clipboard busy); original contents left untouched.");
            return false;
        }

        try
        {
            NativeMethods.EmptyClipboard();
            bool all = true;
            for (int i = 0; i < blocks.Length; i++)
            {
                // The system owns an accepted block; only a refused one is still ours to free.
                if (NativeMethods.SetClipboardData(blocks[i].Format, handles[i]) != 0)
                    continue;

                NativeMethods.GlobalFree(handles[i]);
                Debug.WriteLine($"Clipboard.SetBlocks: SetClipboardData failed for format {blocks[i].Format}.");
                all = false;
            }

            return all;
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    private static nint GlobalBlock(byte[] data)
    {
        var handle = NativeMethods.GlobalAlloc(NativeConstants.GHND, (nuint)data.Length);
        if (handle == 0)
            return 0;

        var pointer = NativeMethods.GlobalLock(handle);
        if (pointer == 0)
        {
            NativeMethods.GlobalFree(handle);
            return 0;
        }

        try
        {
            Marshal.Copy(data, 0, pointer, data.Length);
        }
        finally
        {
            NativeMethods.GlobalUnlock(handle);
        }

        return handle;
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

        if (!TryOpenClipboard())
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
                var copied = NativeMethods.DragQueryFileW(hDrop, i, buf, (uint)buf.Length);
                files[i] = new string(buf, 0, (int)copied);
            }
            return files;
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    /// <summary>
    /// Sets CF_HDROP clipboard data from an array of file paths. Returns true on success
    /// (false if <paramref name="filePaths"/> is empty, since nothing is written in that case).
    /// The clipboard is only opened/emptied once the payload is fully prepared, so a failed
    /// write never leaves the clipboard cleared with nothing to replace it.
    /// </summary>
    public static bool SetFiles(params string[] filePaths)
    {
        ArgumentNullException.ThrowIfNull(filePaths);
        if (filePaths.Length == 0)
            return false;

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

        var hGlobal = NativeMethods.GlobalAlloc(NativeConstants.GHND, (nuint)totalBytes);
        if (hGlobal == 0)
        {
            Debug.WriteLine("Clipboard.SetFiles: GlobalAlloc failed.");
            return false;
        }

        var ptr = NativeMethods.GlobalLock(hGlobal);
        if (ptr == 0)
        {
            NativeMethods.GlobalFree(hGlobal);
            Debug.WriteLine("Clipboard.SetFiles: GlobalLock failed.");
            return false;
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

        if (!TryOpenClipboard())
        {
            NativeMethods.GlobalFree(hGlobal);
            Debug.WriteLine("Clipboard.SetFiles: OpenClipboard failed (clipboard busy); original contents left untouched.");
            return false;
        }

        try
        {
            NativeMethods.EmptyClipboard();

            if (NativeMethods.SetClipboardData(NativeConstants.CF_HDROP, hGlobal) == 0)
            {
                NativeMethods.GlobalFree(hGlobal);
                Debug.WriteLine("Clipboard.SetFiles: SetClipboardData failed.");
                return false;
            }

            return true;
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

        if (!TryOpenClipboard())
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
    /// Returns true on success. The clipboard is only opened/emptied once the payload is fully
    /// prepared, so a failed write never leaves the clipboard cleared with nothing to replace it.
    /// </summary>
    public static bool SetHtml(string html)
    {
        ArgumentNullException.ThrowIfNull(html);

        var cfHtml = GetCfHtml();
        var payload = BuildCfHtmlPayload(html);
        var payloadBytes = Encoding.UTF8.GetBytes(payload + '\0'); // include null terminator

        var hGlobal = NativeMethods.GlobalAlloc(NativeConstants.GHND, (nuint)payloadBytes.Length);
        if (hGlobal == 0)
        {
            Debug.WriteLine("Clipboard.SetHtml: GlobalAlloc failed.");
            return false;
        }

        var ptr = NativeMethods.GlobalLock(hGlobal);
        if (ptr == 0)
        {
            NativeMethods.GlobalFree(hGlobal);
            Debug.WriteLine("Clipboard.SetHtml: GlobalLock failed.");
            return false;
        }

        try
        {
            Marshal.Copy(payloadBytes, 0, ptr, payloadBytes.Length);
        }
        finally
        {
            NativeMethods.GlobalUnlock(hGlobal);
        }

        if (!TryOpenClipboard())
        {
            NativeMethods.GlobalFree(hGlobal);
            Debug.WriteLine("Clipboard.SetHtml: OpenClipboard failed (clipboard busy); original contents left untouched.");
            return false;
        }

        try
        {
            NativeMethods.EmptyClipboard();

            if (NativeMethods.SetClipboardData(cfHtml, hGlobal) == 0)
            {
                NativeMethods.GlobalFree(hGlobal);
                Debug.WriteLine("Clipboard.SetHtml: SetClipboardData failed.");
                return false;
            }

            return true;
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

    /// <summary>
    /// Writes <paramref name="text"/> as Unicode text and <paramref name="data"/> under the registered
    /// <paramref name="format"/> in one clipboard update. Returns true on success. Returns false, leaving the
    /// clipboard as it was, when <paramref name="format"/> is 0, <paramref name="data"/> is empty, a block cannot be
    /// prepared or the clipboard stays busy; also returns false when the system refuses a format after the update began.
    /// </summary>
    public static bool SetTextAndData(string text, uint format, ReadOnlySpan<byte> data)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (format == 0 || data.IsEmpty)
        {
            Debug.WriteLine("Clipboard.SetTextAndData: no format or an empty payload; nothing written.");
            return false;
        }

        var hText = NativeMethods.GlobalAlloc(NativeConstants.GHND, (nuint)((text.Length + 1) * 2));
        if (hText == 0)
        {
            Debug.WriteLine("Clipboard.SetTextAndData: GlobalAlloc failed for the text.");
            return false;
        }

        var textPtr = NativeMethods.GlobalLock(hText);
        if (textPtr == 0)
        {
            NativeMethods.GlobalFree(hText);
            Debug.WriteLine("Clipboard.SetTextAndData: GlobalLock failed for the text.");
            return false;
        }

        try
        {
            Marshal.Copy(text.ToCharArray(), 0, textPtr, text.Length);
        }
        finally
        {
            NativeMethods.GlobalUnlock(hText);
        }

        var hData = NativeMethods.GlobalAlloc(NativeConstants.GHND, (nuint)data.Length);
        if (hData == 0)
        {
            NativeMethods.GlobalFree(hText);
            Debug.WriteLine("Clipboard.SetTextAndData: GlobalAlloc failed for the data.");
            return false;
        }

        var dataPtr = NativeMethods.GlobalLock(hData);
        if (dataPtr == 0)
        {
            NativeMethods.GlobalFree(hData);
            NativeMethods.GlobalFree(hText);
            Debug.WriteLine("Clipboard.SetTextAndData: GlobalLock failed for the data.");
            return false;
        }

        try
        {
            Marshal.Copy(data.ToArray(), 0, dataPtr, data.Length);
        }
        finally
        {
            NativeMethods.GlobalUnlock(hData);
        }

        if (!TryOpenClipboard())
        {
            NativeMethods.GlobalFree(hData);
            NativeMethods.GlobalFree(hText);
            Debug.WriteLine("Clipboard.SetTextAndData: OpenClipboard failed (clipboard busy); original contents left untouched.");
            return false;
        }

        try
        {
            NativeMethods.EmptyClipboard();

            if (NativeMethods.SetClipboardData(NativeConstants.CF_UNICODETEXT, hText) == 0)
            {
                NativeMethods.GlobalFree(hText);
                NativeMethods.GlobalFree(hData);
                Debug.WriteLine("Clipboard.SetTextAndData: SetClipboardData failed for the text.");
                return false;
            }

            // The system owns the accepted text block now, so only the refused data block is freed.
            if (NativeMethods.SetClipboardData(format, hData) == 0)
            {
                NativeMethods.GlobalFree(hData);
                Debug.WriteLine("Clipboard.SetTextAndData: SetClipboardData failed for the data.");
                return false;
            }

            return true;
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    /// <summary>
    /// Returns a copy of the clipboard's bytes in <paramref name="format"/>, or null when the clipboard lacks that
    /// format, cannot be opened, or holds no readable or a zero-sized block for it.
    /// </summary>
    public static byte[]? GetData(uint format)
    {
        if (!NativeMethods.IsClipboardFormatAvailable(format))
            return null;

        if (!TryOpenClipboard())
            return null;
        try
        {
            var hData = NativeMethods.GetClipboardData(format);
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

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

    const int OpenClipboardTimeoutMs = 500;
    const int OpenClipboardRetryDelayMs = 10;

    // This utility has no owning window, so OpenClipboard(NULL) is its normal mode. The clipboard is a
    // single machine-global lock that another process (or the shell, or a clipboard manager answering the
    // last change) can hold for a moment, so a failed open is routinely transient rather than a real
    // error. The wait is bounded by time, not attempts: a fixed handful of short sleeps gave up after
    // ~50 ms, less than one late thread wake on a loaded machine.
    static bool TryOpenClipboard()
    {
        var deadline = Environment.TickCount64 + OpenClipboardTimeoutMs;
        while (true)
        {
            if (NativeMethods.OpenClipboard(0))
                return true;
            if (Environment.TickCount64 >= deadline)
                return false;
            Thread.Sleep(OpenClipboardRetryDelayMs);
        }
    }

    static string GetText() => TryGetText(out var text) && text is not null ? text : "";

    // Returns true on success. The clipboard is only opened/emptied once the payload is fully
    // prepared (GlobalAlloc/GlobalLock/copy all succeed), so a write that fails after that point
    // never leaves the clipboard cleared with nothing to replace it.
    static bool SetText(string text)
    {
        var bytes = (nuint)((text.Length + 1) * 2);
        var hGlobal = NativeMethods.GlobalAlloc(NativeConstants.GHND, bytes);
        if (hGlobal == 0)
        {
            Debug.WriteLine("Clipboard.SetText: GlobalAlloc failed.");
            return false;
        }

        var ptr = NativeMethods.GlobalLock(hGlobal);
        if (ptr == 0)
        {
            NativeMethods.GlobalFree(hGlobal);
            Debug.WriteLine("Clipboard.SetText: GlobalLock failed.");
            return false;
        }

        try
        {
            Marshal.Copy(text.ToCharArray(), 0, ptr, text.Length);
        }
        finally
        {
            NativeMethods.GlobalUnlock(hGlobal);
        }

        if (!TryOpenClipboard())
        {
            NativeMethods.GlobalFree(hGlobal);
            Debug.WriteLine("Clipboard.SetText: OpenClipboard failed (clipboard busy); original contents left untouched.");
            return false;
        }

        try
        {
            NativeMethods.EmptyClipboard();

            if (NativeMethods.SetClipboardData(NativeConstants.CF_UNICODETEXT, hGlobal) == 0)
            {
                NativeMethods.GlobalFree(hGlobal);
                Debug.WriteLine("Clipboard.SetText: SetClipboardData failed.");
                return false;
            }

            return true;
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
