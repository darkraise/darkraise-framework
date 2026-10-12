namespace Darkraise.Win32UI.Tests;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics.Direct2D;

/// <summary>
/// Renders through a REAL Direct2D software DC render target bound to a DIB section, then reads the
/// pixels back — the same offscreen path <see cref="Darkraise.Win32UI.Graphics.ControlRasterizer"/>
/// uses, so clip behaviour is observed as actually rasterized rather than as recorded calls. No HWND
/// is created, so this is safe in the parallel suite.
/// </summary>
internal static class D2DOffscreenHarness
{
    internal sealed record Surface(byte[] Bgra, int Size)
    {
        /// <summary>Premultiplied BGRA at (x, y).</summary>
        internal (byte B, byte G, byte R, byte A) At(int x, int y)
        {
            int i = (y * Size + x) * 4;
            return (Bgra[i], Bgra[i + 1], Bgra[i + 2], Bgra[i + 3]);
        }

        internal bool IsTransparent(int x, int y) => At(x, y).A == 0;
    }

    /// <summary>
    /// Runs <paramref name="draw"/> against a live D2D context over a transparent size×size surface.
    /// <paramref name="renderTargetManager"/> is optional and wires the context to a
    /// <see cref="D2DRenderTargetManager"/> (FX-01) — e.g. one constructed with a null HWND and never
    /// <c>Create()</c>d — for tests exercising APIs like <c>CreateRetainedBitmap</c> that require an
    /// owning manager but must stay HWND-free.
    /// </summary>
    internal static Surface Render(
        int size,
        Action<Direct2DDrawingContext> draw,
        D2DRenderTargetManager? renderTargetManager = null,
        float dpi = 96f,
        bool createDeviceContext = false
    )
    {
        D2DFactoryManager.Initialize();

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = size,
            biHeight = -size, // top-down
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0, // BI_RGB
        };
        IntPtr dib = NativeMethods.CreateDIBSection(memDc, in bmi, 0, out var bits, IntPtr.Zero, 0);
        IntPtr oldObj = NativeMethods.SelectObject(memDc, dib);

        ID2D1DCRenderTarget? dcRt = null;
        Direct2DDrawingContext? ctx = null;
        D2DDeviceContextHelper? deviceContext = null;
        try
        {
            var props = new D2D1_RENDER_TARGET_PROPERTIES
            {
                Type = D2D1_RENDER_TARGET_TYPE.Software,
                PixelFormat = new D2D1_PIXEL_FORMAT
                {
                    Format = DxgiFormat.B8G8R8A8_UNORM,
                    AlphaMode = D2D1_ALPHA_MODE.Premultiplied,
                },
                DpiX = dpi,
                DpiY = dpi,
                Usage = D2D1_RENDER_TARGET_USAGE.None,
                MinLevel = D2D1_FEATURE_LEVEL.Default,
            };
            int hr = D2DFactoryManager.D2DFactory.CreateDCRenderTarget(in props, out dcRt);
            Assert.True(hr == 0 && dcRt is not null, $"CreateDCRenderTarget hr=0x{hr:X8}");

            var bindRect = new D2D_RECT_L
            {
                Left = 0,
                Top = 0,
                Right = size,
                Bottom = size,
            };
            Assert.Equal(0, dcRt!.BindDC(memDc, in bindRect));

            // The effect path (Gaussian blur) needs an ID2D1DeviceContext; without one the context takes
            // the fallback path, which is what every existing caller of this harness exercises.
            deviceContext = createDeviceContext ? D2DDeviceContextHelper.TryCreate(dcRt) : null;
            ctx = new Direct2DDrawingContext(dcRt, deviceContext, renderTargetManager: renderTargetManager);
            dcRt.BeginDraw();
            dcRt.Clear(IntPtr.Zero); // transparent black
            ctx.BeginFrame();
            draw(ctx);
            int hrEnd = dcRt.EndDraw(out _, out _);
            Assert.True(hrEnd == 0, $"EndDraw hr=0x{hrEnd:X8}");

            var pixels = new byte[size * size * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            return new Surface(pixels, size);
        }
        finally
        {
            ctx?.Dispose();
            deviceContext?.Dispose();
            ComHelper.Release(ref dcRt);
            NativeMethods.SelectObject(memDc, oldObj);
            NativeMethods.DeleteObject(dib);
            NativeMethods.DeleteDC(memDc);
            _ = NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    /// <summary>
    /// Create a standalone HWND-free software DC render target bound to a size×size DIB section,
    /// without entering a BeginDraw/EndDraw cycle or running a draw callback — for tests that need to
    /// hold a render target open across multiple operations (FX-01 device-loss tests: swap in a second,
    /// distinct render target to simulate recreation against a genuinely new target). CreateBitmap is a
    /// resource-creation call on <c>ID2D1RenderTarget</c> and does not require an active
    /// BeginDraw/EndDraw bracket. Dispose the returned scope to release the render target and the
    /// backing DIB/DC.
    /// </summary>
    internal static RenderTargetScope CreateStandaloneRenderTarget(int size)
    {
        D2DFactoryManager.Initialize();

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = size,
            biHeight = -size, // top-down
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0, // BI_RGB
        };
        IntPtr dib = NativeMethods.CreateDIBSection(memDc, in bmi, 0, out var bits, IntPtr.Zero, 0);
        IntPtr oldObj = NativeMethods.SelectObject(memDc, dib);

        var props = new D2D1_RENDER_TARGET_PROPERTIES
        {
            Type = D2D1_RENDER_TARGET_TYPE.Software,
            PixelFormat = new D2D1_PIXEL_FORMAT { Format = DxgiFormat.B8G8R8A8_UNORM, AlphaMode = D2D1_ALPHA_MODE.Premultiplied },
            DpiX = 96,
            DpiY = 96,
            Usage = D2D1_RENDER_TARGET_USAGE.None,
            MinLevel = D2D1_FEATURE_LEVEL.Default,
        };
        int hr = D2DFactoryManager.D2DFactory.CreateDCRenderTarget(in props, out var dcRt);
        Assert.True(hr == 0 && dcRt is not null, $"CreateDCRenderTarget hr=0x{hr:X8}");

        var bindRect = new D2D_RECT_L
        {
            Left = 0,
            Top = 0,
            Right = size,
            Bottom = size,
        };
        Assert.Equal(0, dcRt!.BindDC(memDc, in bindRect));

        return new RenderTargetScope(dcRt!, screenDc, memDc, dib, oldObj, bits, size);
    }

    /// <summary>
    /// Owns a standalone offscreen DC render target from <see cref="CreateStandaloneRenderTarget"/>.
    /// Disposing releases the native render target and the backing DIB/DC.
    /// </summary>
    internal sealed class RenderTargetScope(
        ID2D1DCRenderTarget renderTarget,
        IntPtr screenDc,
        IntPtr memDc,
        IntPtr dib,
        IntPtr oldObj,
        IntPtr bits,
        int size
    ) : IDisposable
    {
        internal ID2D1DCRenderTarget RenderTarget { get; } = renderTarget;

        /// <summary>
        /// Enter a BeginDraw/EndDraw bracket on the held target, run <paramref name="draw"/> through a
        /// <see cref="Direct2DDrawingContext"/>, then read the DIB back as a <see cref="Surface"/>.
        /// Lets a standalone target be drawn into and captured for FX-01 paint-contract goldens — e.g.
        /// drawing a retained bitmap whose content was uploaded outside any frame, or one recreated
        /// against this target after simulated device loss. Asserts the EndDraw hr is 0.
        ///
        /// Pass <paramref name="renderTargetManager"/> whenever the callback draws a retained bitmap. The
        /// cross-domain guard permits a draw only from the context of the manager that allocated the
        /// bitmap, so a foreign bitmap is skipped before it ever reaches D2D: EndDraw still returns 0 and
        /// the capture comes back unpainted rather than failing. That is why a mismatch shows up as blank
        /// pixels, and why a manager-less capture context silently paints nothing — matching production,
        /// where a window's paint context always carries its manager.
        /// </summary>
        internal Surface Capture(Action<Direct2DDrawingContext> draw, D2DRenderTargetManager? renderTargetManager = null)
        {
            using var ctx = new Direct2DDrawingContext(RenderTarget, deviceContext: null, renderTargetManager);
            RenderTarget.BeginDraw();
            ctx.BeginFrame();
            draw(ctx);
            int hr = RenderTarget.EndDraw(out _, out _);
            Assert.True(hr == 0, $"EndDraw hr=0x{hr:X8}");

            var pixels = new byte[size * size * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            return new Surface(pixels, size);
        }

        public void Dispose()
        {
            var rt = RenderTarget;
            ComHelper.Release(ref rt);
            NativeMethods.SelectObject(memDc, oldObj);
            NativeMethods.DeleteObject(dib);
            NativeMethods.DeleteDC(memDc);
            _ = NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}
