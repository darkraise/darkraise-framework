namespace Darkraise.Win32UI.Graphics;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics.Direct2D;

/// <summary>
/// Renders a control to premultiplied BGRA at <c>size</c>×<c>size</c> on a
/// transparent background, using a software D2D DC render target (the same offscreen path as
/// <see cref="Controls.Window.CaptureClient"/>). Requires <c>ThemeManager</c> initialized. Returns null
/// on any failure (including a host without Direct2D).
/// </summary>
internal static class ControlRasterizer
{
    internal static (byte[] Bgra, int Width, int Height)? Render(Control control, int size)
    {
        using var scope = OffscreenRenderScope.Open(control);
        return Render(size, size, (ctx, w, h) => VisualTreeRenderer.Render(control, ctx, w, h));
    }

    /// <summary>
    /// The same offscreen surface at an arbitrary size, painted by <paramref name="paint"/>.
    /// <para>The delegate exists for things the visual-tree renderer does not reach. A menu popup is
    /// the case in hand: it is a top-level window that paints its own chrome and rows, so it has to
    /// say how it draws rather than be walked.</para>
    /// <para><paramref name="width"/> and <paramref name="height"/> are logical; <paramref name="scale"/> rasterises
    /// them at 96 DPI times that factor, so the bitmap is the logical size times the scale.</para>
    /// </summary>
    internal static (byte[] Bgra, int Width, int Height)? Render(
        int width,
        int height,
        Action<IDrawingContext, int, int> paint,
        float scale = 1f
    )
    {
        if (width <= 0 || height <= 0 || scale <= 0f)
            return null;
        int pixelWidth = (int)MathF.Round(width * scale),
            pixelHeight = (int)MathF.Round(height * scale);

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = pixelWidth,
            biHeight = -pixelHeight, // top-down
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0, // BI_RGB
        };
        IntPtr dib = NativeMethods.CreateDIBSection(memDc, in bmi, 0, out var bits, IntPtr.Zero, 0);
        IntPtr oldObj = NativeMethods.SelectObject(memDc, dib);

        ID2D1DCRenderTarget? dcRt = null;
        Direct2DDrawingContext? ctx = null;
        D2DDeviceContextHelper? dcDeviceContext = null;
        byte[]? pixels = null;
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
                DpiX = 96f * scale,
                DpiY = 96f * scale,
                Usage = D2D1_RENDER_TARGET_USAGE.None,
                MinLevel = D2D1_FEATURE_LEVEL.Default,
            };
            if (D2DFactoryManager.D2DFactory.CreateDCRenderTarget(in props, out dcRt) != 0 || dcRt is null)
                return null;

            var bindRect = new D2D_RECT_L
            {
                Left = 0,
                Top = 0,
                Right = pixelWidth,
                Bottom = pixelHeight,
            };
            dcRt.BindDC(memDc, in bindRect);

            dcDeviceContext = D2DDeviceContextHelper.TryCreate(dcRt);
            // No manager: this render target is released when the call returns, so a retained bitmap
            // allocated against it would outlive its device — ImageSource caches the first one it gets
            // for the source's whole lifetime. Refusing to allocate is what keeps that from happening.
            ctx = new Direct2DDrawingContext(dcRt, dcDeviceContext, renderTargetManager: null);
            dcRt.BeginDraw();
            var transparent = default(D2D1_COLOR_F); // (0,0,0,0)
            unsafe
            {
                dcRt.Clear((IntPtr)(&transparent));
            }
            ctx.BeginFrame();
            paint(ctx, width, height);
            int endHr = dcRt.EndDraw(out _, out _);
            if (D2DErrors.RenderFailed(endHr))
                return null;

            pixels = new byte[pixelWidth * pixelHeight * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
        }
        catch
        {
            return null;
        }
        finally
        {
            ctx?.Dispose();
            dcDeviceContext?.Dispose();
            ComHelper.Release(ref dcRt);
            NativeMethods.SelectObject(memDc, oldObj);
            NativeMethods.DeleteObject(dib);
            NativeMethods.DeleteDC(memDc);
            _ = NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }

        return (pixels, pixelWidth, pixelHeight);
    }
}
