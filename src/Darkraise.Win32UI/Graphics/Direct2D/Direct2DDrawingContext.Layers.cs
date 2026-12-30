namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Layout.Painting;

// Pictures for a page's filters, masks and blend modes: compatible targets that are drawn back through a graph of Direct2D
// effects. All pictures of a frame share one grid of device pixels, so that drawing one back moves nothing.
internal sealed partial class Direct2DDrawingContext : ILayerContext
{
    // The context this one's target was made for, whose bitmaps it draws, and the device pixel of the frame it starts at.
    private readonly Direct2DDrawingContext? _outer;
    private readonly int _originX;
    private readonly int _originY;

    private D2DDeviceContextHelper? _effects;
    private bool _effectsFail;

    private Direct2DDrawingContext(ID2D1RenderTarget target, Direct2DDrawingContext outer, int originX, int originY)
        : this(target, null, null)
    {
        _outer = outer;
        _originX = originX;
        _originY = originY;
    }

    private sealed class Picture(
        Direct2DDrawingContext? context,
        ID2D1BitmapRenderTarget? target,
        IntPtr bitmap,
        int left,
        int top,
        int width,
        int height
    ) : ILayerPicture
    {
        private bool _isOpen = target is not null;
        private IntPtr _bitmap = bitmap;

        internal int Left => left;

        internal int Top => top;

        internal int Width => width;

        internal int Height => height;

        public IDrawingContext Context => context ?? throw new InvalidOperationException("The picture is a copy.");

        internal IntPtr Finish()
        {
            if (!_isOpen)
                return _bitmap;
            _isOpen = false;
            context!.CloseClips();
            Marshal.ThrowExceptionForHR(target!.EndDraw(out _, out _));
            Marshal.ThrowExceptionForHR(target.GetBitmap(out _bitmap));
            return _bitmap;
        }

        public void Dispose()
        {
            if (_isOpen)
            {
                _isOpen = false;
                context!.CloseClips();
                target!.EndDraw(out _, out _);
            }
            ComHelper.ReleaseRaw(_bitmap);
            _bitmap = IntPtr.Zero;
            context?.Dispose();
            if (target is not null)
                ((ComObject)(object)target).FinalRelease();
        }
    }

    private void CloseClips()
    {
        while (_clipStack.Count > 0)
            ResetClip();
    }

    public ILayerPicture? OpenLayer(RectangleF bounds)
    {
        try
        {
            _rt.GetDpi(out float dpiX, out float dpiY);
            if (PixelsOf(bounds, dpiX, dpiY) is not var (left, top, width, height))
                return null;
            ID2D1BitmapRenderTarget target = CreateOwnTarget(width, height, dpiX, dpiY);
            var context = new Direct2DDrawingContext(target, _outer ?? this, _originX + left, _originY + top);
            target.BeginDraw();
            context.BeginFrame();
            target.Clear(IntPtr.Zero);
            context._currentTransform = Moved(_currentTransform, -left * 96f / dpiX, -top * 96f / dpiY);
            target.SetTransform(in context._currentTransform);
            return new Picture(context, target, IntPtr.Zero, context._originX, context._originY, width, height);
        }
        catch
        {
            return null;
        }
    }

    private static D2D1_MATRIX_3X2_F Moved(D2D1_MATRIX_3X2_F matrix, float x, float y)
    {
        matrix.M31 += x;
        matrix.M32 += y;
        return matrix;
    }

    // The device pixels of this target that a rectangle touches; null when there are none or too many for a bitmap.
    private (int Left, int Top, int Width, int Height)? PixelsOf(RectangleF bounds, float dpiX, float dpiY)
    {
        (float x, float y) = (float.PositiveInfinity, float.PositiveInfinity);
        (float right, float bottom) = (float.NegativeInfinity, float.NegativeInfinity);
        for (int corner = 0; corner < 4; corner++)
        {
            (float cx, float cy) = TransformPoint(
                bounds.X + (corner & 1) * bounds.Width,
                bounds.Y + (corner >> 1) * bounds.Height
            );
            (x, y) = (Math.Min(x, cx), Math.Min(y, cy));
            (right, bottom) = (Math.Max(right, cx), Math.Max(bottom, cy));
        }
        // A corner that rounding puts a hair past a pixel takes no other one.
        const float hair = 0.01f;
        (x, right) = (MathF.Floor(x * dpiX / 96 + hair), MathF.Ceiling(right * dpiX / 96 - hair));
        (y, bottom) = (MathF.Floor(y * dpiY / 96 + hair), MathF.Ceiling(bottom * dpiY / 96 - hair));
        float largest = Math.Min(_rt.GetMaximumBitmapSize(), 16384);
        bool fits = right - x >= 1 && bottom - y >= 1 && right - x <= largest && bottom - y <= largest;
        // Asked so that a NaN does not pass.
        return fits && Math.Abs(x) < 1e8f && Math.Abs(y) < 1e8f ? ((int)x, (int)y, (int)(right - x), (int)(bottom - y)) : null;
    }

    public ILayerPicture? CopyBackdrop(RectangleF bounds)
    {
        try
        {
            _rt.GetDpi(out float dpiX, out float dpiY);
            return PixelsOf(bounds, dpiX, dpiY) is var (left, top, width, height)
                ? CopyTarget(left, top, left + width, top + height, dpiX, dpiY)
                : null;
        }
        catch
        {
            return null;
        }
    }

    private unsafe Picture? CopyTarget(int left, int top, int right, int bottom, float dpiX, float dpiY)
    {
        D2D1_SIZE_U size = _rt.GetPixelSize();
        (left, top) = (Math.Max(left, 0), Math.Max(top, 0));
        (right, bottom) = (Math.Min(right, (int)size.Width), Math.Min(bottom, (int)size.Height));
        if (right <= left || bottom <= top)
            return null;
        var properties = new D2D1_BITMAP_PROPERTIES
        {
            PixelFormat = _rt.GetPixelFormat(),
            DpiX = dpiX,
            DpiY = dpiY,
        };
        var pixels = new D2D1_SIZE_U((uint)(right - left), (uint)(bottom - top));
        Marshal.ThrowExceptionForHR(_rt.CreateBitmap(pixels, IntPtr.Zero, 0, (IntPtr)(&properties), out IntPtr copy));
        void* source = ComInterfaceMarshaller<ID2D1RenderTarget>.ConvertToUnmanaged(_rt);
        int copied = -1;
        try
        {
            // ID2D1Bitmap::CopyFromRenderTarget, which fails while a clip or a layer is open.
            var copyFromTarget = (delegate* unmanaged[Stdcall]<IntPtr, D2D1_POINT_2U*, void*, D2D1_RECT_U*, int>)
                (*(void***)copy)[9];
            var to = new D2D1_POINT_2U(0, 0);
            var from = new D2D1_RECT_U((uint)left, (uint)top, (uint)right, (uint)bottom);
            List<ClipEntry> clips = SuspendClips();
            try
            {
                _rt.Flush(out _, out _);
                copied = copyFromTarget(copy, &to, source, &from);
            }
            finally
            {
                ResumeClips(clips);
            }
            Marshal.ThrowExceptionForHR(copied);
            return new Picture(null, null, copy, _originX + left, _originY + top, right - left, bottom - top);
        }
        finally
        {
            ComInterfaceMarshaller<ID2D1RenderTarget>.Free(source);
            if (copied < 0)
                ComHelper.ReleaseRaw(copy);
        }
    }

    public void DrawLayer(ILayerPicture picture, LayerPaint paint)
    {
        var drawn = (Picture)picture;
        try
        {
            IntPtr bitmap = drawn.Finish();
            if (_effectsFail || !TryDrawEffects(drawn, bitmap, paint))
            {
                _effectsFail = true;
                // A mask itself is never to be seen.
                if (paint.Composition == LayerComposition.Over)
                    DrawPlain(drawn, bitmap, paint.Opacity);
            }
            // The target holds the bitmaps it has not drawn yet, and a page can have any number of them in a frame.
            _rt.Flush(out _, out _);
        }
        catch
        {
            // A paint must never throw.
        }
        finally
        {
            _rt.SetTransform(in _currentTransform);
        }
    }

    private unsafe void DrawPlain(Picture picture, IntPtr bitmap, float opacity)
    {
        _rt.GetDpi(out float dpiX, out float dpiY);
        float left = (picture.Left - _originX) * 96f / dpiX;
        float top = (picture.Top - _originY) * 96f / dpiY;
        var place = new D2D1_RECT_F(left, top, left + picture.Width * 96f / dpiX, top + picture.Height * 96f / dpiY);
        D2D1_MATRIX_3X2_F none = D2D1_MATRIX_3X2_F.Identity;
        _rt.SetTransform(in none);
        _rt.DrawBitmap(bitmap, (IntPtr)(&place), Math.Clamp(opacity, 0, 1), 1, IntPtr.Zero);
    }

    private unsafe bool TryDrawEffects(Picture picture, IntPtr bitmap, LayerPaint paint)
    {
        _effects ??= D2DDeviceContextHelper.TryCreate(_rt);
        if (_effects is null)
            return false;
        var graph = new EffectGraph(_effects.Handle, bitmap);
        Picture? under = null;
        try
        {
            _rt.GetDpi(out float dpiX, out float dpiY);
            // The pictures have the target's resolution, so that all lengths of the graph are the target's units.
            float left = (picture.Left - _originX) * 96f / dpiX;
            float top = (picture.Top - _originY) * 96f / dpiY;
            var covered = new DisplayRect(0, 0, picture.Width * 96f / dpiX, picture.Height * 96f / dpiY);
            D2D1_MATRIX_3X2_F m = _currentTransform;
            float scale = MathF.Sqrt(Math.Abs(m.M11 * m.M22 - m.M12 * m.M21));
            foreach (DisplayFilter filter in paint.Filters)
            {
                float deviation = Math.Clamp(filter.Deviation * scale, 0.1f, 250);
                switch (filter.Kind)
                {
                    case DisplayFilterKind.Blur:
                        graph.Blur(deviation, paint.ExtendsEdges);
                        break;
                    case DisplayFilterKind.DropShadow:
                        var offset = new Vector2(
                            filter.OffsetX * m.M11 + filter.OffsetY * m.M21,
                            filter.OffsetX * m.M12 + filter.OffsetY * m.M22
                        );
                        graph.DropShadow(offset, deviation, filter.Color);
                        covered = new DisplayRect(
                            covered.X + Math.Min(0, offset.X),
                            covered.Y + Math.Min(0, offset.Y),
                            covered.Width + Math.Abs(offset.X),
                            covered.Height + Math.Abs(offset.Y)
                        );
                        break;
                    default:
                        graph.Colors(filter.Matrix);
                        break;
                }
                float reach = filter.Kind == DisplayFilterKind.ColorMatrix || paint.ExtendsEdges ? 0 : 3 * deviation;
                covered = new DisplayRect(
                    covered.X - reach,
                    covered.Y - reach,
                    covered.Width + 2 * reach,
                    covered.Height + 2 * reach
                );
            }
            if (paint.Opacity < 1)
                graph.Colors([1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, Math.Clamp(paint.Opacity, 0, 1), 0]);
            if (paint.Visible is { } visible && PixelsOf(visible, dpiX, dpiY) is var (x, y, width, height))
            {
                float from = Math.Max(covered.X, x * 96f / dpiX - left);
                float above = Math.Max(covered.Y, y * 96f / dpiY - top);
                float to = Math.Min(covered.Right, (x + width) * 96f / dpiX - left);
                float below = Math.Min(covered.Bottom, (y + height) * 96f / dpiY - top);
                if (!(to > from && below > above))
                    return true;
                covered = new DisplayRect(from, above, to - from, below - above);
            }
            if (EffectGraph.ModeOf(paint.Blend) is { } mode)
            {
                under = CopyTarget(
                    (int)MathF.Floor((left + covered.X) * dpiX / 96),
                    (int)MathF.Floor((top + covered.Y) * dpiY / 96),
                    (int)MathF.Ceiling((left + covered.Right) * dpiX / 96),
                    (int)MathF.Ceiling((top + covered.Bottom) * dpiY / 96),
                    dpiX,
                    dpiY
                );
                if (under is null)
                    return true;
                var place = new Vector2((under.Left - picture.Left) * 96f / dpiX, (under.Top - picture.Top) * 96f / dpiY);
                graph.BlendOver(under.Finish(), place, mode);
                covered = new DisplayRect(place.X, place.Y, under.Width * 96f / dpiX, under.Height * 96f / dpiY);
            }
            D2D1_MATRIX_3X2_F none = D2D1_MATRIX_3X2_F.Identity;
            _rt.SetTransform(in none);
            // D2D1_COMPOSITE_MODE's numbers.
            int composite =
                paint.Blend == DisplayBlend.PlusLighter ? 9
                : paint.Blend != DisplayBlend.Normal ? 0
                : paint.Composition switch
                {
                    LayerComposition.Inside => 2,
                    LayerComposition.KeepUnder => 3,
                    LayerComposition.Outside => 4,
                    LayerComposition.Either => 8,
                    _ => 0,
                };
            graph.Draw(left, top, covered, composite);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            graph.Release();
            under?.Dispose();
        }
    }

    // A chain of effects that starts at a bitmap. Every length is in the target's units and starts at the bitmap's corner.
    private unsafe ref struct EffectGraph(IntPtr device, IntPtr bitmap)
    {
        private static readonly Guid ColorMatrix = new("921F03D6-641C-47DF-852D-B4BB6153AE11");
        private static readonly Guid Affine = new("6AA97485-6354-4CFC-908C-E4A74F62C96C");
        private static readonly Guid Composite = new("48FC9F51-F6AC-48F1-8B58-3B28AC46F76D");
        private static readonly Guid Blend = new("81C5B77B-13F8-4CDD-AD20-C890547AC65D");

        // D2D1_PROPERTY_TYPE.
        private const int Bool = 2;
        private const int Float = 5;
        private const int Vector4 = 8;
        private const int Enum = 11;
        private const int Matrix3x2 = 14;
        private const int Matrix5x4 = 17;

        private readonly List<IntPtr> _held = [];
        private IntPtr _image = bitmap;

        // D2D1_BLEND_MODE, or null where the drawing itself does it.
        internal static uint? ModeOf(DisplayBlend blend) =>
            blend switch
            {
                DisplayBlend.Multiply => 0,
                DisplayBlend.Screen => 1,
                DisplayBlend.Darken => 2,
                DisplayBlend.Lighten => 3,
                DisplayBlend.ColorBurn => 5,
                DisplayBlend.ColorDodge => 9,
                DisplayBlend.Overlay => 11,
                DisplayBlend.SoftLight => 12,
                DisplayBlend.HardLight => 13,
                DisplayBlend.Difference => 18,
                DisplayBlend.Exclusion => 19,
                DisplayBlend.Hue => 20,
                DisplayBlend.Saturation => 21,
                DisplayBlend.Color => 22,
                DisplayBlend.Luminosity => 23,
                _ => null,
            };

        internal void Blur(float deviation, bool extendsEdges)
        {
            IntPtr effect = Create(D2DDeviceContextHelper.CLSID_D2D1GaussianBlur, _image);
            Set(effect, 0, Float, &deviation, sizeof(float));
            uint hard = extendsEdges ? 1u : 0;
            Set(effect, 2, Enum, &hard, sizeof(uint));
            _image = OutputOf(effect);
        }

        internal void DropShadow(Vector2 offset, float deviation, DisplayColor color)
        {
            IntPtr shadow = Create(D2DDeviceContextHelper.CLSID_D2D1Shadow, _image);
            Set(shadow, 0, Float, &deviation, sizeof(float));
            Set(shadow, 1, Vector4, &color, (uint)sizeof(DisplayColor));
            IntPtr both = Create(Composite, Moved(OutputOf(shadow), offset));
            SetInput(both, 1, _image);
            _image = OutputOf(both);
        }

        internal void Colors(IReadOnlyList<float> rows)
        {
            // Direct2D's has a row for each channel that goes in, and the last for what is added.
            float* matrix = stackalloc float[20];
            for (int to = 0; to < 4; to++)
            for (int from = 0; from < 5; from++)
                matrix[from * 4 + to] = rows[to * 5 + from];
            IntPtr effect = Create(ColorMatrix, _image);
            Set(effect, 0, Matrix5x4, matrix, 20 * sizeof(float));
            int clamps = 1;
            Set(effect, 2, Bool, &clamps, sizeof(int));
            _image = OutputOf(effect);
        }

        internal void BlendOver(IntPtr under, Vector2 place, uint mode)
        {
            IntPtr effect = Create(Blend, Moved(under, place));
            SetInput(effect, 1, _image);
            Set(effect, 0, Enum, &mode, sizeof(uint));
            _image = OutputOf(effect);
        }

        internal readonly void Draw(float x, float y, DisplayRect part, int composite)
        {
            var drawImage = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, D2D1_POINT_2F*, D2D1_RECT_F*, int, int, void>)
                (*(void***)device)[83];
            var at = new D2D1_POINT_2F(x + part.X, y + part.Y);
            var rect = new D2D1_RECT_F(part.X, part.Y, part.Right, part.Bottom);
            drawImage(device, _image, &at, &rect, 1, composite);
        }

        internal readonly void Release()
        {
            for (int i = _held.Count - 1; i >= 0; i--)
                Marshal.Release(_held[i]);
            _held.Clear();
        }

        private readonly IntPtr Moved(IntPtr image, Vector2 by)
        {
            IntPtr effect = Create(Affine, image);
            float* matrix = stackalloc float[] { 1, 0, 0, 1, by.X, by.Y };
            Set(effect, 2, Matrix3x2, matrix, 6 * sizeof(float));
            return OutputOf(effect);
        }

        private readonly IntPtr Create(Guid kind, IntPtr input)
        {
            var createEffect = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)(*(void***)device)[63];
            IntPtr effect = IntPtr.Zero;
            Marshal.ThrowExceptionForHR(createEffect(device, &kind, &effect));
            _held.Add(effect);
            SetInput(effect, 0, input);
            return effect;
        }

        private static void SetInput(IntPtr effect, uint index, IntPtr image) =>
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, int, void>)(*(void***)effect)[14])(effect, index, image, 1);

        private static void Set(IntPtr effect, uint property, int type, void* value, uint size) =>
            Marshal.ThrowExceptionForHR(
                ((delegate* unmanaged[Stdcall]<IntPtr, uint, int, void*, uint, int>)(*(void***)effect)[9])(
                    effect,
                    property,
                    type,
                    value,
                    size
                )
            );

        private readonly IntPtr OutputOf(IntPtr effect)
        {
            IntPtr output = IntPtr.Zero;
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, void>)(*(void***)effect)[18])(effect, &output);
            if (output == IntPtr.Zero)
                throw new InvalidOperationException("The effect has no output.");
            _held.Add(output);
            return output;
        }
    }
}
