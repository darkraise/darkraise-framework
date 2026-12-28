namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

// Text shadows. Each is made once: the glyphs as an opaque mask, put through Direct2D's shadow effect, which blurs and colours
// their coverage alone. The finished picture is kept, so that a frame that draws the shadow again draws one bitmap.
internal sealed partial class Direct2DDrawingContext
{
    // A screen of shadowed lines on a large monitor fits.
    private const long TextShadowBudgetBytes = 64L * 1024 * 1024;

    private readonly TextShadowCache _textShadows = new(TextShadowBudgetBytes, static picture => Marshal.Release(picture));

    // A step failed: shadows are scattered copies until the target's resources are dropped.
    private bool _textShadowsFail;

    internal int TextShadowCountForTest => _textShadows.Count;

    internal int TextShadowsMadeForTest { get; private set; }

    public void DrawShadow(ShapedText text, float x, float baseline, Color color, float deviation)
    {
        ArgumentNullException.ThrowIfNull(text);
        ObjectDisposedException.ThrowIf(text.IsDisposed, text);
        if (!float.IsFinite(x) || !float.IsFinite(baseline))
            throw new ArgumentOutOfRangeException(nameof(x));
        if (color.A == 0)
            return;
        if (!(deviation > 0))
            deviation = 0;
        if (!_textShadowsFail && TryDrawShadow(text, x, baseline, color, deviation))
            return;
        _textShadowsFail = true;
        ScatteredShadow.Draw(this, text, x, baseline, color, deviation);
    }

    private unsafe bool TryDrawShadow(ShapedText text, float x, float baseline, Color color, float deviation)
    {
        try
        {
            _rt.GetDpi(out float dpiX, out float dpiY);
            D2D1_SIZE_U target = _rt.GetPixelSize();
            D2D1_MATRIX_3X2_F current = _currentTransform;
            Matrix3x2 toPixels =
                Matrix3x2.CreateTranslation(x, baseline)
                * new Matrix3x2(current.M11, current.M12, current.M21, current.M22, current.M31, current.M32)
                * Matrix3x2.CreateScale(dpiX / 96, dpiY / 96);
            int largest = (int)Math.Min(_rt.GetMaximumBitmapSize(), 16384);
            if (TextShadowArea.Of(text.Ink, deviation, toPixels, (int)target.Width, (int)target.Height, largest) is not { } area)
                return true;
            var key = new TextShadowCache.Key(text, color.ToArgb(), deviation, area);
            bool kept = true;
            if (!_textShadows.TryGet(key, out IntPtr picture))
            {
                picture = MakeShadow(text, area, color, deviation);
                TextShadowsMadeForTest++;
                kept = _textShadows.Add(key, picture, 4L * area.Width * area.Height);
            }
            var place = new D2D1_RECT_F(
                x + area.Left,
                baseline + area.Top,
                x + area.Left + area.Width / area.Scale,
                baseline + area.Top + area.Height / area.Scale
            );
            _rt.DrawBitmap(
                picture,
                (IntPtr)(&place),
                1,
                1 /* linear */
                ,
                IntPtr.Zero
            );
            if (!kept)
            {
                // The target holds what it has not drawn yet, and a page can have any number of such pictures in a frame.
                _rt.Flush(out _, out _);
                Marshal.Release(picture);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private IntPtr MakeShadow(ShapedText text, TextShadowArea area, Color color, float deviation)
    {
        IntPtr mask = Paint(area, target => PaintMask(target, text, area));
        try
        {
            return Paint(area, target => PaintShadow(target, mask, area, color, deviation));
        }
        finally
        {
            Marshal.Release(mask);
        }
    }

    // What is painted into a target of the area's size, as a bitmap the caller releases.
    private IntPtr Paint(TextShadowArea area, Action<ID2D1BitmapRenderTarget> paint)
    {
        ID2D1BitmapRenderTarget target = CreateOwnTarget(area.Width, area.Height);
        try
        {
            target.SetDpi(96, 96);
            target.BeginDraw();
            int completed;
            try
            {
                target.Clear(IntPtr.Zero);
                paint(target);
            }
            finally
            {
                completed = target.EndDraw(out _, out _);
            }
            Marshal.ThrowExceptionForHR(completed);
            Marshal.ThrowExceptionForHR(target.GetBitmap(out IntPtr bitmap));
            return bitmap;
        }
        finally
        {
            ((ComObject)(object)target).FinalRelease();
        }
    }

    // The wrapper of a generated call is shared and keeps its target's memory until a finalizer runs, too late for a page that
    // changes a shadow in every frame. This one is freed by FinalRelease.
    private unsafe ID2D1BitmapRenderTarget CreateOwnTarget(int width, int height, float dpiX = 96, float dpiY = 96)
    {
        var size = new D2D1_SIZE_F { Width = width * 96f / dpiX, Height = height * 96f / dpiY };
        var pixels = new D2D1_SIZE_U((uint)width, (uint)height);
        var format = new D2D1_PIXEL_FORMAT { Format = DxgiFormat.B8G8R8A8_UNORM, AlphaMode = D2D1_ALPHA_MODE.Premultiplied };
        IntPtr created = IntPtr.Zero;
        void* parent = ComInterfaceMarshaller<ID2D1RenderTarget>.ConvertToUnmanaged(_rt);
        try
        {
            // ID2D1RenderTarget's ninth method, after IUnknown's three and ID2D1Resource's one.
            var createCompatibleRenderTarget = (delegate* unmanaged[Stdcall]<
                void*,
                D2D1_SIZE_F*,
                D2D1_SIZE_U*,
                D2D1_PIXEL_FORMAT*,
                int,
                IntPtr*,
                int>)
                (*(void***)parent)[12];
            Marshal.ThrowExceptionForHR(createCompatibleRenderTarget(parent, &size, &pixels, &format, 0, &created));
            return UniqueComInterfaceMarshaller<ID2D1BitmapRenderTarget>.ConvertToManaged((void*)created)!;
        }
        finally
        {
            ComInterfaceMarshaller<ID2D1RenderTarget>.Free(parent);
            ComHelper.ReleaseRaw(created);
        }
    }

    // Black, because the effect reads the coverage alone and only light text is drawn with a second pass.
    private static void PaintMask(ID2D1BitmapRenderTarget target, ShapedText text, TextShadowArea area)
    {
        using var context = new Direct2DDrawingContext(target, null, null);
        context.BeginFrame();
        context.Translate(-area.Left, -area.Top);
        context.Scale(area.Scale, area.Scale);
        context.DrawOutlined(text, 0, 0, Color.Black);
    }

    // The slots are those of TryGaussianBlur.
    private static unsafe void PaintShadow(
        ID2D1BitmapRenderTarget target,
        IntPtr mask,
        TextShadowArea area,
        Color color,
        float deviation
    )
    {
        using D2DDeviceContextHelper device =
            D2DDeviceContextHelper.TryCreate(target) ?? throw new NotSupportedException("The target has no device context.");
        void** deviceTable = *(void***)device.Handle;
        IntPtr effect = IntPtr.Zero;
        IntPtr output = IntPtr.Zero;
        try
        {
            var createEffect = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)deviceTable[63];
            Guid shadow = D2DDeviceContextHelper.CLSID_D2D1Shadow;
            Marshal.ThrowExceptionForHR(createEffect(device.Handle, &shadow, &effect));

            void** effectTable = *(void***)effect;
            var setValue = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, void*, uint, int>)effectTable[9];
            var setInput = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, int, void>)effectTable[14];
            var getOutput = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, void>)effectTable[18];
            setInput(effect, 0, mask, 1);
            // Property 0, the deviation, is a FLOAT (5) of at most 250; 0 would switch off the whole effect, the colour
            // included. Property 1, the colour, is a VECTOR4 (8) that is not premultiplied.
            float blur = Math.Clamp(deviation * area.Scale, 0.1f, 250);
            Marshal.ThrowExceptionForHR(setValue(effect, 0, 5, &blur, sizeof(float)));
            D2D1_COLOR_F paint = D2D1_COLOR_F.FromColor(color);
            Marshal.ThrowExceptionForHR(setValue(effect, 1, 8, &paint, (uint)sizeof(D2D1_COLOR_F)));
            getOutput(effect, &output);

            var drawImage = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, D2D1_POINT_2F*, D2D1_RECT_F*, int, int, void>)
                deviceTable[83];
            var corner = new D2D1_POINT_2F(0, 0);
            var whole = new D2D1_RECT_F(0, 0, area.Width, area.Height);
            drawImage(
                device.Handle,
                output,
                &corner,
                &whole,
                1 /* linear */
                ,
                0 /* source-over */
            );
        }
        finally
        {
            ComHelper.ReleaseRaw(output);
            ComHelper.ReleaseRaw(effect);
        }
    }
}
