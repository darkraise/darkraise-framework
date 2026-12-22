namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// Drawing context for Direct2D rendering. Controls use this interface for all rendering.
/// </summary>
public interface IDrawingContext : IDisposable
{
    // ── Fill operations ──

    /// <summary>Fill an axis-aligned rectangle with a solid color.</summary>
    void FillRectangle(float x, float y, float w, float h, Color color);

    /// <summary>Fill a rounded rectangle with a solid color.</summary>
    void FillRoundedRect(float x, float y, float w, float h, float radius, Color color);

    /// <summary>Fill a rounded rectangle with per-corner radii.</summary>
    void FillRoundedRect(float x, float y, float w, float h, CornerRadius radius, Color color)
    {
        if (radius.IsUniform || !radius.HasRounding)
        {
            FillRoundedRect(x, y, w, h, radius.TopLeft, color);
            return;
        }
        using var path = CreatePath();
        path.AddRoundedRect(x, y, w, h, radius);
        FillPath(path, color);
    }

    /// <summary>
    /// Fill a rounded rectangle with a background color and a border ring: the body is filled in
    /// <paramref name="background"/>, then the border is stroked over it.
    /// </summary>
    void FillRoundedRectWithBorder(
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color background,
        Color border,
        float borderWidth = 1f
    )
    {
        // Fill then stroke, rather than filling the outer shape in the border colour and painting the
        // body over it. The old order is invisible for an opaque background and wrong for every other
        // one: a transparent or partially transparent body composites OVER the border colour instead of
        // replacing it, so "no fill" rendered as a solid block.
        // No geometry is derived here, because the two primitives already carry the contract every
        // implementation owes: a zero-alpha fill contributes nothing, and the stroke stays inside
        // the bounds it was given.
        FillRoundedRect(x, y, w, h, radius, background);
        DrawRoundedRect(x, y, w, h, radius, border, borderWidth);
    }

    /// <summary>Fill an axis-aligned ellipse with a solid color.</summary>
    void FillEllipse(float x, float y, float w, float h, Color color);

    /// <summary>
    /// Fill a rectangle with a transparency checkerboard: <paramref name="baseTone"/> everywhere, and
    /// <paramref name="alternate"/> on every square of side <paramref name="square"/> whose row and column, counted
    /// from (<paramref name="originX"/>, <paramref name="originY"/>), agree in parity. The default fills square by
    /// square, which is a few hundred thousand fills for small squares on a large surface; a backend that can tile a
    /// pattern overrides it with one fill.
    /// </summary>
    void FillCheckerboard(
        float x,
        float y,
        float w,
        float h,
        float originX,
        float originY,
        float square,
        Color baseTone,
        Color alternate
    ) => CheckerboardFill.FillSquares(this, x, y, w, h, originX, originY, square, baseTone, alternate);

    /// <summary>
    /// Fill a rounded rectangle with a linear gradient. The default
    /// implementation rasterises the gradient as a stack of solid-colour
    /// stripes along the gradient axis — visually approximate but works
    /// on any backend. Direct2D-aware backends override this to use a
    /// native <c>ID2D1LinearGradientBrush</c> for true smooth interpolation.
    /// </summary>
    void FillRoundedRectGradient(float x, float y, float w, float h, CornerRadius radius, LinearGradient gradient)
    {
        // Fallback: 32 horizontal stripes interpolating between adjacent stops.
        // The corners of the outer rounded rect are clipped via the corner fill
        // mask at the end. Without true gradient brush support we get visible
        // banding at high contrast; acceptable for status surfaces and the
        // glass-mode fog effects that this signature primarily serves.
        var stops = gradient.Stops.Span;
        if (stops.Length == 0)
            return;
        if (stops.Length == 1)
        {
            FillRoundedRect(x, y, w, h, radius, stops[0].Color);
            return;
        }

        // For the fallback we only honour the vertical-axis component — the
        // diagonal case would need per-pixel gradients which the stripe model
        // can't represent.
        const int stripes = 32;
        float stripeH = h / stripes;
        for (int i = 0; i < stripes; i++)
        {
            float t = (i + 0.5f) / stripes;
            var color = SampleGradient(stops, t);
            float sy = y + i * stripeH;
            // First and last stripe paint as rounded so the top/bottom corners
            // come out correct; interior stripes can paint as plain rectangles
            // because the rounded clip is provided by the surrounding tile.
            if (i == 0 || i == stripes - 1)
                FillRoundedRect(x, sy, w, stripeH + 1, radius, color);
            else
                FillRectangle(x, sy, w, stripeH + 1, color);
        }
    }

    /// <summary>Helper: interpolate a colour at position <paramref name="t"/> in [0,1] across the sorted stop list.</summary>
    private static Color SampleGradient(System.ReadOnlySpan<GradientStop> stops, float t)
    {
        if (t <= stops[0].Position)
            return stops[0].Color;
        if (t >= stops[^1].Position)
            return stops[^1].Color;
        for (int i = 1; i < stops.Length; i++)
        {
            if (t <= stops[i].Position)
            {
                float span = stops[i].Position - stops[i - 1].Position;
                float local = span <= 0 ? 0 : (t - stops[i - 1].Position) / span;
                return Color.Lerp(stops[i - 1].Color, stops[i].Color, local);
            }
        }
        return stops[^1].Color;
    }

    // ── Stroke operations ──

    /// <summary>Draw an axis-aligned rectangle outline.</summary>
    void DrawRectangle(float x, float y, float w, float h, Color color, float thickness = 1f);

    /// <summary>Draw a rounded rectangle outline.</summary>
    void DrawRoundedRect(float x, float y, float w, float h, float radius, Color color, float thickness = 1f);

    /// <summary>
    /// Draw a rounded rectangle outline with per-corner radii. The stroke sits INSIDE
    /// <paramref name="x"/>/<paramref name="y"/>/<paramref name="w"/>/<paramref name="h"/>: its outer
    /// edge traces those bounds rather than straddling them, matching the uniform overloads.
    /// </summary>
    void DrawRoundedRect(float x, float y, float w, float h, CornerRadius radius, Color color, float thickness = 1f)
    {
        if (radius.IsUniform || !radius.HasRounding)
        {
            DrawRoundedRect(x, y, w, h, radius.TopLeft, color, thickness);
            return;
        }
        // Backends centre a stroke on its geometry, so a hairline traced on the exact bounds covers two
        // device pixel columns at half coverage each — a soft double-width band, not one crisp line. The
        // uniform primitives get this inset applied for them inside the backend
        // (Direct2DDrawingContext.DrawRectangle/DrawRoundedRect); a path arrives there already baked, so
        // the same half-thickness inset of bounds AND radii has to happen where the path is built.
        float half = thickness / 2f;
        using var path = CreatePath();
        path.AddRoundedRect(x + half, y + half, MathF.Max(w - thickness, 0f), MathF.Max(h - thickness, 0f), radius.Inner(half));
        StrokePath(path, color, thickness);
    }

    /// <summary>Draw a straight line segment.</summary>
    void DrawLine(float x1, float y1, float x2, float y2, Color color, float thickness = 1f);

    /// <summary>Draw an axis-aligned ellipse outline.</summary>
    void DrawEllipse(float x, float y, float w, float h, Color color, float thickness = 1f);

    // ── Dashed stroke operations (FX-05: marching-ants selection outline) ──

    /// <summary>
    /// Draw an axis-aligned rectangle outline with a dash pattern. Default no-op for non-bitmap
    /// backends (mirrors <see cref="DrawImageData(byte[], int, int, float, float, float, float, float)"/>); the Direct2D backend resolves a cached native
    /// stroke style for <paramref name="dash"/>.
    /// </summary>
    void DrawRectangle(float x, float y, float w, float h, Color color, float thickness, in DashStyle dash)
    {
        // No-op default.
    }

    /// <summary>Draw a straight line segment with a dash pattern. Default no-op for non-bitmap backends.</summary>
    void DrawLine(float x1, float y1, float x2, float y2, Color color, float thickness, in DashStyle dash)
    {
        // No-op default.
    }

    // ── Text ──

    /// <summary>Draw a string inside the specified layout rectangle.</summary>
    /// <param name="text">The string to draw.</param>
    /// <param name="fontFamily">The font family name.</param>
    /// <param name="fontSize">The font size in device-independent pixels.</param>
    /// <param name="fontStyle">The font style flags.</param>
    /// <param name="color">The text color.</param>
    /// <param name="x">Layout rectangle left.</param>
    /// <param name="y">Layout rectangle top.</param>
    /// <param name="w">Layout rectangle width.</param>
    /// <param name="h">Layout rectangle height.</param>
    /// <param name="hAlign">Horizontal alignment: 0 = near, 1 = center, 2 = far.</param>
    /// <param name="vAlign">Vertical alignment: 0 = near, 1 = center, 2 = far.</param>
    /// <param name="wordWrap">When true, long strings wrap within the rectangle. Default false
    /// (single-line; clipped on overflow unless <paramref name="trim"/> is set) — matches typical
    /// UI text like buttons and tab headers.</param>
    /// <param name="trim">When true and <paramref name="wordWrap"/> is false, text that overflows
    /// the layout box trims to an ellipsis ("…") at the trailing edge instead of hard-clipping
    /// mid-glyph (design-system.md §13.3). Ignored when <paramref name="wordWrap"/> is true.</param>
    void DrawText(
        string text,
        string fontFamily,
        float fontSize,
        int fontStyle,
        Color color,
        float x,
        float y,
        float w,
        float h,
        int hAlign = 0,
        int vAlign = 0,
        bool wordWrap = false,
        bool trim = false
    );

    /// <summary>Measure the bounding box of <paramref name="text"/> without drawing it.</summary>
    /// <param name="text">The string to measure.</param>
    /// <param name="fontFamily">The font family name.</param>
    /// <param name="fontSize">The font size in device-independent pixels.</param>
    /// <param name="fontStyle">The font style flags.</param>
    /// <param name="maxWidth">The maximum layout width.</param>
    /// <param name="wordWrap">When true, <paramref name="maxWidth"/> constrains the layout and the
    /// returned height grows with wrapped lines. Default false (single-line measurement).</param>
    (float Width, float Height) MeasureText(
        string text,
        string fontFamily,
        float fontSize,
        int fontStyle,
        float maxWidth = 10000f,
        bool wordWrap = false
    );

    // ── Images ──

    /// <summary>
    /// Draw raw 32-bit pixel data, scaled into the destination rectangle (in the
    /// current transform's coordinate space). Pixels are premultiplied BGRA8, row-
    /// major, top-down, with stride <c>width * 4</c>. The default implementation is
    /// a no-op so non-bitmap backends compile; the Direct2D backend uploads the pixels
    /// to a bitmap and blits it. Intended for asset viewers (decoded textures, sprites).
    ///
    /// Backends may cache the upload against the ARRAY REFERENCE, so pass a new array to
    /// show new pixels; mutating an array already drawn is not guaranteed to be picked up.
    /// </summary>
    void DrawImageData(
        byte[] bgraPremultiplied,
        int width,
        int height,
        float dx,
        float dy,
        float dw,
        float dh,
        float opacity = 1f
    )
    {
        // No-op default.
    }

    /// <summary>
    /// <see cref="DrawImageData(byte[], int, int, float, float, float, float, float)"/> with an explicit
    /// sampling mode. The default forwards to that member, so a backend that implements only it still draws.
    /// </summary>
    void DrawImageData(
        byte[] bgraPremultiplied,
        int width,
        int height,
        float dx,
        float dy,
        float dw,
        float dh,
        BitmapInterpolation interpolation,
        float opacity = 1f
    ) => DrawImageData(bgraPremultiplied, width, height, dx, dy, dw, dh, opacity);

    /// <summary>
    /// The caller changed this region of an array it already drew. A backend that caches uploads by array
    /// reference copies the region into the cached bitmap; one that does not cache has nothing to do.
    /// </summary>
    void RefreshImageData(byte[] bgraPremultiplied, int width, int height, int x, int y, int regionWidth, int regionHeight)
    {
        // No-op default.
    }

    // ── Retained bitmaps (FX-01) ──

    /// <summary>
    /// Create a retained GPU bitmap, valid across frames until disposed. The default implementation
    /// throws so non-bitmap backends compile; the Direct2D backend allocates a native
    /// <c>ID2D1Bitmap</c> and tracks it in the owning window's render-target manager.
    /// </summary>
    RetainedBitmap CreateRetainedBitmap(int width, int height) =>
        throw new NotSupportedException("This drawing backend does not support retained bitmaps.");

    /// <summary>
    /// Rasterize an independent drawing into a retained bitmap of physical pixel dimensions.
    /// The callback uses logical coordinates scaled by <paramref name="scale"/>. Returns null
    /// when the backend cannot preserve its drawing capabilities in a retained image.
    /// </summary>
    RetainedBitmap? Rasterize(int width, int height, float scale, Action<IDrawingContext> draw) => null;

    /// <summary>Whether this context can attempt retained rasterization at the requested physical size.</summary>
    bool CanRasterize(int width, int height) => false;

    /// <summary>
    /// Whether this context is allowed to draw <paramref name="bitmap"/>. A retained bitmap belongs to the
    /// device that allocated it; handing one to a context on a different device is not a degraded draw but
    /// a failed one, and Direct2D discards the whole batch — including the clear — when it happens. The
    /// default is false so a backend that cannot allocate retained bitmaps also never claims to draw them.
    /// </summary>
    bool CanDrawRetainedBitmap(RetainedBitmap bitmap) => false;

    /// <summary>
    /// Draw a region of a <see cref="RetainedBitmap"/> into a destination rectangle, honoring the
    /// ambient transform (D28) — exactly the operation darkfoto's CanvasControl uses to paint its
    /// cached viewport each frame (nearest-neighbor above 400% zoom for crisp pixels, linear at/below).
    /// The default implementation is a no-op so non-bitmap backends compile (mirrors
    /// <see cref="DrawImageData(byte[], int, int, float, float, float, float, float)"/>); the Direct2D backend blits via
    /// <c>ID2D1RenderTarget::DrawBitmap</c>.
    /// </summary>
    /// <param name="bitmap">The retained bitmap to sample from.</param>
    /// <param name="dx">Destination left, in the current transform's coordinate space.</param>
    /// <param name="dy">Destination top.</param>
    /// <param name="dw">Destination width.</param>
    /// <param name="dh">Destination height.</param>
    /// <param name="sx">Source region left, in bitmap pixels.</param>
    /// <param name="sy">Source region top, in bitmap pixels.</param>
    /// <param name="sw">Source region width, in bitmap pixels.</param>
    /// <param name="sh">Source region height, in bitmap pixels.</param>
    /// <param name="interpolation">Sampling mode: nearest-neighbor (crisp) or linear (smooth).</param>
    /// <param name="opacity">Composite opacity, 0-1.</param>
    void DrawRetainedBitmap(
        RetainedBitmap bitmap,
        float dx,
        float dy,
        float dw,
        float dh,
        float sx,
        float sy,
        float sw,
        float sh,
        BitmapInterpolation interpolation,
        float opacity = 1f
    )
    {
        // No-op default.
    }

    // ── Paths ──

    /// <summary>Create a new, empty path builder. The caller is responsible for disposal.</summary>
    IPathBuilder CreatePath();

    /// <summary>Fill the closed shape described by <paramref name="path"/>.</summary>
    void FillPath(IPathBuilder path, Color color);

    /// <summary>Stroke the path described by <paramref name="path"/>.</summary>
    /// <param name="path">The path to stroke.</param>
    /// <param name="color">The stroke color.</param>
    /// <param name="thickness">The stroke thickness.</param>
    /// <param name="lineCap">0 = flat, 1 = square, 2 = round.</param>
    /// <param name="lineJoin">0 = miter, 1 = bevel, 2 = round.</param>
    void StrokePath(IPathBuilder path, Color color, float thickness = 1f, int lineCap = 0, int lineJoin = 0);

    /// <summary>
    /// Stroke the path described by <paramref name="path"/> with a dash pattern (FX-05). Default
    /// no-op for non-bitmap backends.
    /// </summary>
    /// <param name="path">The path to stroke.</param>
    /// <param name="color">Stroke color.</param>
    /// <param name="thickness">Stroke width in DIPs.</param>
    /// <param name="dash">Dash pattern and animation offset.</param>
    /// <param name="lineCap">0 = flat, 1 = square, 2 = round.</param>
    /// <param name="lineJoin">0 = miter, 1 = bevel, 2 = round.</param>
    void StrokePath(IPathBuilder path, Color color, float thickness, in DashStyle dash, int lineCap = 0, int lineJoin = 0)
    {
        // No-op default.
    }

    // ── State management ──

    /// <summary>Push a graphics state snapshot onto the state stack and return its token.</summary>
    uint SaveState();

    /// <summary>Restore the graphics state previously saved with <paramref name="state"/>.</summary>
    void RestoreState(uint state);

    /// <summary>Set the clip region to a pixel-aligned rectangle.</summary>
    void SetClip(int x, int y, int w, int h);

    void SetClip(float x, float y, float w, float h) =>
        SetClip(
            (int)MathF.Floor(x),
            (int)MathF.Floor(y),
            (int)MathF.Ceiling(x + w) - (int)MathF.Floor(x),
            (int)MathF.Ceiling(y + h) - (int)MathF.Floor(y)
        );

    /// <summary>
    /// Set an axis-aligned clip; when <paramref name="aliased"/> is true its edges snap to whole
    /// device pixels instead of blending, so a partial repaint leaves no half-covered edge pixels.
    /// </summary>
    void SetClip(float x, float y, float w, float h, bool aliased) => SetClip(x, y, w, h);

    /// <summary>Fill the current axis-aligned clip with <paramref name="color"/>, replacing what is there.</summary>
    void Clear(Color color) { }

    /// <summary>
    /// Clip to a rounded rectangle. Implementations that support layer-based
    /// masking honour <paramref name="radius"/> exactly; backends that don't fall
    /// back to the axis-aligned bounding box. Pair with <see cref="ResetClip"/>.
    /// </summary>
    void SetClipRoundedRect(float x, float y, float w, float h, CornerRadius radius)
    {
        // Fallback: axis-aligned. Backends override this for true rounded clipping.
        SetClip((int)x, (int)y, (int)w, (int)h);
    }

    /// <summary>Remove the current clip region.</summary>
    void ResetClip();

    // ── Transforms ──

    /// <summary>Translate the world transform by <paramref name="dx"/>, <paramref name="dy"/>.</summary>
    void Translate(float dx, float dy);

    /// <summary>Scale the world transform by <paramref name="sx"/>, <paramref name="sy"/>.</summary>
    void Scale(float sx, float sy);

    /// <summary>Rotate the world transform by <paramref name="angle"/> degrees.</summary>
    void Rotate(float angle);

    /// <summary>Reset the world transform to identity.</summary>
    void ResetTransform();

    /// <summary>
    /// Prepend <paramref name="transform"/> to the world transform: a point drawn afterwards is mapped by it first, then
    /// by the transform in force before (row vectors, as <see cref="System.Numerics.Matrix3x2"/> applies them). The
    /// default rebuilds the product through <see cref="ResetTransform"/>, <see cref="Scale"/>, <see cref="Rotate"/> and
    /// <see cref="Translate"/>, which keeps scale, rotation, reflection and translation but drops skew; a backend with a
    /// matrix overrides it.
    /// </summary>
    void MultiplyTransform(System.Numerics.Matrix3x2 transform)
    {
        var (ox, oy) = TransformPoint(0, 0);
        var (xx, xy) = TransformPoint(1, 0);
        var (yx, yy) = TransformPoint(0, 1);
        var product = transform * new System.Numerics.Matrix3x2(xx - ox, xy - oy, yx - ox, yy - oy, ox, oy);
        float scaleX = MathF.Sqrt(product.M11 * product.M11 + product.M12 * product.M12);
        float scaleY =
            scaleX > 0
                ? (product.M11 * product.M22 - product.M12 * product.M21) / scaleX
                : MathF.Sqrt(product.M21 * product.M21 + product.M22 * product.M22);
        ResetTransform();
        Scale(scaleX, scaleY);
        Rotate(MathF.Atan2(product.M12, product.M11) * (180f / MathF.PI));
        Translate(product.M31, product.M32);
    }

    /// <summary>Physical pixels per DIP of the target (render-target DPI / 96). Rasters generated for UI
    /// drawing are sized by this so they stay crisp at any DPI or zoom.</summary>
    float PixelScale => 1f;

    /// <summary>
    /// Map a point through the current world transform, returning its absolute
    /// position. Needed to pivot rotations/scales about a node's own centre:
    /// the Translate/Rotate/Scale ops compose in world space (post-multiply),
    /// so a pivot expressed in local coordinates must first be mapped to world.
    /// </summary>
    (float X, float Y) TransformPoint(float x, float y);

    // ── Selective corner rounding ──

    /// <summary>
    /// Fill a rounded rectangle where only the left or right corners are rounded.
    /// Used by <c>SegmentedControl</c> to render individual segment fills.
    /// </summary>
    void FillRoundedRectSides(float x, float y, float w, float h, float radius, Color color, bool roundLeft, bool roundRight);

    /// <summary>
    /// Fill a rounded rectangle where only the top or bottom corners are rounded.
    /// Used by <c>SegmentedControl</c> to render vertical segment fills.
    /// </summary>
    void FillRoundedRectTopBottom(float x, float y, float w, float h, float radius, Color color, bool roundTop, bool roundBottom);

    // ── Clip with path ──

    /// <summary>
    /// Set the clip region to the closed shape described by <paramref name="path"/>.
    /// Used by <c>SegmentedControl</c> and <c>ProgressBar</c> to clip fills inside rounded tracks.
    /// </summary>
    void SetClipPath(IPathBuilder path);

    // ── Opacity layers ──

    /// <summary>Push an opacity layer. All subsequent drawing is composited at the given opacity.</summary>
    void PushOpacity(float opacity);

    /// <summary>Pop the opacity layer pushed by PushOpacity.</summary>
    void PopOpacity();

    // ── Backdrop filter ──

    /// <summary>Running count of <see cref="FillRoundedRectBackdropBlur"/> calls on this context.</summary>
    int BackdropBlurCount => 0;

    /// <summary>
    /// Render a frosted-glass effect over a rounded rectangle. The default
    /// implementation paints a translucent surface tint with the requested
    /// fog opacity — visually distinct from a flat fill but without the
    /// per-pixel blur of a real Gaussian effect. Direct2D backends override
    /// this to use <c>CLSID_D2D1GaussianBlur</c> via
    /// <c>ID2D1DeviceContext::CreateEffect</c> when an
    /// <see cref="Darkraise.Win32UI.Graphics.Direct2D.D2DDeviceContextHelper"/>
    /// is available (Windows 8+ with the D3D 10.1+ driver).
    /// </summary>
    void FillRoundedRectBackdropBlur(float x, float y, float w, float h, CornerRadius radius, float blurRadius, Color tint)
    {
        // Approximation: layered tint with no actual backdrop sampling.
        // Visually distinct from a solid surface (the tint's alpha lets
        // the background tone through) but doesn't soften the pixels
        // behind. Good enough for popovers / dialogs / sheet headers; the
        // tradeoff shows itself only over busy backdrops like the
        // four-blob gradient canvas.
        FillRoundedRect(x, y, w, h, radius, tint);
    }

    // ── Box shadow ──

    /// <summary>
    /// Draw a box shadow with blur. The shadow shape matches the element's border-radius.
    /// Both backends use a multi-layer concentric rounded-rect approximation.
    /// </summary>
    void DrawBoxShadow(float x, float y, float w, float h, float radius, BoxShadow shadow);
}
