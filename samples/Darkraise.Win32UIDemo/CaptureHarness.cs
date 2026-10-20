namespace Darkraise.Win32UIDemo;

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

/// <summary>
/// Dev-only visual-regression harness. When the <c>DRUI_CAPTURE_DIR</c>
/// environment variable is set, the app walks every demo page across a matrix
/// of presets/modes, captures the window to a PNG, then exits. Pure Win32 +
/// a hand-rolled PNG encoder so it stays NativeAOT-friendly (no System.Drawing).
/// </summary>
internal sealed partial class CaptureHarness
{
    private readonly Window _window;
    private readonly ShellViewModel _shell;
    private readonly string _outDir;
    private readonly (string Name, ThemePreset Preset)[] _presets;
    private readonly (string Name, AppTheme Mode)[] _modes;
    private readonly int[] _pageIndices;
    private readonly Radius? _radius;
    private readonly string[] _states;

    // DRUI_CAPTURE_SURFACE: a capture under another surface palette than the demo's own Neutral.
    private readonly SurfacePalette? _surface;

    // The demo saves its theme on every change. Held for the whole walk, so the modes, radius and palette the walk
    // sets never reach the saved theme, even when tools/capture.sh kills the run at its timeout (ER-FR-02).
    private IDisposable? _themePersistence;

    // How long a page gets between navigation and its capture, for the work it starts. A page that starts an engine
    // and opens a document needs more than the default. The page transition itself finishes in Capture's advance.
    private readonly int _settleMs;
    private readonly System.Text.StringBuilder _manifest = new();

    // Before every capture the animations advance by this much, in whole frames of a pinned clock: longer than any
    // finite animation (the longest motion token is 320 ms), so each has finished, and an endless one (a busy
    // spinner) stands at a phase that depends only on the walk, not on how the timers fell (ERR-56).
    private static readonly TimeSpan CaptureAdvance = TimeSpan.FromSeconds(1);

    // The owner's cursor, put back when the walk ends; the walk parks it outside the window.
    private ScreenPoint? _cursorAtStart;

    private CaptureHarness(Window window, ShellViewModel shell, string outDir)
    {
        _window = window;
        _shell = shell;
        _outDir = outDir;

        _presets = ParsePresets(Environment.GetEnvironmentVariable("DRUI_CAPTURE_PRESETS"));
        _modes = ParseModes(Environment.GetEnvironmentVariable("DRUI_CAPTURE_MODES"));
        _pageIndices = ParsePages(
            Environment.GetEnvironmentVariable("DRUI_CAPTURE_PAGES"),
            [.. shell.Pages.Select(p => p.Label)]
        );
        _radius = Enum.TryParse<Radius>(Environment.GetEnvironmentVariable("DRUI_RADIUS"), true, out var r) ? r : null;
        _states =
        [
            .. (Environment.GetEnvironmentVariable("DRUI_CAPTURE_STATES") ?? "").Split(
                ',',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            ),
        ];
        _surface =
            Enum.TryParse<SurfacePalette>(Environment.GetEnvironmentVariable("DRUI_CAPTURE_SURFACE"), true, out var palette)
            && Enum.IsDefined(palette)
            && palette != SurfacePalette.Custom
                ? palette
                : null;
        _settleMs =
            int.TryParse(Environment.GetEnvironmentVariable("DRUI_CAPTURE_SETTLE_MS"), out int settle) && settle > 0
                ? settle
                : 240;
    }

    /// <summary>
    /// True once the harness has started. A page reads it while it is built, for a setting only a capture needs, such
    /// as the image editor's kept frame copy.
    /// </summary>
    internal static bool IsActive { get; private set; }

    /// <summary>Start the harness if DRUI_CAPTURE_DIR is set. Returns true if capture mode is active.</summary>
    public static bool TryStart(Window window, ShellViewModel shell)
    {
        var dir = Environment.GetEnvironmentVariable("DRUI_CAPTURE_DIR");
        if (string.IsNullOrWhiteSpace(dir))
            return false;

        Directory.CreateDirectory(dir);
        IsActive = true;
        // From here on only Capture moves an animation, so two runs capture the same frame of it.
        AnimationClock.Pin();
        var harness = new CaptureHarness(window, shell, dir);
        harness._themePersistence = DarkraiseApplication.Current?.SuspendThemePersistence();
        if (GetCursorPos(out var cursor))
            harness._cursorAtStart = cursor;
        // Let the first frame settle, then begin the walk.
        harness.ScheduleAfter(700, () => harness.RunCell(0, 0, 0));
        return true;
    }

    // ── Capture state machine: iterate preset × mode × page ────────────────
    private void RunCell(int presetIdx, int modeIdx, int pageIdx)
    {
        if (presetIdx >= _presets.Length)
        {
            Finish();
            return;
        }
        if (modeIdx >= _modes.Length)
        {
            RunCell(presetIdx + 1, 0, 0);
            return;
        }
        if (pageIdx >= _pageIndices.Length)
        {
            RunCell(presetIdx, modeIdx + 1, 0);
            return;
        }

        var (presetName, preset) = _presets[presetIdx];
        var (modeName, mode) = _modes[modeIdx];
        int page = _pageIndices[pageIdx];

        // Out of the window before the page arrives, so nothing on it comes out hovered. A page with states may move
        // the cursor while it enters one; it puts the cursor back here.
        ParkPointer();

        // Apply theme axes, then navigate. Both mutate the live shell.
        ThemeManager.SetTheme(mode);
        ThemeManager.SetPreset(preset);
        if (_radius is { } rad)
            ThemeManager.SetRadius(rad);
        if (_surface is { } surface)
            ThemeManager.SetSurface(surface);
        _ = _shell.NavigateAsync(_shell.Pages[page].Key);
        // Before the settle, so what the page's own animations change (a panel's slide, a group's height) is in place
        // while the page does its follow-up work, not only inside the capture.
        AnimationClock.Advance(_window, CaptureAdvance);

        // Force a synchronous repaint (main window + native children), give the page its settle time, then capture
        // and advance.
        ForceRepaint();
        ScheduleAfter(
            _settleMs,
            () =>
            {
                var label = _shell.Pages[page].Label;
                var stem = $"{presetName}_{modeName}_{page:D3}_{Sanitize(label)}";
                var prefix = $"{presetName}\t{modeName}\t{page:D3}";
                WhenReady(
                    prefix,
                    label,
                    () =>
                    {
                        if (FindPart<ICaptureStates>(_window) is { } states)
                        {
                            RunState(
                                states,
                                SelectStates(states.States),
                                0,
                                stem,
                                prefix,
                                label,
                                () => RunCell(presetIdx, modeIdx, pageIdx + 1)
                            );
                            return;
                        }
                        Capture(stem, prefix, label);
                        RunCell(presetIdx, modeIdx, pageIdx + 1);
                    }
                );
            }
        );
    }

    private void Capture(string stem, string prefix, string label)
    {
        AnimationClock.Advance(_window, CaptureAdvance);
        ForceRepaint();
        var file = Path.Combine(_outDir, stem + ".png");
        try
        {
            var center = CaptureToPng(file);
            _manifest.AppendLine($"{prefix}\t{label}\t{Path.GetFileName(file)}\tcenter=#{center}");
        }
        catch (Exception ex)
        {
            _manifest.AppendLine($"{prefix}\t{label}\tERROR: {ex.Message}");
        }
    }

    // One state at a time: enter it, wait for the page to say it is there, settle, capture, then the next. A
    // state that fails or never finishes entering is recorded as an error and the walk moves on.
    private void RunState(ICaptureStates page, string[] states, int index, string stem, string prefix, string label, Action done)
    {
        if (index >= states.Length)
        {
            Task leaving;
            try
            {
                leaving = page.LeaveAsync().WaitAsync(StateTimeout);
            }
            catch (Exception ex)
            {
                leaving = Task.FromException(ex);
            }
            leaving.ContinueWith(
                t =>
                    MessageLoop.BeginInvoke(() =>
                    {
                        if (t.Exception is { } failure)
                            _manifest.AppendLine($"{prefix}	{label} [leave]	ERROR: {failure.GetBaseException().Message}");
                        done();
                    }),
                TaskScheduler.Default
            );
            return;
        }

        string state = states[index];
        string stateLabel = $"{label} [{state}]";
        Task entering;
        try
        {
            entering = page.EnterAsync(state).WaitAsync(StateTimeout);
        }
        catch (Exception ex)
        {
            entering = Task.FromException(ex);
        }

        entering.ContinueWith(
            t =>
                MessageLoop.BeginInvoke(() =>
                {
                    if (t.Exception is { } failure)
                    {
                        _manifest.AppendLine($"{prefix}\t{stateLabel}\tERROR: {failure.GetBaseException().Message}");
                        RunState(page, states, index + 1, stem, prefix, label, done);
                        return;
                    }
                    // The state's own animations finish before its settle, as a page's do after navigation.
                    AnimationClock.Advance(_window, CaptureAdvance);
                    ForceRepaint();
                    ScheduleAfter(
                        _settleMs,
                        () =>
                        {
                            Capture($"{stem}__{Sanitize(state)}", prefix, stateLabel);
                            RunState(page, states, index + 1, stem, prefix, label, done);
                        }
                    );
                }),
            TaskScheduler.Default
        );
    }

    private static readonly TimeSpan StateTimeout = TimeSpan.FromSeconds(15);

    private string[] SelectStates(IReadOnlyList<string> all) =>
        _states.Length == 0 ? [.. all] : [.. all.Where(s => _states.Contains(s, StringComparer.OrdinalIgnoreCase))];

    internal static T? FindPart<T>(Control control)
        where T : class
    {
        if (control is T part)
            return part;
        if (control is ContainerControl container)
            foreach (var child in container.Children)
                if (FindPart<T>(child) is { } found)
                    return found;
        return null;
    }

    // A page that says when its picture has arrived is waited for, then given its settle time again for what follows
    // the first picture (an editor's fitted frame lands just after its first one). A page that fails or never gets
    // there is recorded as an error and captured as it is, so the walk moves on.
    private void WhenReady(string prefix, string label, Action next)
    {
        if (FindPart<ICaptureReady>(_window) is not { } ready)
        {
            next();
            return;
        }
        Task waiting;
        try
        {
            waiting = ready.WhenReadyAsync().WaitAsync(StateTimeout);
        }
        catch (Exception ex)
        {
            waiting = Task.FromException(ex);
        }
        waiting.ContinueWith(
            t =>
                MessageLoop.BeginInvoke(() =>
                {
                    if (t.Exception is { } failure)
                        _manifest.AppendLine($"{prefix}\t{label} [ready]\tERROR: {failure.GetBaseException().Message}");
                    ScheduleAfter(_settleMs, next);
                }),
            TaskScheduler.Default
        );
    }

    private void Finish()
    {
        // Nothing to put back: the walk's theme changes were never saved, and the save at exit writes the theme the
        // demo started with.
        _themePersistence?.Dispose();
        try
        {
            File.WriteAllText(Path.Combine(_outDir, "manifest.tsv"), _manifest.ToString());
        }
        catch { }
        if (_cursorAtStart is { } cursor)
            SetCursorPos(cursor.X, cursor.Y);
        MessageLoop.Exit();
    }

    private void ForceRepaint()
    {
        // RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW
        RedrawWindow(_window.Handle, IntPtr.Zero, IntPtr.Zero, 0x0001 | 0x0004 | 0x0080 | 0x0100);
    }

    // The capture window is hidden, but after a scroll or a zoom the router maps the live cursor into it, so a control
    // under the cursor could come out hovered. The primary screen's last pixel is outside the window unless the window
    // reaches that corner; then its first pixel is used.
    private void ParkPointer()
    {
        int x = GetSystemMetrics(SmCxScreen) - 1;
        int y = GetSystemMetrics(SmCyScreen) - 1;
        if (GetWindowRect(_window.Handle, out var rect) && x >= rect.Left && x < rect.Right && y >= rect.Top && y < rect.Bottom)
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

    // ── Capture: render the visual tree offscreen, encode PNG ───────────────
    // Window.CaptureClient renders via a CPU DC render target, independent of
    // the live window's GPU/DWM presentation, so captures are reliable even in
    // headless/CI runs where the on-screen surface is unavailable. Returns the
    // centre pixel as a hex string for a quick "did it render" sanity check.
    private string CaptureToPng(string path)
    {
        byte[]? pixels = _window.CaptureClient(out int w, out int h);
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
        // Build raw filtered scanlines: each row = filter byte (0) + RGB triples.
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

        // IHDR
        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 2; // colour type: truecolor
        ihdr[10] = 0; // compression
        ihdr[11] = 0; // filter
        ihdr[12] = 0; // interlace
        WriteChunk(ms, "IHDR", ihdr);

        // IDAT: zlib wrapper + stored deflate blocks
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

    // ── Env parsing ────────────────────────────────────────────────────────
    private static (string, ThemePreset)[] ParsePresets(string? csv)
    {
        // Default is the only preset; any requested name resolves to it.
        if (string.IsNullOrWhiteSpace(csv))
            return [("default", ThemePreset.Default)];
        return
        [
            .. csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(part => (part.ToLowerInvariant(), ThemePreset.Default)),
        ];
    }

    private static (string, AppTheme)[] ParseModes(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
            return [("dark", AppTheme.Dark)];
        var list = new List<(string, AppTheme)>();
        foreach (var part in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            list.Add(
                (
                    part.ToLowerInvariant(),
                    part.Equals("light", StringComparison.OrdinalIgnoreCase) ? AppTheme.Light : AppTheme.Dark
                )
            );
        return [.. list];
    }

    // Accepts zero-based indices or page labels (case-insensitive), mixed. A non-empty list that
    // matches nothing yields an empty walk rather than every page, so a typo cannot turn a
    // one-page capture into a seventy-page run.
    internal static int[] ParsePages(string? csv, IReadOnlyList<string> labels)
    {
        if (string.IsNullOrWhiteSpace(csv))
            return [.. Enumerable.Range(0, labels.Count)];
        var list = new List<int>();
        foreach (var part in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(part, out int i))
            {
                if (i >= 0 && i < labels.Count)
                    list.Add(i);
                continue;
            }
            for (int j = 0; j < labels.Count; j++)
                if (string.Equals(labels[j], part, StringComparison.OrdinalIgnoreCase))
                    list.Add(j);
        }
        return [.. list];
    }

    private static string Sanitize(string name)
    {
        Span<char> buf = stackalloc char[name.Length];
        for (int i = 0; i < name.Length; i++)
            buf[i] = char.IsLetterOrDigit(name[i]) ? name[i] : '-';
        return new string(buf);
    }

    // ── P/Invoke ───────────────────────────────────────────────────────────
    // RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW — forces the
    // tree to lay out / settle before the offscreen render.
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
