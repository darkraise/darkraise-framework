// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/resvg/src/render.rs
// Version: resvg 0.45.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Graphics.Svg.Filters;
using Darkraise.Graphics.Svg.Scene;
using Darkraise.Graphics.Svg.Syntax;
using Darkraise.Graphics.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;

namespace Darkraise.Graphics.Svg.Rendering;

/// <summary>Draws a scene on a canvas.</summary>
internal sealed class SvgRenderer(SvgWork work, int width, int height)
{
    // A tile of a pattern is drawn no finer than this; its picture is resized when it is painted.
    private const double MaxTilePixels = 1 << 22;
    private const int MaxTiles = 8;
    private const long PointCost = 16;

    private static readonly Vector4 AlphaWeights = new(0, 0, 0, 1);
    private static readonly Vector4 LuminosityWeights = new(0.2126f, 0.7152f, 0.0722f, 0);

    private static readonly SolidPaint Black = new(SvgColors.Black);

    private readonly Dictionary<(SvgPattern Pattern, double X, double Y), Paint> _tiles = new(TileComparer.Instance);

    private long _tilePixels;

    internal void Draw(SvgGroup scene, Matrix3x2D place, PixelBuffer target)
    {
        target.GetPlane(0).Span.Clear();
        var canvas = new Canvas(target, default, work.Limits.Graphics, work.CancellationToken);
        DrawGroup(scene, place, canvas);
    }

    private void DrawChildren(SvgGroup group, in Matrix3x2D matrix, Canvas canvas)
    {
        foreach (SvgItem child in group.Children)
        {
            work.Charge(64);
            switch (child)
            {
                case SvgGroup inner:
                    DrawGroup(inner, matrix, canvas);
                    break;
                case SvgShape { IsVisible: true } shape:
                    DrawShape(shape, matrix, canvas);
                    break;
                case SvgPicture { IsVisible: true } picture:
                    DrawPicture(picture, matrix, canvas);
                    break;
                case SvgGlyph { IsVisible: true } glyph:
                    Paint foreground =
                        glyph.Fill is { Paint: SvgSolid } fill && GetPaint(fill.Paint, fill.Opacity, matrix) is { } color
                            ? color
                            : Black;
                    DrawGlyph(glyph, foreground, matrix, canvas);
                    break;
            }
        }
    }

    private void DrawGroup(SvgGroup group, in Matrix3x2D outer, Canvas canvas)
    {
        SvgWork.CheckStack();
        Matrix3x2D matrix = outer * group.Transform;
        if (!group.NeedsLayer)
        {
            DrawChildren(group, matrix, canvas);
            return;
        }

        canvas.Save();
        canvas.ClipToPixels(Box.Of(group.LayerBounds, matrix));
        if (!canvas.ClipBounds.IsEmpty)
        {
            ChargeLayer(canvas);
            canvas.Mask = GetMask(group, matrix, canvas);
            canvas.Opacity = group.Opacity;
            canvas.Blend = group.Blend;
            if (group.Filters.Count > 0)
            {
                DrawFiltered(group, matrix, canvas);
            }
            else
            {
                canvas.BeginGroup();
                DrawChildren(group, matrix, canvas);
                canvas.EndGroup();
            }
        }

        canvas.Restore();
    }

    // Draws a group through its filters, which know no other directions than those of the pixels. The picture of a turned
    // group is made upright, and turned then.
    private void DrawFiltered(SvgGroup group, in Matrix3x2D matrix, Canvas canvas)
    {
        const double Slightest = 1e-9;
        bool isUpright =
            matrix is { M11: > 0, M22: > 0 }
            && Math.Abs(matrix.M12) + Math.Abs(matrix.M21) <= Slightest * (matrix.M11 + matrix.M22);
        if (isUpright)
        {
            FilterImage image = GetFiltered(group, matrix, canvas.ClipBounds);
            canvas.Fill(GraphicsPath.Rectangle(ToRect(image.Area)), new FilteredPaint(image, isTurned: false));
            return;
        }

        (double x, double y) = SvgTransforms.GetScale(matrix);
        if (!(x > 0 && y > 0))
            return;
        Matrix3x2D turn = matrix * Matrix3x2D.Scale(1 / x, 1 / y);
        if (!Matrices.TryInvert(turn, out Matrix3x2D back))
            return;
        FilterImage upright = GetFiltered(
            group,
            Matrix3x2D.Scale(x, y),
            FilterRunner.ToPixels(ToRect(canvas.ClipBounds), back).Grow(1)
        );
        canvas.Matrix = turn;
        canvas.Fill(GraphicsPath.Rectangle(ToRect(upright.Area.Grow(1))), new FilteredPaint(upright, isTurned: true));
        canvas.Matrix = Matrix3x2D.Identity;
    }

    // The picture of a group after its filters.
    private FilterImage GetFiltered(SvgGroup group, in Matrix3x2D matrix, RectI clip)
    {
        Matrix3x2D place = matrix;
        var runner = new FilterRunner(matrix, work, (picture, area) => DrawApart(picture, place, area));
        RectI region = FilterRunner.ToPixels(group.LayerBounds, matrix);
        int? reach = 0;
        foreach (SvgFilter filter in group.Filters)
            reach += runner.GetReach(filter);
        // Filters that look at pixels far away see as much around the picture as resvg shows them.
        RectI seen = reach is { } pixels ? clip.Grow(pixels) : new RectI(-2 * width, -2 * height, 5 * width, 5 * height);
        region = FilterRunner.Intersect(region, seen);
        if (region.IsEmpty)
            return new FilterImage(default, [], default, false);
        var image = new FilterImage(region, DrawApart(group, matrix, region), region, false);
        foreach (SvgFilter filter in group.Filters)
            image = runner.Apply(filter, image);
        return image;
    }

    // Draws what is in a group into pixels of its own.
    private FilterPixel[] DrawApart(SvgGroup group, in Matrix3x2D matrix, RectI area)
    {
        long count = (long)area.Width * area.Height;
        work.FilterPixels += count;
        work.Charge(count);
        var pixels = new FilterPixel[count];
        using PixelBuffer target = PixelBuffer.Wrap(
            new FilterMemory(pixels).Memory,
            area.Width,
            area.Height,
            SvgDocument.PixelFormat,
            area.Width * 4
        );
        DrawChildren(group, matrix, new Canvas(target, new PointI(area.X, area.Y), work.Limits.Graphics, work.CancellationToken));
        work.FilterPixels -= count;
        return pixels;
    }

    private static RectD ToRect(RectI area) => new(area.X, area.Y, area.Width, area.Height);

    private void ChargeLayer(Canvas canvas) => work.Charge(4L * canvas.ClipBounds.Width * canvas.ClipBounds.Height);

    // What a group's clips and masks leave of it together, inside the canvas's clip; null for all.
    private Mask? GetMask(SvgGroup group, Matrix3x2D matrix, Canvas canvas)
    {
        Mask? mask = null;
        for (SvgClip? clip = group.Clip; clip is not null; clip = clip.Clip)
        {
            SvgClip shapes = clip;
            mask = AddMask(canvas, mask, AlphaWeights, () => DrawClip(shapes.Root, matrix * shapes.Transform, canvas));
        }

        for (SvgMask? picture = group.Mask; picture is not null; picture = picture.Mask)
        {
            SvgMask shown = picture;
            Vector4 weights = shown.Kind == MaskKind.Alpha ? AlphaWeights : LuminosityWeights;
            mask = AddMask(
                canvas,
                mask,
                weights,
                () =>
                {
                    canvas.Matrix = matrix;
                    canvas.Clip(GraphicsPath.Rectangle(shown.Area));
                    canvas.Matrix = Matrix3x2D.Identity;
                    DrawGroup(shown.Root, matrix, canvas);
                }
            );
        }

        return mask;
    }

    private Mask AddMask(Canvas canvas, Mask? before, Vector4 weights, Action draw)
    {
        ChargeLayer(canvas);
        canvas.BeginGroup();
        // What is drawn through one mask makes a mask that holds both.
        canvas.Mask = before;
        canvas.BeginGroup();
        canvas.Matrix = Matrix3x2D.Identity;
        draw();
        canvas.EndGroup();
        return canvas.EndWeightedMask(weights);
    }

    // The shapes of a clip in black.
    private void DrawClip(SvgGroup group, in Matrix3x2D matrix, Canvas canvas)
    {
        SvgWork.CheckStack();
        foreach (SvgItem child in group.Children)
        {
            work.Charge(64);
            if (child is SvgShape { IsVisible: true, Fill: { } fill } shape)
            {
                canvas.Matrix = matrix;
                canvas.IsAliased = shape.IsAliased;
                canvas.Fill(shape.Path, Black, fill.Rule);
                canvas.IsAliased = false;
                canvas.Matrix = Matrix3x2D.Identity;
            }
            else if (child is SvgGlyph { IsVisible: true } glyph)
            {
                DrawGlyph(glyph, Black, matrix, canvas);
            }
            else if (child is SvgGroup inner)
            {
                Matrix3x2D place = matrix * inner.Transform;
                if (inner.Clip is null)
                {
                    DrawClip(inner, place, canvas);
                    continue;
                }

                canvas.Save();
                canvas.Mask = GetMask(inner, place, canvas);
                ChargeLayer(canvas);
                canvas.BeginGroup();
                DrawClip(inner, place, canvas);
                canvas.EndGroup();
                canvas.Restore();
            }
        }
    }

    private void DrawGlyph(SvgGlyph glyph, Paint foreground, in Matrix3x2D matrix, Canvas canvas)
    {
        ChargeSeen(glyph.PaintedBounds, matrix, canvas);
        canvas.Matrix = matrix;
        try
        {
            glyph.Painter.Draw(canvas, [new PlacedGlyph(glyph.Id, default)], 1, foreground, work.CancellationToken);
        }
        catch (MalformedFileException)
        {
            // The font's other glyphs may still be sound, and this one has left no mark.
        }

        canvas.Matrix = Matrix3x2D.Identity;
    }

    private void DrawShape(SvgShape shape, in Matrix3x2D matrix, Canvas canvas)
    {
        canvas.IsAliased = shape.IsAliased;
        if (shape.IsStrokeFirst)
        {
            DrawStroke(shape, matrix, canvas);
            DrawFill(shape, matrix, canvas);
        }
        else
        {
            DrawFill(shape, matrix, canvas);
            DrawStroke(shape, matrix, canvas);
        }

        canvas.IsAliased = false;
        canvas.Matrix = Matrix3x2D.Identity;
    }

    private void DrawFill(SvgShape shape, in Matrix3x2D matrix, Canvas canvas)
    {
        if (shape.Fill is not { } fill || shape.Path.GetControlBounds() is not { Width: > 0, Height: > 0 })
            return;
        if (GetPaint(fill.Paint, fill.Opacity, matrix) is not { } paint)
            return;
        ChargePainted(shape, matrix, canvas);
        canvas.Matrix = matrix;
        canvas.Fill(shape.Path, paint, fill.Rule);
    }

    private void DrawStroke(SvgShape shape, in Matrix3x2D matrix, Canvas canvas)
    {
        if (shape.Stroke is not { } stroke || GetPaint(stroke.Paint, stroke.Opacity, matrix) is not { } paint)
            return;
        ChargePainted(shape, matrix, canvas);
        canvas.Matrix = matrix;
        GraphicsPath outline = canvas.GetOutline(shape.Path, stroke.Pen);
        // Dashes can make millions of points of a single line.
        work.Charge(outline.Points.Length * PointCost);
        canvas.FillOutline(outline, paint);
    }

    private void ChargePainted(SvgShape shape, in Matrix3x2D matrix, Canvas canvas)
    {
        ChargeSeen(shape.PaintedBounds, matrix, canvas);
        work.Charge(shape.Path.Points.Length * PointCost);
    }

    private void ChargeSeen(Box bounds, in Matrix3x2D matrix, Canvas canvas)
    {
        RectI clip = canvas.ClipBounds;
        Box seen = bounds.Transform(matrix).Intersect(new Box(clip.X, clip.Y, clip.Right, clip.Bottom));
        work.Charge(seen.IsNothing() ? 0 : (long)((seen.Right - seen.Left + 1) * (seen.Bottom - seen.Top + 1)));
    }

    private void DrawPicture(SvgPicture picture, in Matrix3x2D matrix, Canvas canvas)
    {
        ChargeLayer(canvas);
        if (picture.Document is { } document)
        {
            canvas.BeginGroup();
            DrawGroup(document, matrix, canvas);
            canvas.EndGroup();
        }
        else if (picture.Pixels is { } pixels)
        {
            canvas.Matrix = matrix;
            canvas.DrawImage(pixels, new RectD(0, 0, pixels.Width, pixels.Height), picture.Sampling);
            canvas.Matrix = Matrix3x2D.Identity;
        }
    }

    private Paint? GetPaint(SvgPaint paint, double opacity, in Matrix3x2D matrix)
    {
        switch (paint)
        {
            case SvgSolid solid:
                return new SolidPaint(solid.Color with { A = (byte)((Math.Clamp(opacity, 0, 1) * 255) + 0.5) });
            case SvgGradient gradient:
                if (!Matrices.TryInvert(gradient.Transform, out _))
                    return null;
                work.Charge(gradient.Stops.Length * 16L);
                IEnumerable<GradientStop> stops =
                    opacity == 1
                        ? gradient.Stops
                        : gradient.Stops.Select(stop =>
                            stop with
                            {
                                Color = stop.Color with { W = stop.Color.W * (float)opacity },
                            }
                        );
                Paint colors = gradient.Radius is { } radius
                    ? new RadialGradientPaint(gradient.Start, 0, gradient.End, radius, stops, gradient.Spread)
                    : new LinearGradientPaint(gradient.Start, gradient.End, stops, gradient.Spread);
                return colors.WithMatrix(gradient.Transform);
            case SvgPattern pattern:
                return GetTiles(pattern, opacity, matrix);
            default:
                return null;
        }
    }

    // Draws one tile in the size it is seen in, and repeats its picture.
    private Paint? GetTiles(SvgPattern pattern, double opacity, in Matrix3x2D matrix)
    {
        (double x, double y) = SvgTransforms.GetScale(matrix * pattern.Transform);
        double pixels = pattern.Area.Width * x * pattern.Area.Height * y;
        if (!double.IsFinite(pixels))
            return null;
        double most = Math.Min(MaxTilePixels, work.Limits.MaxFilterPixels);
        if (pixels > most)
        {
            double less = Math.Sqrt(most / pixels);
            (x, y) = (x * less, y * less);
        }

        double wide = Math.Round(pattern.Area.Width * x, MidpointRounding.AwayFromZero),
            high = Math.Round(pattern.Area.Height * y, MidpointRounding.AwayFromZero);
        if (!(wide >= 1 && high >= 1 && wide <= SvgRasterRequest.MaxSide && high <= SvgRasterRequest.MaxSide))
            return null;
        if (!_tiles.TryGetValue((pattern, x, y), out Paint? tiles))
        {
            var size = (long)(wide * high);
            work.Charge(size * 4);
            work.FilterPixels += size;
            using PixelBuffer tile = PixelBuffer.Allocate((int)wide, (int)high, SvgDocument.PixelFormat);
            tile.GetPlane(0).Span.Clear();
            var canvas = new Canvas(tile, default, work.Limits.Graphics, work.CancellationToken);
            DrawGroup(pattern.Root, Matrix3x2D.Scale(x, y), canvas);
            tiles = new ImagePaint(tile, TileMode.Repeat, TileMode.Repeat);
            if (_tiles.Count == MaxTiles)
            {
                _tiles.Clear();
                work.FilterPixels -= _tilePixels;
                _tilePixels = 0;
            }

            _tilePixels += size;
            _tiles[(pattern, x, y)] = tiles;
        }

        Matrix3x2D place =
            pattern.Transform * Matrix3x2D.Translation(pattern.Area.X, pattern.Area.Y) * Matrix3x2D.Scale(1 / x, 1 / y);
        Paint paint = opacity == 1 ? tiles : new FadedPaint(tiles, (float)opacity);
        return paint.WithMatrix(place);
    }

    // A filtered picture where it is, or turned.
    private sealed class FilteredPaint(FilterImage image, bool isTurned) : Paint
    {
        public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels)
        {
            if (!isTurned)
            {
                ReadOnlySpan<FilterPixel> row = image.Row(y - image.Area.Y).Slice(x - image.Area.X, pixels.Length);
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i] = row[i].ToVector();
                return;
            }

            for (int i = 0; i < pixels.Length; i++)
            {
                PointD at = toPaint.Transform(new PointD(x + i + 0.5, y + 0.5));
                double left = at.X - image.Area.X - 0.5,
                    top = at.Y - image.Area.Y - 0.5;
                int column = (int)Math.Floor(left),
                    line = (int)Math.Floor(top);
                float right = (float)(left - column),
                    down = (float)(top - line);
                pixels[i] = Vector4.Lerp(
                    Vector4.Lerp(At(column, line), At(column + 1, line), right),
                    Vector4.Lerp(At(column, line + 1), At(column + 1, line + 1), right),
                    down
                );
            }
        }

        private Vector4 At(int column, int row) =>
            (uint)column < (uint)image.Area.Width && (uint)row < (uint)image.Area.Height
                ? image.Pixels[(row * image.Area.Width) + column].ToVector()
                : Vector4.Zero;
    }

    // Lets a canvas write to a filter's pixels.
    private sealed class FilterMemory(FilterPixel[] pixels) : MemoryManager<byte>
    {
        public override Span<byte> GetSpan() => MemoryMarshal.AsBytes(pixels.AsSpan());

        public override MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();

        public override void Unpin() { }

        protected override void Dispose(bool disposing) { }
    }

    // The same colours, showing less.
    private sealed class FadedPaint(Paint paint, float opacity) : Paint
    {
        public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels)
        {
            paint.Fill(toPaint, x, y, pixels);
            foreach (ref Vector4 pixel in pixels)
                pixel *= opacity;
        }
    }

    // A pattern is told from another by which object it is: comparing what two of them hold takes long.
    private sealed class TileComparer : IEqualityComparer<(SvgPattern Pattern, double X, double Y)>
    {
        internal static readonly TileComparer Instance = new();

        public bool Equals((SvgPattern Pattern, double X, double Y) a, (SvgPattern Pattern, double X, double Y) b) =>
            ReferenceEquals(a.Pattern, b.Pattern) && a.X == b.X && a.Y == b.Y;

        public int GetHashCode((SvgPattern Pattern, double X, double Y) key) =>
            HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key.Pattern), key.X, key.Y);
    }
}
