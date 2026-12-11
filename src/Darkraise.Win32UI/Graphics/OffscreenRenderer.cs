namespace Darkraise.Win32UI.Graphics;

using System.Diagnostics;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics.Direct2D;

/// <summary>
/// Paints a control tree into one offscreen software target that is kept across calls, so what a
/// window keeps between frames — the image cache above all — is kept here too. For diagnostics: a
/// headless run that measures repeated paints reads the counters. The caller lays the tree out first.
/// UI-thread-affine like every drawing context; requires <c>ThemeManager</c> initialized.
/// </summary>
public sealed class OffscreenRenderer : IDisposable
{
    private readonly IntPtr _screenDc;
    private readonly IntPtr _memDc;
    private readonly IntPtr _dib;
    private readonly IntPtr _oldObj;
    private readonly Direct2DDrawingContext _ctx;
    private ID2D1DCRenderTarget? _rt;
    private bool _disposed;

    public OffscreenRenderer(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        Width = width;
        Height = height;

        D2DFactoryManager.Initialize();
        _screenDc = NativeMethods.GetDC(IntPtr.Zero);
        _memDc = NativeMethods.CreateCompatibleDC(_screenDc);
        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = width,
            biHeight = -height, // top-down
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0, // BI_RGB
        };
        _dib = NativeMethods.CreateDIBSection(_memDc, in bmi, 0, out _, IntPtr.Zero, 0);
        _oldObj = NativeMethods.SelectObject(_memDc, _dib);

        var props = new D2D1_RENDER_TARGET_PROPERTIES
        {
            Type = D2D1_RENDER_TARGET_TYPE.Software,
            PixelFormat = new D2D1_PIXEL_FORMAT { Format = DxgiFormat.B8G8R8A8_UNORM, AlphaMode = D2D1_ALPHA_MODE.Premultiplied },
            DpiX = 96,
            DpiY = 96,
            Usage = D2D1_RENDER_TARGET_USAGE.None,
            MinLevel = D2D1_FEATURE_LEVEL.Default,
        };
        if (D2DFactoryManager.D2DFactory.CreateDCRenderTarget(in props, out _rt) != 0 || _rt is null)
        {
            ReleaseNative();
            throw new InvalidOperationException("A Direct2D DC render target could not be created.");
        }

        var bindRect = new D2D_RECT_L
        {
            Left = 0,
            Top = 0,
            Right = width,
            Bottom = height,
        };
        _rt.BindDC(_memDc, in bindRect);

        // No manager: nothing painted here may allocate a retained bitmap, which would outlive this
        // target (ControlRasterizer refuses them for the same reason). DrawImageData's cache is the
        // context's own and lives exactly as long as this renderer.
        _ctx = new Direct2DDrawingContext(_rt, deviceContext: null, renderTargetManager: null);
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>GPU bitmaps uploaded by <see cref="IDrawingContext.DrawImageData(byte[], int, int, float, float, float, float, float)"/> over this renderer's life.</summary>
    public int ImageUploads => _ctx.ImageUploadsForTest;

    /// <summary>Pixel bytes currently held by the context's image cache.</summary>
    public long ImageCacheBytes => _ctx.ImageCacheBytesForTest;

    /// <summary>Pixel bytes drawn through <see cref="IDrawingContext.DrawImageData(byte[], int, int, float, float, float, float, float)"/> in the last render.</summary>
    public long ImageBytesDrawnLastRender { get; private set; }

    public double LastRenderMilliseconds { get; private set; }

    public void Render(Control root)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        long start = Stopwatch.GetTimestamp();
        _rt!.BeginDraw();
        _rt.Clear(IntPtr.Zero);
        _ctx.BeginFrame();
        using (OffscreenRenderScope.Open(root))
            VisualTreeRenderer.Render(root, _ctx, Width, Height);
        int hr = _rt.EndDraw(out _, out _);
        LastRenderMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        ImageBytesDrawnLastRender = _ctx.ImageBytesDrawnThisFrame;
        if (hr < 0)
            throw new InvalidOperationException($"EndDraw failed: 0x{hr:X8}");
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _ctx.Dispose();
        ReleaseNative();
    }

    private void ReleaseNative()
    {
        ComHelper.Release(ref _rt);
        NativeMethods.SelectObject(_memDc, _oldObj);
        NativeMethods.DeleteObject(_dib);
        NativeMethods.DeleteDC(_memDc);
        _ = NativeMethods.ReleaseDC(IntPtr.Zero, _screenDc);
    }
}
