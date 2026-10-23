using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Capture;

/// <summary>
/// The full-screen capture overlay: a topmost popup over the virtual screen, on a thread of its own, painting a
/// snapshot taken before it appeared and forwarding the mouse and keys to a gesture, which decides the result.
/// </summary>
/// <remarks>
/// A button press takes mouse capture until its release, and a pick, a cancel or a fault destroys the window only after
/// the release has been handled, so no press or release reaches a window beneath.
/// </remarks>
internal sealed unsafe class CaptureOverlay : IDisposable
{
    const uint WM_APP = 0x8000;
    const uint WM_APP_POSTED = WM_APP + 1;
    const uint WM_APP_CANCEL = WM_APP + 2;
    const uint WM_APP_CLOSE = WM_APP + 3;
    const uint WM_CAPTURECHANGED = 0x0215;
    const uint MDT_EFFECTIVE_DPI = 0;
    const int LeftButton = 1;
    const int RightButton = 2;
    const int HighlightWidth = 3;
    const int SelectionWidth = 2;
    const int CardPadding = 6;
    const int CardOffset = 16;
    const int FontPoints = 9;

    // One overlay per thread, so the window procedure needs no lookup table.
    [ThreadStatic]
    static CaptureOverlay? t_current;

    readonly ConcurrentQueue<Action> _posted = new();
    readonly CapturePalette _palette;
    CaptureGesture? _gesture;
    nint _window;
    AutoRect _screen;
    AutoPoint _cursor;
    Frame _frame = Frame.None;
    ImageData _snapshot = ImageData.Empty;
    nint _backDc;
    nint _backBitmap;
    nint _backOld;
    nint _backBits;
    nint _lensDc;
    nint _lensBitmap;
    nint _lensOld;
    nint _lensBits;
    nint _font;
    nint _fontOld;
    uint _fontDpi;
    int _held;
    bool _closing;
    bool _cancelled;
    Exception? _error;

    CaptureOverlay(CapturePalette palette) => _palette = palette;

    /// <summary>Called on the overlay thread once it is shown, with its window and whether it holds the keyboard.</summary>
    internal static Action<nint, bool>? ShownForTest { get; set; }

    /// <summary>The process whose windows the hit test skips: null for the calling process, 0 for none.</summary>
    internal static uint? ExcludedProcessForTest { get; set; }

    /// <summary>
    /// Shows the overlay on a new thread until the gesture ends or the user cancels; the task completes with the
    /// gesture's result, null on a cancel, or its fault.
    /// </summary>
    internal static Task<T?> RunAsync<T>(
        Func<CaptureContext, CaptureGesture<T>> createGesture,
        CancellationToken cancellationToken
    )
        where T : class
    {
        // Read here, on the caller's thread: the theme is initialised and changed there, and nothing orders those
        // writes before a read on the overlay's thread; starting that thread publishes this copy to it.
        return RunAsync(createGesture, CapturePalette.Current, cancellationToken);
    }

    /// <summary>Shows the overlay as the overload without a palette does, painting with <paramref name="palette"/>.</summary>
    internal static Task<T?> RunAsync<T>(
        Func<CaptureContext, CaptureGesture<T>> createGesture,
        CapturePalette palette,
        CancellationToken cancellationToken
    )
        where T : class
    {
        if (cancellationToken.IsCancellationRequested)
            return Task.FromResult<T?>(null);
        var completion = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var excludedProcess = ExcludedProcessForTest ?? (uint)Environment.ProcessId;
        var thread = new Thread(() =>
        {
            CaptureOverlay overlay;
            try
            {
                overlay = new CaptureOverlay(palette);
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
                return;
            }
            try
            {
                overlay.Run(createGesture, excludedProcess, cancellationToken);
            }
            catch (Exception exception)
            {
                overlay._error ??= exception;
            }
            try
            {
                overlay.Dispose();
            }
            catch (Exception exception)
            {
                overlay._error ??= exception;
            }
            if (overlay._error is { } error)
                completion.TrySetException(error);
            else if (overlay._gesture?.Fault is { } fault)
                completion.TrySetException(fault);
            else
                completion.TrySetResult(overlay._cancelled ? null : ((CaptureGesture<T>?)overlay._gesture)?.Result);
        })
        {
            IsBackground = true,
            Name = "Capture overlay",
        };
        thread.Start();
        return completion.Task;
    }

    /// <summary>Disposes the gesture, on the overlay thread.</summary>
    public void Dispose() => _gesture?.Dispose();

    void Run(Func<CaptureContext, CaptureGesture> createGesture, uint excludedProcess, CancellationToken cancellationToken)
    {
        CaptureNative.UsePerMonitorV2();
        t_current = this;
        var instance = NativeMethods.GetModuleHandle(null);
        var className = $"DarkraiseCapture_{Guid.NewGuid():N}";
        var registered = false;
        var cancellation = default(CancellationTokenRegistration);
        try
        {
            // One read of the bounds sizes both the window and the snapshot, so a monitor change between two reads
            // cannot leave them different sizes.
            _screen = ScreenCapture.VirtualScreenRect;
            var snapshot = ScreenCapture.CaptureVirtualScreen(_screen, NativeMethods.BitBlt);
            CreateSurfaces(snapshot);
            var cross = NativeMethods.LoadCursorW(0, CaptureNative.IDC_CROSS);
            fixed (char* name = className)
            {
                var windowClass = new WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(WNDCLASSEXW),
                    style = CaptureNative.CS_DBLCLKS,
                    lpfnWndProc = (nint)(delegate* unmanaged<nint, uint, nint, nint, nint>)&WindowProc,
                    hInstance = instance,
                    hCursor = cross,
                    lpszClassName = (nint)name,
                };
                registered = NativeMethods.RegisterClassExW(ref windowClass) != 0;
            }
            if (!registered)
                throw new InvalidOperationException("The capture overlay's window class could not be registered.");
            var window = NativeMethods.CreateWindowExW(
                NativeConstants.WS_EX_TOPMOST | NativeConstants.WS_EX_TOOLWINDOW,
                className,
                "Capture",
                NativeConstants.WS_POPUP,
                _screen.Left,
                _screen.Top,
                _screen.Width,
                _screen.Height,
                0,
                0,
                instance,
                0
            );
            if (window == 0)
                throw new InvalidOperationException("The capture overlay's window could not be created.");
            _window = window;
            var context = new CaptureContext(
                snapshot,
                _screen,
                point => CaptureHitTest.WindowBelow(window, point, DesktopWindows.Instance, excludedProcess),
                CaptureContext.Facts,
                Post
            );
            _gesture = createGesture(context);
            cancellation = cancellationToken.Register(() => _ = NativeMethods.PostMessage(window, WM_APP_CANCEL, 0, 0));
            _ = NativeMethods.GetCursorPos(out var cursor);
            _cursor = new AutoPoint(cursor.X, cursor.Y);
            _ = NativeMethods.ShowWindow(window, CaptureNative.SW_SHOW);
            _ = NativeMethods.SetCursor(cross);
            var keyboard = TakeForeground();
            context.KeyboardAvailable = keyboard;
            Refresh();
            ShownForTest?.Invoke(window, keyboard);
            while (NativeMethods.GetMessage(out var message, 0, 0, 0) > 0)
            {
                _ = NativeMethods.TranslateMessage(in message);
                _ = NativeMethods.DispatchMessageW(in message);
            }
        }
        finally
        {
            cancellation.Dispose();
            if (_window != 0 && NativeMethods.IsWindow(_window))
                _ = NativeMethods.DestroyWindow(_window);
            DeleteSurfaces();
            if (registered)
                _ = NativeMethods.UnregisterClassW(className, instance);
            t_current = null;
        }
    }

    [UnmanagedCallersOnly]
    static nint WindowProc(nint window, uint message, nint wParam, nint lParam)
    {
        var overlay = t_current;
        if (overlay is null || overlay._window != window)
            return NativeMethods.DefWindowProcW(window, message, wParam, lParam);
        try
        {
            return overlay.Handle(message, wParam, lParam);
        }
        catch (Exception exception)
        {
            overlay._error ??= exception;
            // Destroying the window now would send a held button's release to the window beneath; Close waits for it.
            overlay.Close();
            return 0;
        }
    }

    nint Handle(uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case NativeConstants.WM_ERASEBKGND:
                return 1;
            case NativeConstants.WM_PAINT:
                Paint();
                return 0;
            case NativeConstants.WM_DESTROY:
                NativeMethods.PostQuitMessage(0);
                return 0;
            case WM_APP_CLOSE:
                // A press that arrived after the close was posted holds a button; its release posts the close again.
                if (_held == 0)
                    _ = NativeMethods.DestroyWindow(_window);
                return 0;
            case NativeConstants.WM_MOUSEMOVE:
                _cursor = Point(lParam);
                if (!_closing)
                    _gesture!.Move(_cursor);
                break;
            case NativeConstants.WM_LBUTTONDOWN:
                Press(LeftButton);
                _cursor = Point(lParam);
                if (!_closing)
                    _gesture!.LeftDown(_cursor);
                break;
            case NativeConstants.WM_LBUTTONDBLCLK:
                Press(LeftButton);
                _cursor = Point(lParam);
                if (!_closing)
                    _gesture!.DoubleClick(_cursor);
                break;
            case NativeConstants.WM_LBUTTONUP:
                _cursor = Point(lParam);
                try
                {
                    if (!_closing)
                        _gesture!.LeftUp(_cursor);
                }
                finally
                {
                    // Released even when the gesture throws, or the close that waits for this release never comes.
                    Release(LeftButton);
                }
                break;
            case NativeConstants.WM_RBUTTONDOWN:
                Press(RightButton);
                break;
            case NativeConstants.WM_RBUTTONUP:
                Cancel();
                Release(RightButton);
                break;
            case WM_CAPTURECHANGED:
                // Another window took the capture, so no release will reach the overlay.
                if (lParam != _window)
                    Release(LeftButton | RightButton);
                break;
            case NativeConstants.WM_KEYDOWN:
                if ((int)wParam == CaptureNative.VK_ESCAPE)
                    Cancel();
                else if (!_closing)
                    _gesture!.Key((int)wParam, (NativeMethods.GetKeyState(CaptureNative.VK_SHIFT) & 0x8000) != 0);
                break;
            case WM_APP_POSTED:
                while (!_closing && _posted.TryDequeue(out var action))
                    action();
                break;
            case WM_APP_CANCEL:
                Cancel();
                break;
            default:
                return NativeMethods.DefWindowProcW(_window, message, wParam, lParam);
        }
        if (!_closing)
        {
            if (_gesture!.IsDone)
                Close();
            else
                Refresh();
        }
        return 0;
    }

    void Post(Action action)
    {
        _posted.Enqueue(action);
        _ = NativeMethods.PostMessage(_window, WM_APP_POSTED, 0, 0);
    }

    void Cancel()
    {
        if (_closing)
            return;
        _cancelled = true;
        Close();
    }

    // Destroying the window while a button is down would send its release to the window beneath, so the close waits
    // for every held button's release; the posted message arrives after that release has been handled.
    void Close()
    {
        _closing = true;
        if (_held == 0)
            _ = NativeMethods.PostMessage(_window, WM_APP_CLOSE, 0, 0);
    }

    void Press(int button)
    {
        if (_held == 0)
            _ = NativeMethods.SetCapture(_window);
        _held |= button;
    }

    void Release(int button)
    {
        if (_held == 0)
            return;
        _held &= ~button;
        if (_held != 0)
            return;
        _ = NativeMethods.ReleaseCapture();
        if (_closing)
            _ = NativeMethods.PostMessage(_window, WM_APP_CLOSE, 0, 0);
    }

    bool TakeForeground()
    {
        _ = NativeMethods.SetForegroundWindow(_window);
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == _window)
            return true;
        var foregroundThread = foreground == 0 ? 0 : NativeMethods.GetWindowThreadProcessId(foreground, out _);
        var ownThread = NativeMethods.GetCurrentThreadId();
        if (
            foregroundThread != 0
            && foregroundThread != ownThread
            && CaptureNative.AttachThreadInput(ownThread, foregroundThread, true)
        )
        {
            try
            {
                _ = NativeMethods.SetForegroundWindow(_window);
            }
            finally
            {
                _ = CaptureNative.AttachThreadInput(ownThread, foregroundThread, false);
            }
        }
        return NativeMethods.GetForegroundWindow() == _window;
    }

    AutoPoint Point(nint lParam) =>
        CaptureGeometry.ToScreen(new AutoPoint((short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF)), _screen);

    AutoRect ToClient(AutoRect rect) => CaptureGeometry.ToClient(rect, _screen);

    void Refresh()
    {
        var frame = Layout(_gesture!.Scene, _cursor);
        Invalidate(CaptureGeometry.Union(_frame.Bounds, frame.Bounds));
        _frame = frame;
    }

    void Invalidate(AutoRect rect)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
            return;
        var client = ToClient(rect);
        var native = new RECT(client.Left, client.Top, client.Right, client.Bottom);
        _ = NativeMethods.InvalidateRect(_window, (nint)(&native), false);
    }

    Frame Layout(CaptureScene scene, AutoPoint cursor)
    {
        var bounds = AutoRect.Empty;
        if (scene.Highlight is { } highlight)
            bounds = CaptureGeometry.Union(bounds, highlight);
        if (scene.Selection is { } selection)
            bounds = CaptureGeometry.Union(bounds, selection.Inflate(SelectionWidth, SelectionWidth));
        if (scene.Card.Count == 0 && !scene.Magnifier)
            return new Frame(scene, cursor, AutoRect.Empty, AutoRect.Empty, 0, 0, bounds);
        var monitor = ScreenInfo.Of(cursor);
        var dpi = NativeMethods.GetDpiForMonitor(monitor.Handle, MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 ? dpiX : 96u;
        UseFont(dpi);
        var padding = Scale(CardPadding, dpi);
        var side = scene.Magnifier ? CaptureGeometry.MagnifierSide * CaptureGeometry.MagnifierZoom : 0;
        var widest = 0;
        var lineHeight = 0;
        foreach (var line in scene.Card)
        {
            var (lineWidth, height) = Measure(line);
            widest = Math.Max(widest, lineWidth);
            lineHeight = Math.Max(lineHeight, height);
        }
        // A long path would push the card off its monitor; DrawCard ends a cut line with an ellipsis.
        var width = CaptureGeometry.CardContentWidth(side, widest, monitor.Rect.Width, padding);
        var gap = side > 0 && scene.Card.Count > 0 ? padding : 0;
        var card = CaptureGeometry.CardRect(
            cursor,
            width + 2 * padding,
            side + gap + lineHeight * scene.Card.Count + 2 * padding,
            Scale(CardOffset, dpi),
            monitor.Rect
        );
        var magnifier = side > 0 ? AutoRect.FromXYWH(card.Left + padding, card.Top + padding, side, side) : AutoRect.Empty;
        return new Frame(scene, cursor, card, magnifier, padding, lineHeight, CaptureGeometry.Union(bounds, card));
    }

    static int Scale(int value, uint dpi) => (int)(value * dpi / 96);

    void UseFont(uint dpi)
    {
        if (_font != 0 && dpi == _fontDpi)
            return;
        var font = NativeMethods.CreateFontW(
            -(int)(FontPoints * dpi / 72),
            0,
            0,
            0,
            NativeMethods.FW_NORMAL,
            0,
            0,
            0,
            NativeConstants.DEFAULT_CHARSET,
            NativeMethods.OUT_DEFAULT_PRECIS,
            NativeMethods.CLIP_DEFAULT_PRECIS,
            NativeConstants.CLEARTYPE_QUALITY,
            NativeMethods.DEFAULT_PITCH,
            "Segoe UI"
        );
        if (font == 0)
            return;
        var previous = NativeMethods.SelectObject(_backDc, font);
        if (_font == 0)
            _fontOld = previous;
        else
            _ = NativeMethods.DeleteObject(_font);
        _font = font;
        _fontDpi = dpi;
    }

    (int Width, int Height) Measure(string line)
    {
        var rect = new RECT(0, 0, 0, 0);
        _ = NativeMethods.DrawTextW(
            _backDc,
            line,
            -1,
            ref rect,
            NativeMethods.DT_CALCRECT | NativeMethods.DT_SINGLELINE | CaptureNative.DT_NOPREFIX
        );
        return (rect.Right - rect.Left, rect.Bottom - rect.Top);
    }

    void Paint()
    {
        var hdc = NativeMethods.BeginPaint(_window, out var paint);
        try
        {
            var dirty = paint.rcPaint;
            var width = Math.Min(dirty.Right, _snapshot.Width) - dirty.Left;
            var height = Math.Min(dirty.Bottom, _snapshot.Height) - dirty.Top;
            if (width <= 0 || height <= 0)
                return;
            CopyRows(
                _snapshot,
                AutoRect.FromXYWH(dirty.Left, dirty.Top, width, height),
                _backBits,
                _snapshot.Width,
                dirty.Left,
                dirty.Top
            );
            _ = CaptureNative.IntersectClipRect(_backDc, dirty.Left, dirty.Top, dirty.Left + width, dirty.Top + height);
            try
            {
                Draw(_frame);
            }
            finally
            {
                _ = CaptureNative.SelectClipRgn(_backDc, 0);
            }
            _ = NativeMethods.BitBlt(
                hdc,
                dirty.Left,
                dirty.Top,
                width,
                height,
                _backDc,
                dirty.Left,
                dirty.Top,
                NativeConstants.SRCCOPY
            );
        }
        finally
        {
            _ = NativeMethods.EndPaint(_window, in paint);
        }
    }

    // Writes snapshot pixels straight into a DIB section's memory, once GDI has finished what it was drawing there.
    static void CopyRows(ImageData snapshot, AutoRect source, nint bits, int stride, int left, int top)
    {
        _ = CaptureNative.GdiFlush();
        var target = (uint*)bits;
        for (var row = 0; row < source.Height; row++)
        {
            snapshot
                .Pixels.AsSpan((source.Top + row) * snapshot.Width + source.Left, source.Width)
                .CopyTo(new Span<uint>(target + (top + row) * stride + left, source.Width));
        }
    }

    void Draw(Frame frame)
    {
        var highlight = NativeMethods.CreateSolidBrush(_palette.Highlight);
        try
        {
            if (frame.Scene.Highlight is { } bounds)
                Border(ToClient(bounds), HighlightWidth, highlight);
            if (frame.Scene.Selection is { } selection)
                Border(ToClient(selection.Inflate(SelectionWidth, SelectionWidth)), SelectionWidth, highlight);
            if (frame.Card.Width > 0)
                DrawCard(frame, highlight);
        }
        finally
        {
            _ = NativeMethods.DeleteObject(highlight);
        }
    }

    void DrawCard(Frame frame, nint highlight)
    {
        var background = NativeMethods.CreateSolidBrush(_palette.CardBackground);
        var border = NativeMethods.CreateSolidBrush(_palette.CardBorder);
        try
        {
            var card = ToClient(frame.Card);
            Fill(card, background);
            Border(card, 1, border);
            var textTop = card.Top + frame.Padding;
            if (frame.Magnifier.Width > 0)
            {
                var target = ToClient(frame.Magnifier);
                var source = ToClient(CaptureGeometry.MagnifierSource(frame.Cursor, _screen));
                // From the snapshot, not the back buffer, which may already hold this frame's highlight there.
                CopyRows(_snapshot, source, _lensBits, CaptureGeometry.MagnifierSide, 0, 0);
                _ = CaptureNative.SetStretchBltMode(_backDc, CaptureNative.COLORONCOLOR);
                _ = CaptureNative.StretchBlt(
                    _backDc,
                    target.Left,
                    target.Top,
                    target.Width,
                    target.Height,
                    _lensDc,
                    0,
                    0,
                    source.Width,
                    source.Height,
                    NativeConstants.SRCCOPY
                );
                Crosshair(target, frame.Cursor, highlight);
                textTop = target.Bottom + frame.Padding;
            }
            _ = NativeMethods.SetBkMode(_backDc, NativeConstants.TRANSPARENT);
            _ = NativeMethods.SetTextColor(_backDc, _palette.CardText);
            foreach (var line in frame.Scene.Card)
            {
                var rect = new RECT(card.Left + frame.Padding, textTop, card.Right - frame.Padding, textTop + frame.LineHeight);
                _ = NativeMethods.DrawTextW(
                    _backDc,
                    line,
                    -1,
                    ref rect,
                    NativeMethods.DT_SINGLELINE | CaptureNative.DT_NOPREFIX | CaptureNative.DT_END_ELLIPSIS
                );
                textTop += frame.LineHeight;
            }
        }
        finally
        {
            _ = NativeMethods.DeleteObject(background);
            _ = NativeMethods.DeleteObject(border);
        }
    }

    // Lines through the cursor's magnified pixel, stopping short of it, and a frame around it.
    void Crosshair(AutoRect target, AutoPoint cursor, nint brush)
    {
        var source = CaptureGeometry.MagnifierSource(cursor, _screen);
        var zoom = CaptureGeometry.MagnifierZoom;
        var cell = AutoRect.FromXYWH(
            target.Left + (cursor.X - source.Left) * zoom,
            target.Top + (cursor.Y - source.Top) * zoom,
            zoom,
            zoom
        );
        var middleX = cell.Left + zoom / 2;
        var middleY = cell.Top + zoom / 2;
        Fill(new AutoRect(target.Left, middleY, cell.Left - 1, middleY + 1), brush);
        Fill(new AutoRect(cell.Right + 1, middleY, target.Right, middleY + 1), brush);
        Fill(new AutoRect(middleX, target.Top, middleX + 1, cell.Top - 1), brush);
        Fill(new AutoRect(middleX, cell.Bottom + 1, middleX + 1, target.Bottom), brush);
        Border(cell.Inflate(1, 1), 1, brush);
    }

    // A frame of the given width inside the rect.
    void Border(AutoRect rect, int width, nint brush)
    {
        Fill(new AutoRect(rect.Left, rect.Top, rect.Right, rect.Top + width), brush);
        Fill(new AutoRect(rect.Left, rect.Bottom - width, rect.Right, rect.Bottom), brush);
        Fill(new AutoRect(rect.Left, rect.Top + width, rect.Left + width, rect.Bottom - width), brush);
        Fill(new AutoRect(rect.Right - width, rect.Top + width, rect.Right, rect.Bottom - width), brush);
    }

    void Fill(AutoRect rect, nint brush)
    {
        var native = new RECT(rect.Left, rect.Top, rect.Right, rect.Bottom);
        _ = NativeMethods.FillRect(_backDc, in native, brush);
    }

    void CreateSurfaces(ImageData snapshot)
    {
        _snapshot = snapshot;
        var screenDc = NativeMethods.GetDC(0);
        try
        {
            _backDc = NativeMethods.CreateCompatibleDC(screenDc);
            _backBitmap = DibSection(screenDc, snapshot.Width, snapshot.Height, out _backBits);
            if (_backDc == 0 || _backBitmap == 0 || _backBits == 0)
                throw new InvalidOperationException("The capture overlay's back buffer could not be created.");
            _backOld = NativeMethods.SelectObject(_backDc, _backBitmap);
            _lensDc = NativeMethods.CreateCompatibleDC(screenDc);
            _lensBitmap = DibSection(screenDc, CaptureGeometry.MagnifierSide, CaptureGeometry.MagnifierSide, out _lensBits);
            if (_lensDc == 0 || _lensBitmap == 0 || _lensBits == 0)
                throw new InvalidOperationException("The capture overlay's magnifier could not be created.");
            _lensOld = NativeMethods.SelectObject(_lensDc, _lensBitmap);
        }
        finally
        {
            _ = NativeMethods.ReleaseDC(0, screenDc);
        }
    }

    // A top-down 32-bit DIB section, whose pixels the overlay writes directly.
    static nint DibSection(nint screenDc, int width, int height, out nint bits)
    {
        var info = new BITMAPINFO
        {
            BmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER),
                biWidth = width,
                biHeight = -height,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = NativeConstants.BI_RGB,
            },
        };
        return NativeMethods.CreateDIBSection(screenDc, ref info, NativeConstants.DIB_RGB_COLORS, out bits, 0, 0);
    }

    void DeleteSurfaces()
    {
        if (_backDc != 0)
        {
            if (_fontOld != 0)
                _ = NativeMethods.SelectObject(_backDc, _fontOld);
            if (_backOld != 0)
                _ = NativeMethods.SelectObject(_backDc, _backOld);
            _ = NativeMethods.DeleteDC(_backDc);
        }
        if (_font != 0)
            _ = NativeMethods.DeleteObject(_font);
        if (_backBitmap != 0)
            _ = NativeMethods.DeleteObject(_backBitmap);
        if (_lensDc != 0)
        {
            if (_lensOld != 0)
                _ = NativeMethods.SelectObject(_lensDc, _lensOld);
            _ = NativeMethods.DeleteDC(_lensDc);
        }
        if (_lensBitmap != 0)
            _ = NativeMethods.DeleteObject(_lensBitmap);
    }

    // What one paint draws, in virtual-screen pixels; Bounds holds all of it, so invalidating the union of two
    // frames' bounds repaints everything that changed.
    sealed record Frame(
        CaptureScene Scene,
        AutoPoint Cursor,
        AutoRect Card,
        AutoRect Magnifier,
        int Padding,
        int LineHeight,
        AutoRect Bounds
    )
    {
        internal static readonly Frame None = new(
            CaptureScene.Empty,
            default,
            AutoRect.Empty,
            AutoRect.Empty,
            0,
            0,
            AutoRect.Empty
        );
    }
}
