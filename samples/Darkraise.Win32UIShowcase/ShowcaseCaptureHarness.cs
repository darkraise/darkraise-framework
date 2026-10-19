namespace Darkraise.Win32UIShowcase;

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.Launcher;
using Darkraise.Win32UIShowcase.Shared;

/// <summary>
/// Dev-only capture harness (shared doc §2.9), following the demo's
/// <c>DRUI_CAPTURE_DIR</c> pattern: when the environment variable is set, the app
/// captures the launcher and then each showcase app window in both themes
/// (dark, then light), writes PNGs plus a manifest, and exits.
/// </summary>
internal sealed partial class ShowcaseCaptureHarness
{
    private readonly Window _launcherWindow;
    private readonly string _outDir;
    private readonly System.Text.StringBuilder _manifest = new();

    private static readonly (string Name, AppTheme Mode)[] Modes = [("dark", AppTheme.Dark), ("light", AppTheme.Light)];

    // Before every capture the animations advance by this much, in whole frames of a pinned clock: longer than any
    // finite animation (the longest motion token is 320 ms), so each has finished, and an endless one stands at a
    // phase that depends only on the walk, not on how the timers fell (ERR-56).
    private static readonly TimeSpan CaptureAdvance = TimeSpan.FromSeconds(1);

    // The owner's cursor, put back when the walk ends; the walk parks it outside each window it captures.
    private ScreenPoint? _cursorAtStart;

    private ShowcaseCaptureHarness(Window launcherWindow, string outDir)
    {
        _launcherWindow = launcherWindow;
        _outDir = outDir;
    }

    /// <summary>Start the harness if DRUI_CAPTURE_DIR is set. Returns true if capture mode is active.</summary>
    public static bool TryStart(Window launcherWindow)
    {
        var dir = Environment.GetEnvironmentVariable("DRUI_CAPTURE_DIR");
        if (string.IsNullOrWhiteSpace(dir))
            return false;

        Directory.CreateDirectory(dir);
        // From here on only a capture moves an animation, so two runs capture the same frame of it.
        AnimationClock.Pin();
        var harness = new ShowcaseCaptureHarness(launcherWindow, dir);
        if (GetCursorPos(out var cursor))
            harness._cursorAtStart = cursor;
        harness.ScheduleAfter(700, () => harness.RunTarget(-1, 0));
        return true;
    }

    // ── Walk: target -1 = the launcher, then every ShowcaseApps entry; both modes each ──
    private void RunTarget(int targetIdx, int modeIdx)
    {
        if (targetIdx >= ShowcaseApps.All.Count)
        {
            Finish();
            return;
        }
        if (modeIdx >= Modes.Length)
        {
            // Restore the boot theme, close the finished app window, advance.
            ThemeManager.SetTheme(AppTheme.Dark);
            if (targetIdx >= 0 && ShowcaseWindows.Get(ShowcaseApps.All[targetIdx].Key) is { } done)
                done.Close();
            RunTarget(targetIdx + 1, 0);
            return;
        }

        var (modeName, mode) = Modes[modeIdx];
        string targetName;
        Window window;
        if (targetIdx < 0)
        {
            targetName = "launcher";
            window = _launcherWindow;
        }
        else
        {
            var app = ShowcaseApps.All[targetIdx];
            targetName = app.Key;
            window = app.Open(); // idempotent: activates when already open
        }

        // Out of the window now that it exists, so nothing on it is hovered; the settle time lets the leave arrive.
        ParkPointer(window);
        ThemeManager.SetTheme(mode);
        ForceRepaint(window);
        ScheduleAfter(
            targetIdx < 0 ? 400 : ShowcaseApps.All[targetIdx].CaptureSettleMs,
            () =>
            {
                AnimationClock.Advance(window, CaptureAdvance);
                ForceRepaint(window);
                var file = Path.Combine(_outDir, $"{targetName}_{modeName}.png");
                try
                {
                    var center = CaptureToPng(window, file);
                    _manifest.AppendLine($"{targetName}\t{modeName}\t{Path.GetFileName(file)}\tcenter=#{center}");
                }
                catch (Exception ex)
                {
                    _manifest.AppendLine($"{targetName}\t{modeName}\tERROR: {ex.Message}");
                }
                RunTarget(targetIdx, modeIdx + 1);
            }
        );
    }

    private void Finish()
    {
        ShowcaseWindows.CloseAll();
        try
        {
            File.WriteAllText(Path.Combine(_outDir, "manifest.tsv"), _manifest.ToString());
        }
        catch { }
        if (_cursorAtStart is { } cursor)
            SetCursorPos(cursor.X, cursor.Y);
        MessageLoop.Exit();
    }

    private static void ForceRepaint(Window window)
    {
        // RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW
        RedrawWindow(window.Handle, IntPtr.Zero, IntPtr.Zero, 0x0001 | 0x0004 | 0x0080 | 0x0100);
    }

    // The real cursor stands wherever its owner left it, and a window under it shows hover. The primary screen's
    // last pixel is outside the window unless the window reaches that corner; then its first pixel is used.
    private static void ParkPointer(Window window)
    {
        int x = GetSystemMetrics(SmCxScreen) - 1;
        int y = GetSystemMetrics(SmCyScreen) - 1;
        if (GetWindowRect(window.Handle, out var rect) && x >= rect.Left && x < rect.Right && y >= rect.Top && y < rect.Bottom)
            (x, y) = (0, 0);
        SetCursorPos(x, y);
    }

    /// <summary>One-shot timer that posts <paramref name="action"/> to the UI thread after <paramref name="ms"/>.</summary>
    private void ScheduleAfter(int ms, Action action)
    {
        System.Threading.Timer? timer = null;
        timer = new System.Threading.Timer(
            _ =>
            {
                timer!.Dispose();
                MessageLoop.BeginInvoke(action);
            },
            null,
            ms,
            Timeout.Infinite
        );
    }

    // ── Capture: render the visual tree offscreen, encode PNG (demo CaptureHarness pattern) ──
    private static string CaptureToPng(Window window, string path)
    {
        byte[]? pixels = window.CaptureClient(out int w, out int h);
        if (pixels is null)
            throw new InvalidOperationException("CaptureClient returned null (zero-size client).");

        byte[] png = EncodePng(pixels, w, h);
        File.WriteAllBytes(path, png);

        int ci = (h / 2 * w + w / 2) * 4;
        return $"{pixels[ci + 2]:X2}{pixels[ci + 1]:X2}{pixels[ci]:X2}";
    }

    // ── Minimal PNG encoder: truecolor RGB, zlib stored (uncompressed) blocks ─
    private static byte[] EncodePng(byte[] bgra, int width, int height)
    {
        int stride = width * 3;
        byte[] raw = new byte[height * (stride + 1)];
        int ri = 0;
        for (int y = 0; y < height; y++)
        {
            raw[ri++] = 0; // filter: none
            int rowStart = y * width * 4;
            for (int x = 0; x < width; x++)
            {
                int p = rowStart + x * 4;
                raw[ri++] = bgra[p + 2]; // R
                raw[ri++] = bgra[p + 1]; // G
                raw[ri++] = bgra[p + 0]; // B
            }
        }

        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 2; // colour type: truecolor
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(ms, "IHDR", ihdr);

        using var idat = new MemoryStream();
        idat.WriteByte(0x78); // CMF
        idat.WriteByte(0x01); // FLG
        int offset = 0;
        while (offset < raw.Length)
        {
            int len = Math.Min(65535, raw.Length - offset);
            bool last = offset + len >= raw.Length;
            idat.WriteByte((byte)(last ? 1 : 0)); // BFINAL, BTYPE=00 stored
            idat.WriteByte((byte)(len & 0xFF));
            idat.WriteByte((byte)((len >> 8) & 0xFF));
            int nlen = (~len) & 0xFFFF;
            idat.WriteByte((byte)(nlen & 0xFF));
            idat.WriteByte((byte)((nlen >> 8) & 0xFF));
            idat.Write(raw, offset, len);
            offset += len;
        }
        uint adler = Adler32(raw);
        Span<byte> adlerBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(adlerBytes, adler);
        idat.Write(adlerBytes);
        WriteChunk(ms, "IDAT", idat.ToArray());

        WriteChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        byte[] typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(data);
        uint crc = Crc32(typeBytes, data);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        s.Write(crcBytes);
    }

    private static uint Adler32(byte[] data)
    {
        const uint MOD = 65521;
        uint a = 1,
            b = 0;
        foreach (byte d in data)
        {
            a = (a + d) % MOD;
            b = (b + a) % MOD;
        }
        return (b << 16) | a;
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static uint Crc32(byte[] type, byte[] data)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte b in type)
            c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        foreach (byte b in data)
            c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFF;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RedrawWindow(IntPtr hwnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

    private const int SmCxScreen = 0;
    private const int SmCyScreen = 1;

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr hwnd, out ScreenRect rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out ScreenPoint point);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetCursorPos(int x, int y);

    [StructLayout(LayoutKind.Sequential)]
    private record struct ScreenPoint(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    private record struct ScreenRect(int Left, int Top, int Right, int Bottom);
}
