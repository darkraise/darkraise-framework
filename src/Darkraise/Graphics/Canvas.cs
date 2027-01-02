using System.Numerics;
using Darkraise.Graphics.Rasterization;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Graphics;

/// <summary>
/// Draws paths and pictures on a <see cref="PixelBuffer"/>. Every pixel a shape's edge crosses is covered by the exact share
/// of its area. One thread uses a canvas at a time; canvases on buffers of their own may draw at the same time, and bands of
/// one picture drawn one by one are the same as the picture drawn whole.
/// </summary>
/// <remarks>
/// Colours are mixed as they are stored: the canvas applies no colour profile and no gamma. A target without alpha counts as
/// opaque.
/// </remarks>
public sealed class Canvas
{
    private readonly GraphicsLimits _limits;
    private readonly CancellationToken _cancellationToken;
    private readonly Stack<State> _states = [];
    private readonly Stack<Group> _groups = [];
    private readonly Painter _painter;
    private Surface _surface;
    private State _state;
    private long _layerBytes;

    /// <summary>Creates a canvas.</summary>
    /// <param name="target">The buffer to draw on, interleaved gray or RGB. What it holds is kept and drawn over.</param>
    /// <param name="origin">
    /// Where the buffer's top left pixel lies in the picture; a buffer that holds a band of the picture gives its first row.
    /// </param>
    /// <param name="limits">What a drawing may cost; null for <see cref="GraphicsLimits.Default"/>.</param>
    /// <param name="cancellationToken">Stops a drawing on its way, which leaves the buffer partly drawn.</param>
    /// <exception cref="NotSupportedException">The buffer's format cannot be drawn on.</exception>
    public Canvas(
        PixelBuffer target,
        PointI origin = default,
        GraphicsLimits? limits = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        _limits = limits ?? GraphicsLimits.Default;
        _cancellationToken = cancellationToken;
        _surface = new TargetSurface(target, origin);
        _state = new State(Matrix3x2D.Identity, new ClipRegion(_surface.Bounds, null, default), 1, PaintBlend.Normal, null);
        _painter = new Painter(target.Width);
    }

    /// <summary>Moves the points that are drawn into the picture, where one unit is one pixel.</summary>
    public Matrix3x2D Matrix
    {
        get => _state.Matrix;
        set => _state = _state with { Matrix = value };
    }

    /// <summary>How much of what is drawn shows, from 0 to 1.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not from 0 to 1.</exception>
    public double Opacity
    {
        get => _state.Opacity;
        set =>
            _state = value is >= 0 and <= 1
                ? _state with
                {
                    Opacity = (float)value,
                }
                : throw new ArgumentOutOfRangeException(nameof(value), value, "The opacity is from 0 to 1.");
    }

    /// <summary>How what is drawn mixes with what lies under it.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is none of the enumeration's.</exception>
    public PaintBlend Blend
    {
        get => _state.Blend;
        set =>
            _state = value is >= PaintBlend.Normal and <= PaintBlend.Luminosity
                ? _state with
                {
                    Blend = value,
                }
                : throw new ArgumentOutOfRangeException(nameof(value), value, "The blend is one of the enumeration's values.");
    }

    /// <summary>A mask every shape, and every group as a whole, is seen through; null for none.</summary>
    public Mask? Mask
    {
        get => _state.Mask;
        set => _state = _state with { Mask = value };
    }

    /// <summary>The pixels of the picture that drawing can still reach.</summary>
    public RectI ClipBounds => _state.Clip.Bounds;

    /// <summary>
    /// Remembers the matrix, the opacity, the blend, the mask and the clip until <see cref="Restore"/> brings them back.
    /// </summary>
    public void Save() => _states.Push(_state);

    /// <summary>Goes back to the last <see cref="Save"/>.</summary>
    /// <exception cref="InvalidOperationException">Nothing was saved since the canvas or the open group began.</exception>
    public void Restore()
    {
        if (_states.Count <= (_groups.TryPeek(out Group? group) ? group.States : 0))
            throw new InvalidOperationException("There is no saved state to go back to.");
        Pop();
    }

    /// <summary>Applies a matrix before the current one.</summary>
    /// <param name="matrix">The matrix.</param>
    public void Transform(Matrix3x2D matrix) => Matrix = Matrix * matrix;

    /// <summary>Keeps all further drawing inside a path as well.</summary>
    /// <param name="path">The path.</param>
    /// <param name="rule">Which points are inside.</param>
    /// <exception cref="LimitExceededException">The path or the clip is past the canvas's limits.</exception>
    public void Clip(GraphicsPath path, FillRule rule = FillRule.NonZero)
    {
        ArgumentNullException.ThrowIfNull(path);
        ClipRegion before = _state.Clip;
        if (before.Bounds.IsEmpty)
            return;
        if (path.IsEmpty)
        {
            SetClip(before.Intersect(default));
            return;
        }

        if (TryGetPixels(path, out RectI pixels))
        {
            SetClip(before.Intersect(pixels));
            return;
        }

        RectI area = RectI.Intersect(before.Bounds, PixelsAround(path.Transform(Matrix).GetControlBounds()));
        if (area.IsEmpty)
        {
            SetClip(before.Intersect(default));
            return;
        }

        long bytes = (long)area.Width * area.Height;
        Reserve(bytes);
        try
        {
            byte[] coverage = new byte[bytes];
            CoverageRasterizer.Draw(path, Matrix, rule, area, _limits, new Clipper(coverage, area, before), _cancellationToken);
            SetClip(new ClipRegion(area, coverage, area));
        }
        catch
        {
            _layerBytes -= bytes;
            throw;
        }
    }

    /// <summary>Paints the inside of a path.</summary>
    /// <param name="path">The path.</param>
    /// <param name="paint">The colours.</param>
    /// <param name="rule">Which points are inside.</param>
    /// <exception cref="LimitExceededException">The path or the paint is past the canvas's limits.</exception>
    public void Fill(GraphicsPath path, Paint paint, FillRule rule = FillRule.NonZero)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(paint);
        Draw(path, Matrix, paint, rule);
    }

    // The coverage of a path for Cover; null for one that is larger than a few glyphs.
    internal PathCoverage? GetCoverage(GraphicsPath path, in Matrix3x2D matrix)
    {
        const int Longest = 256;
        RectI area = PixelsAround(path.Transform(matrix).GetControlBounds());
        if (area.Width > Longest || area.Height > Longest)
            return null;
        var coverage = new PathCoverage(area);
        CoverageRasterizer.Draw(path, matrix, FillRule.NonZero, area, _limits, coverage, _cancellationToken);
        return coverage;
    }

    // Paints what a path covers, moved by whole pixels. The canvas's matrix does not apply.
    internal void Cover(PathCoverage coverage, int right, int down, SolidPaint paint)
    {
        _painter.Begin(_surface, _state, paint, Matrix3x2D.Identity, _cancellationToken);
        coverage.Send(right, down, _state.Clip.Bounds, _painter);
    }

    // Whether drawing something part by part gives what drawing it as one object does.
    internal bool IsPlain => _state is { Opacity: 1, Blend: PaintBlend.Normal, Mask: null } && !_surface.KeepsShape;

    // Paints all the clip leaves.
    internal void FillClip(Paint paint)
    {
        RectI bounds = _state.Clip.Bounds;
        var area = new RectD(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        Draw(GraphicsPath.Rectangle(area), Matrix3x2D.Identity, paint, FillRule.NonZero);
    }

    // Whether a pixel is painted either wholly or not at all.
    internal bool IsAliased
    {
        get => _painter.IsAliased;
        set => _painter.IsAliased = value;
    }

    // Ends an isolated group and makes a mask of weighted sums of its colours' parts.
    internal Mask EndWeightedMask(Vector4 weights)
    {
        GroupSurface layer = Leave();
        return new Mask(layer.Bounds, layer.Colors, weights);
    }

    // Clips to the pixels a box touches; the box is in pixels.
    internal void ClipToPixels(in Box box)
    {
        const double Far = 1 << 29;
        int left = (int)Math.Floor(Math.Clamp(box.Left, -Far, Far)),
            top = (int)Math.Floor(Math.Clamp(box.Top, -Far, Far)),
            right = (int)Math.Ceiling(Math.Clamp(box.Right, -Far, Far)),
            bottom = (int)Math.Ceiling(Math.Clamp(box.Bottom, -Far, Far));
        SetClip(_state.Clip.Intersect(right > left && bottom > top ? new RectI(left, top, right - left, bottom - top) : default));
    }

    internal CanvasMark Mark() => new(_states.Count, _groups.Count);

    // Drops the groups and states begun since the mark, for a drawing that failed in the middle.
    internal void GoBackTo(CanvasMark mark)
    {
        while (_groups.Count > mark.Groups)
            Leave();
        while (_states.Count > mark.States)
            Pop();
    }

    // Ends a group that was begun directly in another isolated one, and puts it on that one.
    internal void EndGroup(PorterDuff operation)
    {
        GroupSurface layer = Leave();
        ((GroupSurface)_surface).Combine(layer, operation, _cancellationToken);
    }

    // Fills a path that another matrix places first; the paint stays in the canvas's coordinates.
    internal void Fill(GraphicsPath path, Matrix3x2D place, Paint paint) => Draw(path, Matrix * place, paint, FillRule.NonZero);

    /// <summary>Draws a pen along a path.</summary>
    /// <param name="path">The path.</param>
    /// <param name="stroke">The pen.</param>
    /// <param name="paint">The colours.</param>
    /// <exception cref="LimitExceededException">The path, its outline or the paint is past the canvas's limits.</exception>
    public void Stroke(GraphicsPath path, Stroke stroke, Paint paint)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(stroke);
        ArgumentNullException.ThrowIfNull(paint);
        FillOutline(GetOutline(path, stroke), paint);
    }

    // What Stroke would fill, for a caller that counts its points first: dashes can make millions of a single line.
    internal GraphicsPath GetOutline(GraphicsPath path, Stroke stroke, long maxPoints = long.MaxValue)
    {
        RectI bounds = _state.Clip.Bounds;
        if (bounds.IsEmpty)
            return GraphicsPath.Empty;
        GraphicsLimits limits =
            maxPoints < _limits.MaxPathPoints ? _limits with { MaxPathPoints = (int)Math.Max(1, maxPoints) } : _limits;
        return stroke.GetOutline(path, Matrix, limits, new RectD(bounds.X, bounds.Y, bounds.Width, bounds.Height));
    }

    internal void FillOutline(GraphicsPath outline, Paint paint) => Draw(outline, Matrix3x2D.Identity, paint, FillRule.NonZero);

    /// <summary>Draws a picture into a rectangle.</summary>
    /// <param name="image">The picture. Its colour profile is not applied and its orientation is left alone.</param>
    /// <param name="place">Where its edges lie.</param>
    /// <param name="sampling">How it is read between its pixels.</param>
    /// <exception cref="NotSupportedException">The picture's format cannot be read.</exception>
    public void DrawImage(PixelBuffer image, RectD place, ImageSampling sampling = ImageSampling.Linear)
    {
        ArgumentNullException.ThrowIfNull(image);
        var paint = new ImagePaint(image, TileMode.Clamp, TileMode.Clamp, sampling);
        var matrix = new Matrix3x2D(place.Width / image.Width, 0, 0, place.Height / image.Height, place.X, place.Y);
        Fill(GraphicsPath.Rectangle(place), paint.WithMatrix(matrix));
    }

    /// <summary>
    /// Starts a group: what is drawn until <see cref="EndGroup()"/> is put on the canvas as one object, with the opacity, blend,
    /// mask and clip of now. Inside the group they start afresh, and the matrix stays.
    /// </summary>
    /// <param name="isolated">
    /// Whether the group's objects mix with each other alone. Otherwise they mix with what lies under the group too, which
    /// matters only when one has another blend than <see cref="PaintBlend.Normal"/>.
    /// </param>
    /// <param name="knockout">Whether each object replaces the group's earlier ones instead of covering them.</param>
    /// <exception cref="LimitExceededException">The open groups take more memory than the canvas's limits allow.</exception>
    public void BeginGroup(bool isolated = true, bool knockout = false)
    {
        RectI bounds = _state.Clip.Bounds;
        long bytes = GroupSurface.BytesOf(bounds, isolated);
        Reserve(bytes);
        GroupSurface surface;
        try
        {
            surface = new GroupSurface(bounds, _surface, isolated, knockout, _surface.KeepsShape);
        }
        catch
        {
            _layerBytes -= bytes;
            throw;
        }

        _states.Push(_state);
        _groups.Push(new Group(_surface, surface, bytes, _states.Count));
        _surface = surface;
        _state = new State(Matrix, new ClipRegion(bounds, null, default), 1, PaintBlend.Normal, null);
    }

    /// <summary>Ends the last group and puts it on the canvas, and goes back to the state it began with.</summary>
    /// <exception cref="InvalidOperationException">No group is open.</exception>
    public void EndGroup()
    {
        GroupSurface layer = Leave();
        _cancellationToken.ThrowIfCancellationRequested();
        RectI bounds = layer.Drawn;
        for (int y = bounds.Y; y < bounds.Bottom; y++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            Span<Vector4> colors = _painter.Colors.AsSpan(0, bounds.Width);
            Span<float> shape = _painter.Shape.AsSpan(0, bounds.Width);
            layer.Finish(bounds.X, y, colors, shape);
            Span<float> shares = _painter.Shares.AsSpan(0, bounds.Width);
            shares.Fill(1);
            _state.Clip.Apply(bounds.X, y, shares);
            for (int i = 0; i < shares.Length; i++)
                shape[i] *= shares[i];
            _state.Mask?.Apply(bounds.X, y, shares);
            for (int i = 0; i < shares.Length; i++)
                colors[i] *= shares[i] * _state.Opacity;
            _surface.Composite(bounds.X, y, colors, shape, _state.Blend);
        }
    }

    /// <summary>
    /// Ends the last group and makes a mask of it instead of putting it on the canvas, and goes back to the state it began
    /// with.
    /// </summary>
    /// <param name="kind">What of the group's picture the mask is made from.</param>
    /// <param name="backdrop">
    /// The opaque colour under the group for a <see cref="MaskKind.Luminosity"/> mask; null for black.
    /// </param>
    /// <param name="transfer">What each of the 256 values of the mask becomes; empty to leave them.</param>
    /// <returns>The mask. Outside the clip the group began with it has the value of an empty group.</returns>
    /// <exception cref="ArgumentException"><paramref name="transfer"/> has neither 0 nor 256 values.</exception>
    /// <exception cref="InvalidOperationException">No group is open, or it is not isolated.</exception>
    public Mask EndMask(MaskKind kind, ColorRgba? backdrop = null, ReadOnlySpan<byte> transfer = default)
    {
        if (kind is < MaskKind.Alpha or > MaskKind.Luminosity)
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "The kind is one of the enumeration's values.");
        if (transfer.Length is not (0 or 256))
            throw new ArgumentException("A transfer table has 256 values.", nameof(transfer));
        if (_groups.TryPeek(out Group? group) && !group.Surface.IsIsolated)
            throw new InvalidOperationException("A mask is made from an isolated group.");
        GroupSurface layer = Leave();
        Vector4 under = Paint.FromBytes(backdrop ?? new ColorRgba(0, 0, 0, 255)) with { W = 1 };
        return new Mask(layer.Bounds, layer.Colors, kind, under, transfer);
    }

    private GroupSurface Leave()
    {
        if (!_groups.TryPop(out Group? group))
            throw new InvalidOperationException("There is no open group.");
        while (_states.Count >= group.States)
            Pop();
        _surface = group.Parent;
        _layerBytes -= group.Bytes;
        return group.Surface;
    }

    private void Pop()
    {
        ClipRegion clip = _state.Clip;
        _state = _states.Pop();
        if (clip.Coverage != _state.Clip.Coverage)
            _layerBytes -= clip.Bytes;
    }

    private void SetClip(ClipRegion clip)
    {
        ClipRegion before = _state.Clip;
        bool saved = _states.TryPeek(out State? state) && state.Clip.Coverage == before.Coverage;
        if (!saved && clip.Coverage != before.Coverage)
            _layerBytes -= before.Bytes;
        _state = _state with { Clip = clip };
    }

    private void Reserve(long bytes)
    {
        if (bytes > _limits.MaxLayerBytes - _layerBytes)
        {
            throw new LimitExceededException(
                $"The groups and clips need {_layerBytes + bytes} bytes; the limit is {_limits.MaxLayerBytes}."
            );
        }

        _layerBytes += bytes;
    }

    private void Draw(GraphicsPath path, in Matrix3x2D matrix, Paint paint, FillRule rule)
    {
        if (_state.Clip.Bounds.IsEmpty || path.IsEmpty || !Matrices.TryInvert(Matrix, out Matrix3x2D toPaint))
            return;
        long work = paint.CountWork(toPaint, _state.Clip.Bounds);
        if (work > _limits.MaxMeshPixels)
        {
            throw new LimitExceededException(
                $"The triangles of the mesh cover {work} pixels; the limit is {_limits.MaxMeshPixels}."
            );
        }

        _painter.Begin(_surface, _state, paint, toPaint, _cancellationToken);
        CoverageRasterizer.Draw(path, matrix, rule, _state.Clip.Bounds, _limits, _painter, _cancellationToken);
    }

    // Whether a path is a rectangle whose edges lie between pixels, as the rasterizer sees them.
    private bool TryGetPixels(GraphicsPath path, out RectI pixels)
    {
        pixels = default;
        ReadOnlySpan<PathVerb> verbs = path.Verbs;
        int lines = verbs[^1] == PathVerb.Close ? verbs.Length - 2 : verbs.Length - 1;
        if (lines is not (3 or 4) || path.Points.Length != lines + 1 || verbs[1..(lines + 1)].ContainsAnyExcept(PathVerb.Line))
            return false;
        Span<PointI> p = stackalloc PointI[5];
        for (int i = 0; i <= lines; i++)
        {
            PointD at = Matrix.Transform(path.Points[i]);
            double x = Math.Round(at.X),
                y = Math.Round(at.Y);
            const double Seen = 1.0 / (2 * EdgeList.OnePixel);
            if (!(Math.Abs(at.X - x) < Seen && Math.Abs(at.Y - y) < Seen && Math.Abs(x) < 1 << 29 && Math.Abs(y) < 1 << 29))
                return false;
            p[i] = new PointI((int)x, (int)y);
        }

        bool across = p[0].Y == p[1].Y && p[1].X == p[2].X && p[2].Y == p[3].Y && p[3].X == p[0].X,
            down = p[0].X == p[1].X && p[1].Y == p[2].Y && p[2].X == p[3].X && p[3].Y == p[0].Y;
        if (!(across || down) || (lines == 4 && p[4] != p[0]))
            return false;
        int left = Math.Min(p[0].X, p[2].X),
            top = Math.Min(p[0].Y, p[2].Y);
        pixels = new RectI(left, top, Math.Abs(p[2].X - p[0].X), Math.Abs(p[2].Y - p[0].Y));
        return true;
    }

    private static RectI PixelsAround(RectD bounds)
    {
        const double Far = 1 << 29;
        int left = (int)Math.Clamp(Math.Floor(bounds.X) - 1, -Far, Far),
            top = (int)Math.Clamp(Math.Floor(bounds.Y) - 1, -Far, Far),
            right = (int)Math.Clamp(Math.Ceiling(bounds.X + bounds.Width) + 1, -Far, Far),
            bottom = (int)Math.Clamp(Math.Ceiling(bounds.Y + bounds.Height) + 1, -Far, Far);
        return new RectI(left, top, right - left, bottom - top);
    }

    internal readonly record struct CanvasMark(int States, int Groups);

    private sealed record State(Matrix3x2D Matrix, ClipRegion Clip, float Opacity, PaintBlend Blend, Mask? Mask);

    private sealed record Group(Surface Parent, GroupSurface Surface, long Bytes, int States);

    // Writes the coverage of a new clip, multiplied by that of the one before it.
    private sealed class Clipper(byte[] coverage, RectI area, ClipRegion before) : ICoverageSink
    {
        public void Row(int x, int y, ReadOnlySpan<byte> values)
        {
            Span<byte> row = coverage.AsSpan(((y - area.Y) * area.Width) + x - area.X, values.Length);
            values.CopyTo(row);
            if (before.Coverage is null)
                return;
            ReadOnlySpan<byte> old = before.Row(x, y, values.Length);
            for (int i = 0; i < row.Length; i++)
                row[i] = (byte)(((row[i] * old[i]) + 127) / 255);
        }
    }

    // Paints the pixels a path covers.
    private sealed class Painter(int width) : ICoverageSink
    {
        // A shorter run is as fast to mix as to fill.
        private const int ShortestFill = 8;

        private Surface _surface = null!;
        private State _state = null!;
        private Paint _paint = null!;
        private Matrix3x2D _toPaint;
        private CancellationToken _cancellationToken;
        private Vector4? _opaque;
        private bool _copies;
        private byte[]? _whole;

        internal Vector4[] Colors { get; } = new Vector4[width];

        internal float[] Shape { get; } = new float[width];

        internal float[] Shares { get; } = new float[width];

        internal bool IsAliased { get; set; }

        internal void Begin(Surface surface, State state, Paint paint, in Matrix3x2D toPaint, CancellationToken cancellationToken)
        {
            (_surface, _state, _paint, _toPaint) = (surface, state, paint, toPaint);
            _cancellationToken = cancellationToken;
            bool plain = state is { Opacity: 1, Blend: PaintBlend.Normal, Mask: null, Clip.Coverage: null };
            _opaque = plain && paint is SolidPaint { Color.W: 1 } solid ? solid.Color : null;
            _copies = plain && paint.HasPixels;
        }

        public void Row(int x, int y, ReadOnlySpan<byte> coverage)
        {
            if (IsAliased)
            {
                _whole ??= new byte[Colors.Length];
                for (int i = 0; i < coverage.Length; i++)
                    _whole[i] = coverage[i] < 128 ? (byte)0 : (byte)255;
                coverage = _whole.AsSpan(0, coverage.Length);
            }

            int at = 0;
            while (at < coverage.Length)
            {
                int hidden = coverage[at..].IndexOfAnyExcept((byte)0);
                if (hidden < 0)
                    return;
                at += hidden;
                int full =
                    _opaque is null && !_copies ? 0 : Length(coverage[at..].IndexOfAnyExcept((byte)255), coverage.Length - at);
                if (full >= ShortestFill && TryReplace(x + at, y, full))
                {
                    at += full;
                    continue;
                }

                int count = Length(coverage[at..].IndexOf((byte)0), coverage.Length - at);
                if (_opaque is not null && coverage.Slice(at, count).IndexOf(Full) is var next and > 0)
                    count = next;
                Mix(x + at, y, coverage.Slice(at, count));
                at += count;
            }
        }

        private bool TryReplace(int x, int y, int count) =>
            _opaque is { } color ? _surface.TryFill(x, y, count, color) : _surface.TryCopy(x, y, _paint.GetPixels(x, y, count));

        private static ReadOnlySpan<byte> Full => [255, 255, 255, 255, 255, 255, 255, 255];

        private static int Length(int found, int all) => found < 0 ? all : found;

        private void Mix(int x, int y, ReadOnlySpan<byte> coverage)
        {
            if (_opaque is { } ink && _surface.TryCover(x, y, coverage, ink))
                return;
            Span<Vector4> colors = Colors.AsSpan(0, coverage.Length);
            Span<float> shape = Shape.AsSpan(0, coverage.Length);
            _paint.Fill(_toPaint, x, y, colors, _cancellationToken);
            if (
                _state is { Opacity: 1, Mask: null, Clip.Coverage: null }
                && !_surface.KeepsShape
                && !coverage.ContainsAnyExcept((byte)255)
            )
            {
                _surface.Composite(x, y, colors, default, _state.Blend);
                return;
            }

            for (int i = 0; i < shape.Length; i++)
                shape[i] = coverage[i] / 255f;
            _state.Clip.Apply(x, y, shape);
            Span<float> shares = shape;
            if (_state.Mask is { } mask)
            {
                shares = Shares.AsSpan(0, coverage.Length);
                shape.CopyTo(shares);
                mask.Apply(x, y, shares);
            }

            for (int i = 0; i < colors.Length; i++)
                colors[i] *= shares[i] * _state.Opacity;
            _surface.Composite(x, y, colors, shape, _state.Blend);
        }
    }
}
