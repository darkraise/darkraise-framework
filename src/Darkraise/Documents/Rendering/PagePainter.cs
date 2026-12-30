using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Web;
using GradientStop = Darkraise.Graphics.GradientStop;

namespace Darkraise.Documents.Rendering;

/// <summary>
/// Draws a part of a page's display list on a <see cref="PageSurface"/>, in CSS pixels. Scroll bars, masks and filters other
/// than opacity are left out: a page has nobody to scroll it, and a PDF file has no blur.
/// </summary>
internal sealed partial class PagePainter
{
    // More copies of a background than this are not told apart.
    private const int MostTiles = 10_000;
    private const float LargestFont = 1024;
    private const char NoSpace = '\u200B';

    /// <summary>How far something may reach over the end of a page and still be on that page alone.</summary>
    internal const float Hair = 2;

    // A blurred shadow of text is made of this many faint copies.
    private const int ShadowCopies = 16;

    private readonly PageSurface _surface;
    private readonly ShapedTextMeasurer _measurer;
    private readonly WebImageStore? _images;
    private readonly CancellationToken _cancellationToken;

    // Shadows and tiles of gradients are rasterized with this many pixels to a CSS pixel.
    private readonly float _scale;

    // What is painted, in the units of the list, and whether a line of text may stick out of it.
    private readonly DisplayRect _part;
    private readonly bool _isPaper;

    // From where the items are now to the list.
    private Matrix3x2 _matrix = Matrix3x2.Identity;

    private PagePainter(
        DisplayRect part,
        bool isPaper,
        PageSurface surface,
        ShapedTextMeasurer measurer,
        WebImageStore? images,
        float scale,
        CancellationToken cancellationToken
    )
    {
        _part = part;
        _isPaper = isPaper;
        _surface = surface;
        _measurer = measurer;
        _images = images;
        _scale = scale;
        _cancellationToken = cancellationToken;
    }

    // What a pop item ends.
    private enum Group : byte
    {
        State,
        Layer,
        Nothing,
    }

    /// <summary>
    /// Draws what shows in a part of the list; that part's top left corner is where the surface's origin is. A line of text is
    /// drawn whole in the part its middle is in, and in no other: a page would cut the tips of its letters, and a PDF file would
    /// have it twice. Only of a whole sheet of paper, <paramref name="isPaper"/>, nothing sticks out.
    /// </summary>
    internal static void Paint(
        IReadOnlyList<DisplayItem> items,
        DisplayRect part,
        bool isPaper,
        PageSurface surface,
        ShapedTextMeasurer measurer,
        WebImageStore? images,
        float scale,
        CancellationToken cancellationToken
    )
    {
        var painter = new PagePainter(part, isPaper, surface, measurer, images, scale, cancellationToken);
        surface.Save();
        surface.Transform(Matrix3x2D.Translation(-part.X, -part.Y));
        if (isPaper)
            surface.Clip(GraphicsPath.Rectangle(ToRect(part)));
        painter.PaintItems(items);
        surface.Restore();
    }

    private void PaintItems(IReadOnlyList<DisplayItem> items)
    {
        var groups = new Stack<(Group Kind, Matrix3x2 Matrix)>();
        for (int i = 0; i < items.Count; i++)
        {
            if ((i & 1023) == 0)
                _cancellationToken.ThrowIfCancellationRequested();
            DisplayItem item = items[i];
            switch (item)
            {
                case PushClipItem clip:
                    if (SkipHidden(clip.Bounds))
                        continue;
                    Open(Group.State);
                    _surface.Clip(BoxOf(clip.Bounds, clip.Radii));
                    break;
                case PushScrollItem scroll:
                    if (SkipHidden(scroll.Viewport))
                        continue;
                    Open(Group.State);
                    _surface.Clip(BoxOf(scroll.Viewport, scroll.Radii));
                    break;
                case PushTextClipItem text:
                    if (SkipHidden(text.Bounds))
                        continue;
                    Open(Group.State);
                    _surface.Clip(ShapeOf(text.Shapes));
                    break;
                case PushTransformItem transform:
                    Open(Group.State);
                    _surface.Transform(MatrixOf(transform.Transform));
                    _matrix = transform.Transform * _matrix;
                    break;
                case PushOpacityItem opacity:
                    OpenLayer(opacity.Opacity, PaintBlend.Normal);
                    break;
                case PushLayerItem layer:
                    OpenLayer(
                        layer.Opacity,
                        layer.Blend <= DisplayBlend.Luminosity ? (PaintBlend)(int)layer.Blend : PaintBlend.Screen
                    );
                    break;
                case PopItem when groups.Count > 0:
                    (Group kind, _matrix) = groups.Pop();
                    if (kind == Group.State)
                        _surface.Restore();
                    else if (kind == Group.Layer)
                        _surface.EndGroup();
                    break;
                default:
                    PaintItem(item);
                    break;
            }

            bool SkipHidden(DisplayRect bounds)
            {
                if (Shows(bounds))
                    return false;
                i = EndOf(items, i);
                return true;
            }

            void Open(Group kind)
            {
                groups.Push((kind, _matrix));
                if (kind == Group.State)
                    _surface.Save();
            }

            void OpenLayer(float opacity, PaintBlend blend)
            {
                bool isPlain = blend == PaintBlend.Normal && !(opacity < 1);
                Open(isPlain ? Group.Nothing : Group.Layer);
                if (!isPlain)
                    _surface.BeginGroup(Math.Clamp(opacity, 0, 1), blend);
            }
        }

        while (groups.TryPop(out (Group Kind, Matrix3x2) left))
            if (left.Kind == Group.State)
                _surface.Restore();
            else if (left.Kind == Group.Layer)
                _surface.EndGroup();
    }

    private static int EndOf(IReadOnlyList<DisplayItem> items, int start)
    {
        int depth = 0;
        for (int i = start; i < items.Count; i++)
            if (items[i] is PopItem)
            {
                if (--depth == 0)
                    return i;
            }
            else if (
                items[i]
                is PushClipItem
                    or PushScrollItem
                    or PushTextClipItem
                    or PushTransformItem
                    or PushOpacityItem
                    or PushLayerItem
            )
                depth++;
        return items.Count - 1;
    }

    private void PaintItem(DisplayItem item)
    {
        switch (item)
        {
            case FillItem fill when !fill.Color.IsTransparent:
                Within(fill.Bounds, () => _surface.Fill(BoxOf(fill.Bounds, fill.Radii), PaintOf(fill.Color)));
                break;
            case BorderItem border:
                Within(border.Bounds, () => PaintBorder(border));
                break;
            case BoxShadowItem shadow when !shadow.Color.IsTransparent:
                Within(ReachOf(shadow), () => PaintShadow(shadow));
                break;
            case GradientItem gradient:
                Within(gradient.Bounds, () => PaintGradient(gradient));
                break;
            case ImageItem image:
                Within(image.Clip, () => PaintImage(image));
                break;
            case FormFieldItem field when !field.Bounds.IsEmpty:
                Within(Grown(field.Bounds, 16), () => PaintField(field));
                break;
            case TextRunItem run when Holds(run.X, run.Baseline - _measurer.GetMetrics(run.Font).Ascent / 3):
                PaintRun(run);
                break;
            case DecorationItem decoration when HoldsMiddle(decoration.Bounds):
                PaintDecoration(decoration);
                break;
            case MarkerItem marker when !marker.Color.IsTransparent && HoldsMiddle(marker.Bounds):
                PaintMarker(marker);
                break;
        }
    }

    // Paints what may go over an end of the page, and cuts it there. What reaches over it by a hair, as the background of an
    // inline element does that is taller than its line, is painted whole on the page that has the rest of it.
    private void Within(DisplayRect bounds, Action paint)
    {
        if (!Shows(bounds))
            return;
        DisplayRect placed = Placed(bounds);
        if (
            _isPaper
            || (placed.Y >= _part.Y - Hair && placed.Bottom <= _part.Bottom + Hair)
            || !Matrix3x2.Invert(_matrix, out Matrix3x2 back)
        )
        {
            paint();
            return;
        }

        var page = new PathBuilder();
        Vector2 corner = Vector2.Transform(new Vector2(_part.X, _part.Y), back);
        page.MoveTo(corner.X, corner.Y);
        foreach (
            Vector2 next in (ReadOnlySpan<Vector2>)
                [new(_part.Right, _part.Y), new(_part.Right, _part.Bottom), new(_part.X, _part.Bottom)]
        )
        {
            corner = Vector2.Transform(next, back);
            page.LineTo(corner.X, corner.Y);
        }

        page.Close();
        _surface.Save();
        _surface.Clip(page.ToPath());
        paint();
        _surface.Restore();
    }

    private DisplayRect Placed(DisplayRect rect)
    {
        if (_matrix.IsIdentity)
            return rect;
        Vector2 a = Vector2.Transform(new Vector2(rect.X, rect.Y), _matrix),
            b = Vector2.Transform(new Vector2(rect.Right, rect.Y), _matrix),
            c = Vector2.Transform(new Vector2(rect.X, rect.Bottom), _matrix),
            d = Vector2.Transform(new Vector2(rect.Right, rect.Bottom), _matrix),
            least = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d)),
            most = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
        return new DisplayRect(least.X, least.Y, most.X - least.X, most.Y - least.Y);
    }

    private bool Shows(DisplayRect rect)
    {
        rect = Placed(rect);
        float hair = _isPaper ? 0 : Math.Min(Hair, rect.Height / 2);
        return rect.X < _part.Right && rect.Right > _part.X && rect.Y + hair < _part.Bottom && rect.Bottom - hair > _part.Y;
    }

    // The end of a page belongs to the next one.
    private bool Holds(float x, float y)
    {
        if (_isPaper)
            return true;
        y = Vector2.Transform(new Vector2(x, y), _matrix).Y;
        return y >= _part.Y && y < _part.Bottom;
    }

    private bool HoldsMiddle(DisplayRect rect) => Holds(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

    private static DisplayRect Grown(DisplayRect rect, float by) =>
        new(rect.X - by, rect.Y - by, rect.Width + 2 * by, rect.Height + 2 * by);

    private static RectD ToRect(DisplayRect rect) => new(rect.X, rect.Y, rect.Width, rect.Height);

    private static Matrix3x2D MatrixOf(Matrix3x2 m) => new(m.M11, m.M21, m.M12, m.M22, m.M31, m.M32);

    private static SolidPaint PaintOf(DisplayColor color) => new(ColorOf(color));

    private static Vector4 ColorOf(DisplayColor color)
    {
        return new Vector4(Valid(color.R), Valid(color.G), Valid(color.B), Valid(color.A));

        static float Valid(float value) => float.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1);
    }

    // Text, its shadows and its lines.

    private static float MostOffset(IReadOnlyList<TextShadow> shadows)
    {
        float most = 0;
        foreach (TextShadow shadow in shadows)
            most = Math.Max(most, Math.Max(Math.Abs(shadow.OffsetX), Math.Abs(shadow.OffsetY)) + 2 * shadow.Blur);
        return most;
    }

    private void PaintRun(TextRunItem run)
    {
        if (run.Text.Length == 0 || run.Advances.Count < run.Text.Length)
            return;
        DrawText(run.Text, run.Font, run.X, run.Baseline, run.Advances, run.Color, run.Shadows);
    }

    private void DrawText(
        string text,
        FontHandle font,
        float x,
        float baseline,
        IReadOnlyList<float> advances,
        DisplayColor color,
        IReadOnlyList<TextShadow> shadows
    )
    {
        if (text.Contains(NoSpace))
        {
            // The list has these for soft hyphens; one that shows is an item of its own. They would be found in a PDF file.
            advances = [.. advances.Where((_, i) => i < text.Length && text[i] != NoSpace)];
            text = string.Concat(text.Split(NoSpace));
        }

        IReadOnlyList<ShapedTextMeasurer.PlacedRun> runs = _measurer.Place(font, text, advances);
        if (runs.Count == 0 || runs[0].Size > LargestFont)
            return;
        if (shadows.Any(shadow => !shadow.Color.IsTransparent))
        {
            var letters = new PathSink(new PathBuilder(), x, baseline);
            _measurer.TryWriteOutline(font, text, advances, letters);
            GraphicsPath path = letters.Path.ToPath();
            CastShadows(shadows, paint => _surface.Fill(path, paint));
        }

        if (color.IsTransparent)
            return;
        SolidPaint own = PaintOf(color);
        foreach (ShapedTextMeasurer.PlacedRun placed in runs)
            _surface.DrawText(text, placed, new PointD(x, baseline), own);
    }

    // The last shadow lies lowest.
    private void CastShadows(IReadOnlyList<TextShadow> shadows, Action<Paint> draw)
    {
        for (int s = shadows.Count - 1; s >= 0; s--)
        {
            TextShadow shadow = shadows[s];
            if (shadow.Color.IsTransparent)
                continue;
            int copies = shadow.Blur > 0.2f ? ShadowCopies : 1;
            float alpha = copies == 1 ? shadow.Color.A : 1 - MathF.Pow(1 - Math.Min(shadow.Color.A, 0.99f), 1f / copies);
            SolidPaint paint = PaintOf(shadow.Color with { A = alpha });
            for (int i = 0; i < copies; i++)
            {
                // Sunflower seeds: even over a disc, denser in the middle as a blur is.
                double angle = i * 2.399963,
                    away = copies == 1 ? 0 : shadow.Blur * ((i + 0.5) / copies);
                _surface.Save();
                _surface.Transform(
                    Matrix3x2D.Translation(shadow.OffsetX + away * Math.Cos(angle), shadow.OffsetY + away * Math.Sin(angle))
                );
                draw(paint);
                _surface.Restore();
            }
        }
    }

    private void PaintDecoration(DecorationItem decoration)
    {
        DisplayRect line = decoration.Bounds;
        List<(float From, float To)> parts = PartsOf(decoration);
        if (parts.Count == 0 || line.IsEmpty)
            return;
        CastShadows(decoration.Shadows, Draw);
        if (!decoration.Color.IsTransparent)
            Draw(PaintOf(decoration.Color));

        void Draw(Paint paint)
        {
            if (decoration.Style is DecorationLineStyle.Solid or DecorationLineStyle.Double)
            {
                foreach ((float from, float to) in parts)
                    DrawLine(line with { X = from, Width = to - from }, decoration.Style, paint);
                return;
            }

            // Dots, dashes and waves go on under the letters.
            float reach = 4 * line.Height + 2;
            var clip = new PathBuilder();
            foreach ((float from, float to) in parts)
                clip.AddRectangle(new RectD(from, line.Y - reach, to - from, line.Height + 2 * reach));
            _surface.Save();
            _surface.Clip(clip.ToPath());
            DrawLine(line, decoration.Style, paint);
            _surface.Restore();
        }
    }

    private void DrawLine(DisplayRect line, DecorationLineStyle style, Paint paint)
    {
        double middle = line.Y + line.Height / 2.0;
        switch (style)
        {
            case DecorationLineStyle.Double:
                _surface.Fill(GraphicsPath.Rectangle(ToRect(line)), paint);
                _surface.Fill(GraphicsPath.Rectangle(ToRect(line with { Y = line.Y + 2 * line.Height })), paint);
                break;
            case DecorationLineStyle.Dotted or DecorationLineStyle.Dashed:
                DashedLine(
                    new PointD(line.X, middle),
                    new PointD(line.Right, middle),
                    line.Height,
                    style == DecorationLineStyle.Dotted,
                    paint
                );
                break;
            case DecorationLineStyle.Wavy:
                double amplitude = Math.Max(1, line.Height),
                    half = Math.Max(2, line.Height * 3);
                var wave = new PathBuilder().MoveTo(line.X, middle);
                double x = line.X;
                for (int i = 0; x < line.Right && i < MostTiles; i++, x += half)
                {
                    double peak = i % 2 == 0 ? middle - amplitude : middle + amplitude;
                    wave.CubicTo(x + half / 3, peak, x + half * 2 / 3, peak, x + half, middle);
                }

                _surface.Stroke(wave.ToPath(), new Stroke(line.Height), paint);
                break;
            default:
                _surface.Fill(GraphicsPath.Rectangle(ToRect(line)), paint);
                break;
        }
    }

    // What is left of a line between the letters that cross it.
    private List<(float From, float To)> PartsOf(DecorationItem decoration)
    {
        DisplayRect line = decoration.Bounds;
        var parts = new List<(float From, float To)>();
        float at = line.X;
        if (decoration.SkippedInk is { Text.Length: > 0 } run && run.Advances.Count >= run.Text.Length)
        {
            var outline = new TextOutline();
            _measurer.TryWriteOutline(run.Font, run.Text, run.Advances, outline);
            (float above, float below) = decoration.Style switch
            {
                DecorationLineStyle.Double => (0, 2 * line.Height),
                DecorationLineStyle.Wavy => (Math.Max(1, line.Height), Math.Max(1, line.Height)),
                _ => (0f, 0f),
            };
            float top = line.Y - run.Baseline;
            foreach ((float from, float to) in outline.Crossings(top - above, top + line.Height + below))
            {
                float end = run.X + from - decoration.InkMargin;
                if (end > at)
                    parts.Add((at, Math.Min(end, line.Right)));
                at = Math.Max(at, run.X + to + decoration.InkMargin);
                if (at >= line.Right)
                    return parts;
            }
        }

        parts.Add((at, line.Right));
        return parts;
    }

    // Letters and lines as one shape.
    private GraphicsPath ShapeOf(IReadOnlyList<DisplayItem> shapes)
    {
        var path = new PathBuilder();
        foreach (DisplayItem shape in shapes)
            if (shape is DecorationItem decoration)
                foreach ((float from, float to) in PartsOf(decoration))
                    path.AddRectangle(new RectD(from, decoration.Bounds.Y, to - from, decoration.Bounds.Height));
            else if (shape is TextRunItem run && run.Advances.Count >= run.Text.Length)
                _measurer.TryWriteOutline(run.Font, run.Text, run.Advances, new PathSink(path, run.X, run.Baseline));
        return path.ToPath();
    }

    private sealed class PathSink(PathBuilder path, float x, float y) : IGlyphOutlineSink
    {
        internal PathBuilder Path => path;

        public void MoveTo(float toX, float toY) => path.MoveTo(x + toX, y + toY);

        public void LineTo(float toX, float toY) => path.LineTo(x + toX, y + toY);

        public void QuadraticTo(float controlX, float controlY, float toX, float toY) =>
            path.QuadraticTo(x + controlX, y + controlY, x + toX, y + toY);

        public void CubicTo(float aX, float aY, float bX, float bY, float toX, float toY) =>
            path.CubicTo(x + aX, y + aY, x + bX, y + bY, x + toX, y + toY);

        public void Close() => path.Close();
    }

    // Pictures and gradients.

    private void PaintImage(ImageItem image)
    {
        if (_images is null)
            return;
        ImageSampling sampling =
            image.Interpolation == ImageInterpolation.NearestNeighbor ? ImageSampling.Nearest : ImageSampling.Linear;
        switch (_images.StateOf(image))
        {
            case WebImageState.Shown when _images.FrameOf(image) is { Width: > 0, Height: > 0 } frame:
                if (image.Destination.IsEmpty)
                    return;
                bool isCut = !image.ClipRadii.IsSquare || !Holds(image.Clip, image.Destination) || image.RepeatX || image.RepeatY;
                if (isCut)
                {
                    _surface.Save();
                    _surface.Clip(BoxOf(image.Clip, image.ClipRadii));
                }

                if ((image.RepeatX || image.RepeatY) && image is { SpacingX: <= 0, SpacingY: <= 0 })
                {
                    DisplayRect tile = image.Destination;
                    DisplayRect area = new(
                        image.RepeatX ? image.Clip.X : tile.X,
                        image.RepeatY ? image.Clip.Y : tile.Y,
                        image.RepeatX ? image.Clip.Width : tile.Width,
                        image.RepeatY ? image.Clip.Height : tile.Height
                    );
                    _surface.Fill(
                        GraphicsPath.Rectangle(ToRect(area)),
                        _surface
                            .PaintOf(frame, isTile: true, sampling)
                            .WithMatrix(
                                new Matrix3x2D(tile.Width / frame.Width, 0, 0, tile.Height / frame.Height, tile.X, tile.Y)
                            )
                    );
                }
                else
                    foreach (
                        DisplayRect place in Tiles(
                            image.Destination,
                            image.Clip,
                            image.RepeatX,
                            image.RepeatY,
                            image.SpacingX,
                            image.SpacingY
                        )
                    )
                        _surface.DrawImage(frame, _images.LocationOf(image), ToRect(place), sampling);
                if (isCut)
                    _surface.Restore();
                break;
            case WebImageState.Broken when !image.IsBackground && image.AltText is { Length: > 0 } alt:
                float[] carets = new float[alt.Length + 1];
                _measurer.MeasureRun(image.AltFont, alt, carets, out _);
                float[] advances = new float[alt.Length];
                for (int i = 0; i < alt.Length; i++)
                    advances[i] = carets[i + 1] - carets[i];
                _surface.Save();
                _surface.Clip(BoxOf(image.Clip, default));
                DrawText(alt, image.AltFont, image.Clip.X, image.AltBaseline, advances, image.AltColor, []);
                _surface.Restore();
                break;
        }
    }

    private static bool Holds(DisplayRect outer, DisplayRect inner) =>
        outer.X <= inner.X + 0.01f
        && outer.Y <= inner.Y + 0.01f
        && outer.Right >= inner.Right - 0.01f
        && outer.Bottom >= inner.Bottom - 0.01f;

    private static IEnumerable<DisplayRect> Tiles(
        DisplayRect tile,
        DisplayRect area,
        bool repeatX,
        bool repeatY,
        float spacingX,
        float spacingY
    )
    {
        if (tile.IsEmpty)
            yield break;
        (float x, int across) = Steps(tile.X, tile.Width + Math.Max(0, spacingX), area.X, area.Right, repeatX);
        (float y, int down) = Steps(tile.Y, tile.Height + Math.Max(0, spacingY), area.Y, area.Bottom, repeatY);
        if ((long)across * down > MostTiles)
            yield break;
        for (int row = 0; row < down; row++)
        for (int column = 0; column < across; column++)
            yield return tile with
            {
                X = x + column * (tile.Width + Math.Max(0, spacingX)),
                Y = y + row * (tile.Height + Math.Max(0, spacingY)),
            };

        static (float Start, int Count) Steps(float start, float step, float from, float to, bool repeats)
        {
            if (!repeats)
                return (start, 1);
            float first = start - MathF.Ceiling((start - from) / step) * step;
            return (first, (int)Math.Clamp(MathF.Ceiling((to - first) / step), 0, MostTiles + 1));
        }
    }

    private void PaintGradient(GradientItem item)
    {
        DisplayGradient gradient = item.Gradient;
        if (gradient.Stops.Count == 0 || item.Tile.IsEmpty)
            return;
        Paint paint = PaintOf(gradient);
        bool isWhole = Holds(item.Tile, item.Bounds) && !item.RepeatX && !item.RepeatY;
        if (isWhole)
        {
            _surface.Fill(BoxOf(item.Bounds, item.Radii), paint.WithMatrix(Matrix3x2D.Translation(item.Tile.X, item.Tile.Y)));
            return;
        }

        _surface.Save();
        _surface.Clip(BoxOf(item.Bounds, item.Radii));
        foreach (DisplayRect tile in Tiles(item.Tile, item.Bounds, item.RepeatX, item.RepeatY, item.SpacingX, item.SpacingY))
            _surface.Fill(GraphicsPath.Rectangle(ToRect(tile)), paint.WithMatrix(Matrix3x2D.Translation(tile.X, tile.Y)));
        _surface.Restore();
    }

    // The gradient in the coordinates of its tile.
    private static Paint PaintOf(DisplayGradient gradient)
    {
        const int MostRounds = 256;
        IReadOnlyList<Darkraise.Layout.Painting.GradientStop> stops = gradient.Stops;
        float first = stops[0].Offset,
            last = stops[^1].Offset;
        if (gradient.Kind == GradientKind.Conic)
        {
            var round = new List<GradientStop> { new(0, ColorOf(gradient.ColorAt(0))) };
            float length = last - first;
            bool repeats = gradient.IsRepeating && length > 1f / MostRounds;
            int from = repeats ? (int)MathF.Floor(-last / length) : 0,
                to = repeats ? (int)MathF.Ceiling((1 - first) / length) : 0;
            for (int turn = from; turn <= to; turn++)
                AddStops(round, stops, offset => offset + turn * length);
            round.Add(new GradientStop(1, ColorOf(gradient.ColorAt(1))));
            double start = (gradient.StartAngle - 90) * Math.PI / 180;
            return new ConicGradientPaint(new PointD(gradient.CenterX, gradient.CenterY), round, start, start + 2 * Math.PI);
        }

        bool isLinear = gradient.Kind == GradientKind.Linear;
        float low = isLinear ? first : Math.Max(0, first),
            high = Math.Max(last, low + 1e-4f);
        if (!isLinear && !(gradient is { RadiusX: > 0, RadiusY: > 0 }))
            return PaintOf(stops[^1].Color);
        var own = new List<GradientStop>();
        if (first < low)
            own.Add(new GradientStop(0, ColorOf(gradient.ColorAt(low))));
        AddStops(own, stops, offset => (offset - low) / (high - low));
        if (last < high)
            own.Add(new GradientStop(1, ColorOf(stops[^1].Color)));
        GradientSpread spread = gradient.IsRepeating && last > low ? GradientSpread.Repeat : GradientSpread.Pad;
        if (isLinear)
        {
            double dx = gradient.EndX - gradient.StartX,
                dy = gradient.EndY - gradient.StartY;
            return new LinearGradientPaint(
                new PointD(gradient.StartX + low * dx, gradient.StartY + low * dy),
                new PointD(gradient.StartX + high * dx, gradient.StartY + high * dy),
                own,
                spread
            );
        }

        return new RadialGradientPaint(default, low, default, high, own, spread).WithMatrix(
            new Matrix3x2D(gradient.RadiusX, 0, 0, gradient.RadiusY, gradient.CenterX, gradient.CenterY)
        );
    }

    // A browser mixes colours by how much of them shows, so that a colour fades into a transparent one without turning gray:
    // a transparent stop is given the colours beside it.
    private static void AddStops(
        List<GradientStop> into,
        IReadOnlyList<Darkraise.Layout.Painting.GradientStop> stops,
        Func<float, float> place
    )
    {
        for (int i = 0; i < stops.Count; i++)
        {
            float offset = place(stops[i].Offset);
            if (offset is not (>= 0 and <= 1))
                continue;
            Vector4 color = ColorOf(stops[i].Color);
            if (color.W > 0)
            {
                into.Add(new GradientStop(offset, color));
                continue;
            }

            if (i > 0)
                into.Add(new GradientStop(offset, ColorOf(stops[i - 1].Color) with { W = 0 }));
            if (i + 1 < stops.Count)
                into.Add(new GradientStop(offset, ColorOf(stops[i + 1].Color) with { W = 0 }));
        }
    }
}
