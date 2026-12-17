namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;

internal sealed partial class Direct2DDrawingContext
{
    public bool CanRasterize(int width, int height)
    {
        if (Core.MessageLoop.IsRunning && !Core.MessageLoop.CheckAccess())
            throw new InvalidOperationException("CanRasterize must be called from the UI thread.");
        if (_renderTargetManager is null || width <= 0 || height <= 0)
            return false;
        uint maximum = _rt.GetMaximumBitmapSize();
        return width <= maximum && height <= maximum;
    }

    public unsafe RetainedBitmap? Rasterize(int width, int height, float scale, Action<IDrawingContext> draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        if (!float.IsFinite(scale) || scale <= 0)
            throw new ArgumentOutOfRangeException(nameof(scale));
        if (Core.MessageLoop.IsRunning && !Core.MessageLoop.CheckAccess())
            throw new InvalidOperationException("Rasterize must be called from the UI thread.");
        RetainedBitmap.ValidateDimensions(width, height, (int)_rt.GetMaximumBitmapSize());
        if (_renderTargetManager is null)
            return null;

        var logical = new D2D1_SIZE_F { Width = width, Height = height };
        var pixels = new D2D1_SIZE_U((uint)width, (uint)height);
        var format = new D2D1_PIXEL_FORMAT { Format = DxgiFormat.B8G8R8A8_UNORM, AlphaMode = D2D1_ALPHA_MODE.Premultiplied };
        ID2D1BitmapRenderTarget? target = null;
        IntPtr bitmap = IntPtr.Zero;
        try
        {
            int created = _rt.CreateCompatibleRenderTarget(
                (IntPtr)(&logical),
                (IntPtr)(&pixels),
                (IntPtr)(&format),
                0,
                out target
            );
            Marshal.ThrowExceptionForHR(created);
            target.SetDpi(96, 96);
            using var helper = D2DDeviceContextHelper.TryCreate(target);
            using var context = new Direct2DDrawingContext(target, helper, null);
            if (SupportsColorGlyphs && !context.SupportsColorGlyphs)
                return null;
            int completed;
            target.BeginDraw();
            try
            {
                target.Clear(IntPtr.Zero);
                context.BeginFrame();
                target.SetTextAntialiasMode(_rt.GetTextAntialiasMode());
                context.Scale(scale, scale);
                draw(context);
            }
            finally
            {
                completed = target.EndDraw(out _, out _);
            }
            Marshal.ThrowExceptionForHR(completed);
            Marshal.ThrowExceptionForHR(target.GetBitmap(out bitmap));
            var owned = bitmap;
            bitmap = IntPtr.Zero;
            return _renderTargetManager.AdoptRetainedBitmap(owned, width, height);
        }
        finally
        {
            ComHelper.ReleaseRaw(bitmap);
            ComHelper.Release(ref target);
        }
    }
}
