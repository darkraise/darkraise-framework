using Darkraise.Layout.Text;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// Mirrors Direct2DDrawingContext's row-vector post-multiply transform convention exactly —
/// renderer transform-composition bugs only reproduce under the real composition order, so a
/// simpler fake would silently pass broken code.
/// </summary>
internal sealed class RecordingDrawingContext : IDrawingContext, IShapedTextContext, ILayerContext
{
    /// <summary>A picture made on this recorder. A copy of a backdrop has no context.</summary>
    internal sealed class RecordedLayer(RectangleF bounds, RecordingDrawingContext? context) : ILayerPicture
    {
        internal RectangleF Bounds => bounds;

        internal RecordingDrawingContext? Drawing => context;

        internal bool IsCopy => context is null;

        internal bool IsDisposed { get; private set; }

        public IDrawingContext Context => context ?? throw new InvalidOperationException("The picture is a copy.");

        public void Dispose() => IsDisposed = true;
    }

    internal readonly record struct RecordedLayerDraw(
        RecordedLayer Layer,
        LayerPaint Paint,
        (float X, float Y, float W, float H)? ActiveClip,
        int Sequence
    );

    /// <summary>Whether <see cref="ILayerContext"/> makes pictures; off, as on a target without them.</summary>
    internal bool HasLayers { get; init; }

    internal List<RecordedLayer> Layers { get; } = [];

    internal List<RecordedLayerDraw> LayerDraws { get; } = [];

    ILayerPicture? ILayerContext.OpenLayer(RectangleF bounds)
    {
        if (!HasLayers)
            return null;
        var layer = new RecordedLayer(
            bounds,
            new RecordingDrawingContext
            {
                HasLayers = true,
                _m = _m,
                PixelScale = PixelScale,
            }
        );
        Layers.Add(layer);
        return layer;
    }

    ILayerPicture? ILayerContext.CopyBackdrop(RectangleF bounds)
    {
        if (!HasLayers)
            return null;
        var copy = new RecordedLayer(bounds, null);
        Layers.Add(copy);
        return copy;
    }

    void ILayerContext.DrawLayer(ILayerPicture picture, LayerPaint paint) =>
        LayerDraws.Add(new RecordedLayerDraw((RecordedLayer)picture, paint, ActiveClip, NextSequence()));

    internal readonly record struct RecordedShape(
        string Text,
        string FontFamily,
        float EmSize,
        int FontStyle,
        TextCluster[] Clusters,
        TextRunContext? Context = null
    );

    internal readonly record struct RecordedGlyphs(
        string Text,
        float X,
        float Baseline,
        Color Color,
        int Sequence,
        bool Outlined = false,
        float? Deviation = null
    );

    /// <summary>Every <see cref="IShapedTextContext.Shape"/> call, in call order.</summary>
    public List<RecordedShape> Shapes { get; } = [];

    /// <summary>Every <see cref="IShapedTextContext.Draw"/>, <see cref="IShapedTextContext.DrawOutlined"/> and
    /// <see cref="IShapedTextContext.DrawShadow"/> call, its origin through the current transform. Only a shadow has a
    /// deviation, untransformed.</summary>
    public List<RecordedGlyphs> ShapedDraws { get; } = [];

    // Process-wide, because a painter may draw a run shaped on one recorder into another.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ShapedText, string> ShapedTexts = new();

    public ShapedText Shape(string text, string fontFamily, float emSize, int fontStyle, ReadOnlySpan<TextCluster> clusters) =>
        ((IShapedTextContext)this).Shape(text, fontFamily, emSize, fontStyle, clusters, context: null);

    ShapedText IShapedTextContext.Shape(
        string text,
        string fontFamily,
        float emSize,
        int fontStyle,
        ReadOnlySpan<TextCluster> clusters,
        TextRunContext? context
    )
    {
        Shapes.Add(new RecordedShape(text, fontFamily, emSize, fontStyle, clusters.ToArray(), context));
        float advance = 0;
        foreach (TextCluster cluster in clusters)
            advance += cluster.Advance;
        // Stands for the run an emoji font would shape.
        GlyphRunData[] runs = text.Any(char.IsSurrogate) ? [ColorRun(emSize)] : [];
        var shaped = new ShapedText(runs, [], emSize * 0.8f, emSize * 0.2f, advance);
        ShapedTexts.AddOrUpdate(shaped, text);
        return shaped;
    }

    private static GlyphRunData ColorRun(float emSize) =>
        new()
        {
            HasColorGlyphs = true,
            EmSize = emSize,
            X = 0,
            Y = 0,
            BidiLevel = 0,
            TextStart = 0,
            Indices = [],
            ClusterMap = [],
            Advances = [],
            Offsets = [],
        };

    public void Draw(ShapedText text, float x, float baseline, Color foreground)
    {
        ObjectDisposedException.ThrowIf(text.IsDisposed, text);
        var (tx, ty) = TransformPoint(x, baseline);
        ShapedTexts.TryGetValue(text, out string? shapedText);
        ShapedDraws.Add(new RecordedGlyphs(shapedText!, tx, ty, foreground, NextSequence()));
    }

    public void DrawOutlined(ShapedText text, float x, float baseline, Color foreground)
    {
        ObjectDisposedException.ThrowIf(text.IsDisposed, text);
        var (tx, ty) = TransformPoint(x, baseline);
        ShapedTexts.TryGetValue(text, out string? shapedText);
        ShapedDraws.Add(new RecordedGlyphs(shapedText!, tx, ty, foreground, NextSequence(), Outlined: true));
    }

    public void DrawShadow(ShapedText text, float x, float baseline, Color color, float deviation)
    {
        ObjectDisposedException.ThrowIf(text.IsDisposed, text);
        var (tx, ty) = TransformPoint(x, baseline);
        ShapedTexts.TryGetValue(text, out string? shapedText);
        ShapedDraws.Add(new RecordedGlyphs(shapedText!, tx, ty, color, NextSequence(), Outlined: true, deviation));
    }

    /// <summary>Path clips, each recorded as its transformed bounding box; they take part in <see cref="ClipDepth"/>.</summary>
    public List<RecordedRect> PathClips { get; } = [];

    /// <summary>The untransformed vertices of each path clip, parallel to <see cref="PathClips"/>; an arc contributes the
    /// corners of its ellipse's bounding box, as in <see cref="PathPoints"/>.</summary>
    public List<IReadOnlyList<(float X, float Y)>> ClipPathPoints { get; } = [];

    internal readonly record struct RecordedRect(
        string Op,
        float X,
        float Y,
        float W,
        float H,
        Color Color,
        float Thickness = 0f,
        float Radius = 0f,
        Color BorderColor = default,
        int Sequence = 0,
        CornerRadius Corners = default,
        (float X, float Y, float W, float H)? ActiveClip = null
    );

    internal readonly record struct RecordedShadow(
        float X,
        float Y,
        float W,
        float H,
        float Radius,
        BoxShadow Shadow,
        int Sequence = 0
    );

    internal readonly record struct RecordedImage(
        string Op,
        float DestX,
        float DestY,
        float DestW,
        float DestH,
        int PixelWidth,
        int PixelHeight,
        float SrcX = 0f,
        float SrcY = 0f,
        float SrcW = 0f,
        float SrcH = 0f,
        BitmapInterpolation Interpolation = BitmapInterpolation.NearestNeighbor,
        float Opacity = 1f,
        int Sequence = 0,
        byte[]? Pixels = null,
        (float X, float Y, float W, float H)? ActiveClip = null
    );

    internal readonly record struct RecordedText(
        string Text,
        string FontFamily,
        float FontSize,
        int FontStyle,
        Color Color,
        float X,
        float Y,
        float W,
        float H,
        int HAlign = 0,
        int VAlign = 0,
        bool Trim = false,
        int Sequence = 0,
        bool WordWrap = false
    );

    internal readonly record struct RecordedGradient(
        float X,
        float Y,
        float W,
        float H,
        CornerRadius Radius,
        LinearGradient Gradient,
        int Sequence = 0
    );

    /// <summary>
    /// Backing factory for <see cref="CreateRetainedBitmap"/> — unset, the call throws like the
    /// interface default, so tests that never touch retained bitmaps are unaffected. Residency tests
    /// point it at a real manager/software-target pair (RetainedBitmap's upload path is native D2D, so
    /// a purely fake bitmap cannot exist) while this fake still observes that creation goes through the
    /// CONTEXT abstraction and counts how often.
    /// </summary>
    public Func<int, int, RetainedBitmap>? RetainedBitmapFactory { get; set; }

    public int RetainedBitmapCreations { get; private set; }

    public RetainedBitmap CreateRetainedBitmap(int width, int height)
    {
        if (RetainedBitmapFactory is null)
            throw new NotSupportedException("Set RetainedBitmapFactory to use CreateRetainedBitmap on this fake.");
        RetainedBitmap bitmap = RetainedBitmapFactory(width, height);
        RetainedBitmapCreations++;
        return bitmap;
    }

    public bool CanDrawRetainedBitmap(RetainedBitmap bitmap) => RetainedBitmapFactory is not null;

    public List<RecordedRect> Rects { get; } = [];
    public List<RecordedRect> Clips { get; } = [];

    internal readonly record struct RecordedClip(float X, float Y, float W, float H, bool Aliased, int Sequence);

    /// <summary>World-space clips set through the float overload that names its edge mode.</summary>
    public List<RecordedClip> ClipsF { get; } = [];

    public List<(Color Color, int Sequence)> Clears { get; } = [];
    public List<RecordedRect> RoundedClips { get; } = [];

    /// <summary>Paint-order sequence number recorded for each <see cref="ResetClip"/> call — lets
    /// tests assert an op painted after a clip was released (e.g. an indicator drawn outside a
    /// spectrum's clip bracket) without disturbing <see cref="ClipDepth"/> or any other op's recording.</summary>
    public List<int> ResetClipSequences { get; } = [];

    /// <summary>Current clip-stack depth. Should be 0 once every SetClip/SetClipRoundedRect has been
    /// matched by a ResetClip — tests use this to catch an unbalanced clip bracket.</summary>
    public int ClipDepth => _clipStack.Count;
    public List<float> OpacityPushes { get; } = [];

    /// <summary>Paint-order sequence number recorded for each <see cref="PopOpacity"/> call, to tell what is drawn inside an
    /// opacity layer from what follows it.</summary>
    public List<int> OpacityPopSequences { get; } = [];
    public List<int> PathPointCounts { get; } = [];

    /// <summary>
    /// The untransformed vertices of each filled/stroked path, parallel to <see cref="PathPointCounts"/>.
    /// Corner-arc geometry survives here (an arc contributes its ellipse bounding box), which the
    /// bounding box stored on the <see cref="RecordedRect"/> collapses away.
    /// </summary>
    public List<IReadOnlyList<(float X, float Y)>> PathPoints { get; } = [];
    public List<RecordedText> Texts { get; } = [];

    /// <summary>Every string passed to MeasureText, in call order.</summary>
    public List<string> MeasuredTexts { get; } = [];
    public List<DashStyle> Dashes { get; } = [];

    // Direct2D documents nothing for such a length, so the test that draws one fails there and then.
    private void RecordDash(in DashStyle dash)
    {
        foreach (float length in dash.Pattern)
            if (!float.IsFinite(length) || length < 0)
                throw new ArgumentOutOfRangeException(
                    nameof(dash),
                    FormattableString.Invariant($"A dash or gap of {length} line widths is not finite or is negative.")
                );
        Dashes.Add(dash);
    }

    public List<RecordedShadow> Shadows { get; } = [];
    public List<RecordedImage> Images { get; } = [];
    public List<RecordedGradient> Gradients { get; } = [];

    private (float M11, float M12, float M21, float M22, float M31, float M32) _m = (1, 0, 0, 1, 0, 0);

    // Each snapshot carries the clip DEPTH as well as the transform, mirroring
    // Direct2DDrawingContext.SaveState — otherwise a clip pushed inside a Save/Restore bracket (as
    // VisualTreeRenderer's ClipContent bracket does) would never be popped here, and the stale innermost
    // clip would go on suppressing DrawBoxShadow records for the rest of the recording.
    private readonly List<((float, float, float, float, float, float) Transform, int ClipDepth)> _saved = [];

    // Monotonic paint-order counter shared across every recorded op (rects, clips, shadows, ...) so tests
    // can pin ordering between two ops recorded into DIFFERENT lists — e.g. a container's own shadow
    // (Shadows) versus its child clip (Clips), which VisualTreeRenderer emits in that exact sequence.
    private int _nextSequence;

    private int NextSequence() => _nextSequence++;

    // Recorded as one op: the interface's default body paints 32 stripes, which hides what was asked for.
    public void FillRoundedRectGradient(float x, float y, float w, float h, CornerRadius radius, LinearGradient gradient)
    {
        var (tx, ty) = TransformPoint(x, y);
        Gradients.Add(new RecordedGradient(tx, ty, w, h, radius, gradient, NextSequence()));
    }

    // World-space clip rectangles, innermost last — SetClip/SetClipRoundedRect push (intersected with
    // any active parent clip), ResetClip pops. Lets DrawBoxShadow tell whether a descendant's own ink
    // has zero geometric overlap with an active ancestor clip, the one op this fake filters (§13.2's
    // ink-vs-layout rule) — every other recorded op stays unconditional so unrelated render tests that
    // don't care about clip geometry are unaffected.
    private readonly List<(float X, float Y, float W, float H)> _clipStack = [];

    private static (float X, float Y, float W, float H) Intersect(
        (float X, float Y, float W, float H) a,
        (float X, float Y, float W, float H) b
    )
    {
        float x0 = MathF.Max(a.X, b.X);
        float y0 = MathF.Max(a.Y, b.Y);
        float x1 = MathF.Min(a.X + a.W, b.X + b.W);
        float y1 = MathF.Min(a.Y + a.H, b.Y + b.H);
        return (x0, y0, MathF.Max(0f, x1 - x0), MathF.Max(0f, y1 - y0));
    }

    private (float X, float Y, float W, float H)? ActiveClip => _clipStack.Count > 0 ? _clipStack[^1] : null;

    private void PushClip(float x, float y, float w, float h) =>
        _clipStack.Add(_clipStack.Count > 0 ? Intersect(_clipStack[^1], (x, y, w, h)) : (x, y, w, h));

    private void PopClip()
    {
        if (_clipStack.Count > 0)
            _clipStack.RemoveAt(_clipStack.Count - 1);
    }

    private bool IsFullyClippedAway(float x, float y, float w, float h)
    {
        if (_clipStack.Count == 0)
            return false;
        var overlap = Intersect(_clipStack[^1], (x, y, w, h));
        return overlap.W <= 0f || overlap.H <= 0f;
    }

    private void Append(float b11, float b12, float b21, float b22, float b31, float b32)
    {
        _m = (
            _m.M11 * b11 + _m.M12 * b21,
            _m.M11 * b12 + _m.M12 * b22,
            _m.M21 * b11 + _m.M22 * b21,
            _m.M21 * b12 + _m.M22 * b22,
            _m.M31 * b11 + _m.M32 * b21 + b31,
            _m.M31 * b12 + _m.M32 * b22 + b32
        );
    }

    public void MultiplyTransform(System.Numerics.Matrix3x2 transform)
    {
        (float M11, float M12, float M21, float M22, float M31, float M32) current = _m;
        _m = (transform.M11, transform.M12, transform.M21, transform.M22, transform.M31, transform.M32);
        Append(current.M11, current.M12, current.M21, current.M22, current.M31, current.M32);
    }

    internal int Translations { get; private set; }

    public void Translate(float dx, float dy)
    {
        Translations++;
        Append(1, 0, 0, 1, dx, dy);
    }

    public void Scale(float sx, float sy) => Append(sx, 0, 0, sy, 0, 0);

    public void Rotate(float angle)
    {
        float rad = angle * MathF.PI / 180f;
        Append(MathF.Cos(rad), MathF.Sin(rad), -MathF.Sin(rad), MathF.Cos(rad), 0, 0);
    }

    public void ResetTransform() => _m = (1, 0, 0, 1, 0, 0);

    /// <summary>Stands in for the render target's DPI / 96.</summary>
    public float PixelScale { get; set; } = 1f;

    public (float X, float Y) TransformPoint(float x, float y) =>
        (x * _m.M11 + y * _m.M21 + _m.M31, x * _m.M12 + y * _m.M22 + _m.M32);

    /// <summary>Token = list index of the snapshot (engine returns count-after-push); both schemes are
    /// equivalent when tokens are used as opaque paired values, which is the only supported usage.</summary>
    public uint SaveState()
    {
        _saved.Add((_m, _clipStack.Count));
        return (uint)(_saved.Count - 1);
    }

    public void RestoreState(uint state)
    {
        // Unwind snapshot-by-snapshot rather than jumping straight to `state`, matching
        // Direct2DDrawingContext.RestoreState: each popped snapshot releases the clips pushed after it.
        for (int i = _saved.Count - 1; i >= (int)state; i--)
        {
            var (transform, clipDepth) = _saved[i];
            while (_clipStack.Count > clipDepth)
                PopClip();
            _m = transform;
        }
        _saved.RemoveRange((int)state, _saved.Count - (int)state);
    }

    private void Record(
        string op,
        float x,
        float y,
        float w,
        float h,
        Color color,
        float thickness = 0f,
        float radius = 0f,
        Color borderColor = default
    )
    {
        var (x0, y0) = TransformPoint(x, y);
        var (x1, y1) = TransformPoint(x + w, y + h);
        Rects.Add(
            new RecordedRect(
                op,
                MathF.Min(x0, x1),
                MathF.Min(y0, y1),
                MathF.Abs(x1 - x0),
                MathF.Abs(y1 - y0),
                color,
                thickness,
                radius,
                borderColor,
                NextSequence(),
                ActiveClip: ActiveClip
            )
        );
    }

    public void FillRectangle(float x, float y, float w, float h, Color color) => Record("FillRectangle", x, y, w, h, color);

    public void FillRoundedRect(float x, float y, float w, float h, float radius, Color color) =>
        Record("FillRoundedRect", x, y, w, h, color, radius: radius);

    public void FillRoundedRectWithBorder(
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color background,
        Color border,
        float borderWidth = 1f
    ) => Record("FillRoundedRectWithBorder", x, y, w, h, background, borderWidth, radius, border);

    public void FillEllipse(float x, float y, float w, float h, Color color) => Record("FillEllipse", x, y, w, h, color);

    public void DrawRectangle(float x, float y, float w, float h, Color color, float thickness = 1f) =>
        Record("DrawRectangle", x, y, w, h, color, thickness);

    public void DrawRectangle(float x, float y, float w, float h, Color color, float thickness, in DashStyle dash)
    {
        RecordDash(dash);
        Record("DrawRectangle", x, y, w, h, color, thickness);
    }

    public void DrawRoundedRect(float x, float y, float w, float h, float radius, Color color, float thickness = 1f) =>
        Record("DrawRoundedRect", x, y, w, h, color, thickness, radius);

    public void DrawLine(float x1, float y1, float x2, float y2, Color color, float thickness = 1f) =>
        Record("DrawLine", MathF.Min(x1, x2), MathF.Min(y1, y2), MathF.Abs(x2 - x1), MathF.Abs(y2 - y1), color, thickness);

    public void DrawLine(float x1, float y1, float x2, float y2, Color color, float thickness, in DashStyle dash)
    {
        RecordDash(dash);
        DrawLine(x1, y1, x2, y2, color, thickness);
    }

    public void DrawEllipse(float x, float y, float w, float h, Color color, float thickness = 1f) =>
        Record("DrawEllipse", x, y, w, h, color, thickness);

    public void DrawText(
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
    )
    {
        var (tx, ty) = TransformPoint(x, y);
        Texts.Add(
            new RecordedText(
                text,
                fontFamily,
                fontSize,
                fontStyle,
                color,
                tx,
                ty,
                w,
                h,
                hAlign,
                vAlign,
                trim,
                NextSequence(),
                wordWrap
            )
        );
    }

    /// <summary>Off by default, so measures stay one line whatever is asked. On, a wrapped measure breaks the text
    /// into lines of maxWidth at the fixed glyph width, inside words too (as DirectWrite does with a word that does not
    /// fit), each line fontSize high.</summary>
    public bool MeasuresWrapping { get; set; }

    public (float Width, float Height) MeasureText(
        string text,
        string fontFamily,
        float fontSize,
        int fontStyle,
        float maxWidth = 10000f,
        bool wordWrap = false
    )
    {
        MeasuredTexts.Add(text);
        var width = text.Length * fontSize * 0.6f;
        if (!MeasuresWrapping || !wordWrap || width <= maxWidth)
            return (width, fontSize);
        var perLine = Math.Max(1, (int)MathF.Floor(maxWidth / (fontSize * 0.6f)));
        var lines = (text.Length + perLine - 1) / perLine;
        return (perLine * fontSize * 0.6f, lines * fontSize);
    }

    public int PathsCreated { get; private set; }

    public IPathBuilder CreatePath()
    {
        PathsCreated++;
        return new RecordingPath();
    }

    public void FillPath(IPathBuilder path, Color color) => RecordPath("FillPath", path, color, 0f);

    public void StrokePath(IPathBuilder path, Color color, float thickness = 1f, int lineCap = 0, int lineJoin = 0) =>
        RecordPath("StrokePath", path, color, thickness);

    public void StrokePath(IPathBuilder path, Color color, float thickness, in DashStyle dash, int lineCap = 0, int lineJoin = 0)
    {
        RecordDash(dash);
        RecordPath("StrokePath", path, color, thickness);
    }

    private void RecordPath(string op, IPathBuilder path, Color color, float thickness)
    {
        if (path is not RecordingPath rp || rp.Points.Count == 0)
            return;
        float minX = float.MaxValue,
            minY = float.MaxValue,
            maxX = float.MinValue,
            maxY = float.MinValue;
        foreach (var (px, py) in rp.Points)
        {
            var (tx, ty) = TransformPoint(px, py);
            minX = MathF.Min(minX, tx);
            minY = MathF.Min(minY, ty);
            maxX = MathF.Max(maxX, tx);
            maxY = MathF.Max(maxY, ty);
        }
        Rects.Add(
            new RecordedRect(
                op,
                minX,
                minY,
                maxX - minX,
                maxY - minY,
                color,
                thickness,
                Sequence: NextSequence(),
                ActiveClip: ActiveClip
            )
        );
        PathPointCounts.Add(rp.Points.Count);
        PathPoints.Add(rp.Points.ToArray());
    }

    public void SetClip(int x, int y, int w, int h)
    {
        var (x0, y0) = TransformPoint(x, y);
        var (x1, y1) = TransformPoint(x + w, y + h);
        float rx = MathF.Min(x0, x1),
            ry = MathF.Min(y0, y1),
            rw = MathF.Abs(x1 - x0),
            rh = MathF.Abs(y1 - y0);
        Clips.Add(new RecordedRect("SetClip", rx, ry, rw, rh, default, Sequence: NextSequence()));
        PushClip(rx, ry, rw, rh);
    }

    public void SetClip(float x, float y, float w, float h, bool aliased)
    {
        var (x0, y0) = TransformPoint(x, y);
        var (x1, y1) = TransformPoint(x + w, y + h);
        ClipsF.Add(
            new RecordedClip(
                MathF.Min(x0, x1),
                MathF.Min(y0, y1),
                MathF.Abs(x1 - x0),
                MathF.Abs(y1 - y0),
                aliased,
                NextSequence()
            )
        );
        int ix = (int)MathF.Floor(x),
            iy = (int)MathF.Floor(y);
        var (px0, py0) = TransformPoint(ix, iy);
        var (px1, py1) = TransformPoint((int)MathF.Ceiling(x + w), (int)MathF.Ceiling(y + h));
        PushClip(MathF.Min(px0, px1), MathF.Min(py0, py1), MathF.Abs(px1 - px0), MathF.Abs(py1 - py0));
    }

    public void Clear(Color color) => Clears.Add((color, NextSequence()));

    public int BackdropBlurCount { get; private set; }

    // Records the interface default's tint fill too, so tests that read Rects see what they did before.
    public void FillRoundedRectBackdropBlur(float x, float y, float w, float h, CornerRadius radius, float blurRadius, Color tint)
    {
        BackdropBlurCount++;
        ((IDrawingContext)this).FillRoundedRect(x, y, w, h, radius, tint);
    }

    public void SetClipRoundedRect(float x, float y, float w, float h, CornerRadius radius)
    {
        var (x0, y0) = TransformPoint(x, y);
        var (x1, y1) = TransformPoint(x + w, y + h);
        float rx = MathF.Min(x0, x1),
            ry = MathF.Min(y0, y1),
            rw = MathF.Abs(x1 - x0),
            rh = MathF.Abs(y1 - y0);
        RoundedClips.Add(
            new RecordedRect(
                "SetClipRoundedRect",
                rx,
                ry,
                rw,
                rh,
                default,
                Thickness: 0f,
                Radius: radius.TopLeft,
                Sequence: NextSequence(),
                Corners: radius
            )
        );
        PushClip(rx, ry, rw, rh);
    }

    public void ResetClip()
    {
        ResetClipSequences.Add(NextSequence());
        PopClip();
    }

    public void SetClipPath(IPathBuilder path)
    {
        if (path is not RecordingPath rp || rp.Points.Count == 0)
            return;
        float minX = float.MaxValue,
            minY = float.MaxValue,
            maxX = float.MinValue,
            maxY = float.MinValue;
        foreach (var (px, py) in rp.Points)
        {
            var (tx, ty) = TransformPoint(px, py);
            minX = MathF.Min(minX, tx);
            minY = MathF.Min(minY, ty);
            maxX = MathF.Max(maxX, tx);
            maxY = MathF.Max(maxY, ty);
        }
        PathClips.Add(new RecordedRect("SetClipPath", minX, minY, maxX - minX, maxY - minY, default, Sequence: NextSequence()));
        ClipPathPoints.Add(rp.Points.ToArray());
        PushClip(minX, minY, maxX - minX, maxY - minY);
    }

    public void FillRoundedRectSides(
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color color,
        bool roundLeft,
        bool roundRight
    ) => Record("FillRoundedRectSides", x, y, w, h, color);

    public void FillRoundedRectTopBottom(
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color color,
        bool roundTop,
        bool roundBottom
    ) => Record("FillRoundedRectTopBottom", x, y, w, h, color);

    public void PushOpacity(float opacity) => OpacityPushes.Add(opacity);

    public void PopOpacity() => OpacityPopSequences.Add(NextSequence());

    public void DrawBoxShadow(float x, float y, float w, float h, float radius, BoxShadow shadow)
    {
        var (x0, y0) = TransformPoint(x, y);
        var (x1, y1) = TransformPoint(x + w, y + h);
        float rx = MathF.Min(x0, x1),
            ry = MathF.Min(y0, y1),
            rw = MathF.Abs(x1 - x0),
            rh = MathF.Abs(y1 - y0);
        if (IsFullyClippedAway(rx, ry, rw, rh))
            return;
        Shadows.Add(new RecordedShadow(rx, ry, rw, rh, radius, shadow, NextSequence()));
    }

    public void DrawImageData(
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
        var (x0, y0) = TransformPoint(dx, dy);
        var (x1, y1) = TransformPoint(dx + dw, dy + dh);
        Images.Add(
            new RecordedImage(
                "DrawImageData",
                MathF.Min(x0, x1),
                MathF.Min(y0, y1),
                MathF.Abs(x1 - x0),
                MathF.Abs(y1 - y0),
                width,
                height,
                Opacity: opacity,
                Sequence: NextSequence()
            )
        );
    }

    public void DrawImageData(
        byte[] bgraPremultiplied,
        int width,
        int height,
        float dx,
        float dy,
        float dw,
        float dh,
        BitmapInterpolation interpolation,
        float opacity = 1f
    )
    {
        var (x0, y0) = TransformPoint(dx, dy);
        var (x1, y1) = TransformPoint(dx + dw, dy + dh);
        Images.Add(
            new RecordedImage(
                "DrawImageData",
                MathF.Min(x0, x1),
                MathF.Min(y0, y1),
                MathF.Abs(x1 - x0),
                MathF.Abs(y1 - y0),
                width,
                height,
                Interpolation: interpolation,
                Opacity: opacity,
                Sequence: NextSequence(),
                Pixels: bgraPremultiplied,
                ActiveClip: ActiveClip
            )
        );
    }

    /// <summary>Every <see cref="IDrawingContext.RefreshImageData"/> call that covers a whole array, by the array.</summary>
    public List<byte[]> WholeImageRefreshes { get; } = [];

    public void RefreshImageData(byte[] bgraPremultiplied, int width, int height, int x, int y, int regionWidth, int regionHeight)
    {
        if ((x, y, regionWidth, regionHeight) == (0, 0, width, height))
            WholeImageRefreshes.Add(bgraPremultiplied);
    }

    public void DrawRetainedBitmap(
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
        var (x0, y0) = TransformPoint(dx, dy);
        var (x1, y1) = TransformPoint(dx + dw, dy + dh);
        Images.Add(
            new RecordedImage(
                "DrawRetainedBitmap",
                MathF.Min(x0, x1),
                MathF.Min(y0, y1),
                MathF.Abs(x1 - x0),
                MathF.Abs(y1 - y0),
                bitmap.Width,
                bitmap.Height,
                sx,
                sy,
                sw,
                sh,
                interpolation,
                opacity,
                NextSequence()
            )
        );
    }

    public void Dispose() { }

    internal sealed class RecordingPath : IPathBuilder
    {
        public List<(float X, float Y)> Points { get; } = [];

        public void MoveTo(float x, float y) => Points.Add((x, y));

        public void LineTo(float x, float y) => Points.Add((x, y));

        public void ArcTo(float x, float y, float w, float h, float startAngle, float sweepAngle)
        {
            // Record arc extremes coarsely: bounding box corners of the ellipse.
            Points.Add((x, y));
            Points.Add((x + w, y + h));
        }

        public void BezierTo(float cx1, float cy1, float cx2, float cy2, float x, float y) => Points.Add((x, y));

        public void AddLine(float x1, float y1, float x2, float y2)
        {
            Points.Add((x1, y1));
            Points.Add((x2, y2));
        }

        public void AddArc(float x, float y, float w, float h, float startAngle, float sweepAngle) =>
            ArcTo(x, y, w, h, startAngle, sweepAngle);

        public void AddEllipse(float x, float y, float w, float h)
        {
            Points.Add((x, y));
            Points.Add((x + w, y + h));
        }

        public void AddBezier(float x1, float y1, float cx1, float cy1, float cx2, float cy2, float x2, float y2)
        {
            Points.Add((x1, y1));
            Points.Add((x2, y2));
        }

        public void AddRoundedRect(float x, float y, float w, float h, float radius)
        {
            Points.Add((x, y));
            Points.Add((x + w, y + h));
        }

        public void CloseFigure() { }

        public void StartFigure() { }

        public void Dispose() { }
    }
}
