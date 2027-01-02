using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;
using Darkraise.Layout.Paging;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Web;
using Darkraise.Web.Fonts;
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
    private const int MostShadowWork = 500_000;

    // Each layer in another one has a picture of its own.
    private const int MostLayers = 16;

    // More tiles of a gradient than this are copies of one picture.
    private const int MostGradientTiles = 32;
    private const int MostTilePixels = 1024;

    private readonly PageSurface _surface;
    private readonly ShapedTextMeasurer _measurer;
    private readonly WebImageStore? _images;
    private readonly PageItems _items;
    private readonly CancellationToken _cancellationToken;

    // Shadows and tiles of gradients are rasterized with this many pixels to a CSS pixel.
    private readonly float _scale;

    // What is painted, in the units of the list, and whether a line of text may stick out of it.
    private readonly DisplayRect _part;
    private readonly bool _isPaper;

    // Where the page begins and ends on the way from page to page.
    private readonly PageAxis _axis;
    private readonly (float From, float To) _ends;

    // From where the items are now to the list.
    private Matrix3x2 _matrix = Matrix3x2.Identity;
    private int _layerCount;

    // How many lines and curves the shadows of text on this page may still have.
    private int _shadowWork = MostShadowWork;
    private bool _isComplete = true;

    private PagePainter(
        PageItems items,
        int page,
        DisplayRect part,
        bool isPaper,
        PageSurface surface,
        ShapedTextMeasurer measurer,
        WebImageStore? images,
        float scale,
        CancellationToken cancellationToken
    )
    {
        _items = items;
        _part = part;
        _isPaper = isPaper;
        _axis = items.Axis;
        // Far from the first page a rectangle is a rounder one than its ends.
        _ends = _axis.IsVertical ? items.EndsOf(page) : (part.Y, part.Bottom);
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
    /// Draws a page, which is a part of the list; that part's top left corner is where the surface's origin is. A line of text is
    /// drawn whole in the part its middle is in, and in no other: a page would cut the tips of its letters, and a PDF file would
    /// have it twice. Only of a whole sheet of paper, <paramref name="isPaper"/>, nothing sticks out.
    /// </summary>
    /// <returns>Whether all of it could be drawn; false when a picture is larger than the limits allow.</returns>
    internal static bool Paint(
        PageItems items,
        int page,
        DisplayRect part,
        bool isPaper,
        PageSurface surface,
        ShapedTextMeasurer measurer,
        WebImageStore? images,
        float scale,
        CancellationToken cancellationToken
    )
    {
        var painter = new PagePainter(items, page, part, isPaper, surface, measurer, images, scale, cancellationToken);
        surface.Save();
        surface.Transform(Matrix3x2D.Translation(-part.X, -part.Y));
        if (isPaper)
            surface.Clip(GraphicsPath.Rectangle(ToRect(part)));
        painter.PaintItems(items.Of(page));
        surface.Restore();
        return painter._isComplete;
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
                    if (clip.Shape is { } shape)
                        _surface.Clip(PathOf(shape), shape.IsEvenOdd ? FillRule.EvenOdd : FillRule.NonZero);
                    else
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
                    OpenLayer(opacity, opacity.Opacity, PaintBlend.Normal);
                    break;
                case PushLayerItem layer:
                    OpenLayer(
                        layer,
                        layer.Opacity,
                        layer.Blend <= DisplayBlend.Luminosity ? (PaintBlend)(int)layer.Blend : PaintBlend.Screen
                    );
                    break;
                case PopItem when groups.Count > 0:
                    (Group kind, _matrix) = groups.Pop();
                    if (kind == Group.State)
                        _surface.Restore();
                    else if (kind == Group.Layer)
                        CloseLayer();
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

            void OpenLayer(DisplayItem layer, float opacity, PaintBlend blend)
            {
                bool isPlain = (blend == PaintBlend.Normal && !(opacity < 1)) || _layerCount == MostLayers;
                Open(isPlain ? Group.Nothing : Group.Layer);
                if (isPlain)
                    return;
                // A layer is as large as the clip around it.
                _layerCount++;
                _surface.Save();
                if (_items.BoundsOf(layer) is { } bounds)
                    ClipTo(Common(Grown(bounds, 1), Grown(_part, Hair)));
                _surface.BeginGroup(Math.Clamp(opacity, 0, 1), blend);
            }
        }

        while (groups.TryPop(out (Group Kind, Matrix3x2) left))
            if (left.Kind == Group.State)
                _surface.Restore();
            else if (left.Kind == Group.Layer)
                CloseLayer();
    }

    private void CloseLayer()
    {
        _layerCount--;
        _surface.EndGroup();
        _surface.Restore();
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
            else if (PageItems.IsGroup(items[i]))
                depth++;
        return items.Count - 1;
    }

    /// <summary>
    /// What an item may cover, more rather than less, and for what is on one page alone the place that tells which; null for an
    /// item that is not drawn.
    /// </summary>
    internal static (DisplayRect Bounds, Vector2? Middle)? ReachOf(DisplayItem item, Func<TextRunItem, float> ascentOf)
    {
        switch (item)
        {
            case FillItem { Color.IsTransparent: false } fill:
                return (fill.Bounds, null);
            case BorderItem border:
                return (border.Bounds, null);
            case BoxShadowItem { Color.IsTransparent: false } shadow:
                return (ReachOf(shadow), null);
            case GradientItem gradient:
                return (gradient.Bounds, null);
            case ImageItem image:
                return (image.Clip, null);
            case FormFieldItem { Bounds.IsEmpty: false } field:
                return (Grown(field.Bounds, 16), null);
            case TextRunItem run:
                float ascent = ascentOf(run),
                    width = 0;
                foreach (float advance in run.Advances)
                    width += advance;
                var line = new DisplayRect(run.X, run.Baseline - ascent, width, 1.5f * ascent);
                return (Grown(line, ascent + MostOffset(run.Shadows)), MiddleOf(run, ascent));
            case DecorationItem decoration:
                float reach = 4 * decoration.Bounds.Height + 2 + MostOffset(decoration.Shadows);
                return (Grown(decoration.Bounds, reach), MiddleOf(decoration.Bounds));
            case MarkerItem { Color.IsTransparent: false } marker:
                return (Grown(marker.Bounds, 1), MiddleOf(marker.Bounds));
            default:
                return null;
        }
    }

    private static Vector2 MiddleOf(TextRunItem run, float ascent) => new(run.X, run.Baseline - ascent / 3);

    private static Vector2 MiddleOf(DisplayRect rect) => new(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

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
            case TextRunItem run when Holds(MiddleOf(run, _measurer.GetMetrics(run.Font).Ascent)):
                PaintRun(run);
                break;
            case DecorationItem decoration when Holds(MiddleOf(decoration.Bounds)):
                PaintDecoration(decoration);
                break;
            case MarkerItem marker when !marker.Color.IsTransparent && Holds(MiddleOf(marker.Bounds)):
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
        DisplayRect placed = Placed(bounds, _matrix);
        (float from, float to) = _axis.SpanOf(placed);
        if (_isPaper || (from >= _ends.From - Hair && to <= _ends.To + Hair))
        {
            paint();
            return;
        }

        _surface.Save();
        ClipTo(_part);
        paint();
        _surface.Restore();
    }

    // Clips to a rectangle of the list, which may be turned where the items are now.
    private void ClipTo(DisplayRect rect)
    {
        if (!Matrix3x2.Invert(_matrix, out Matrix3x2 back))
            return;
        var path = new PathBuilder();
        Vector2 corner = Vector2.Transform(new Vector2(rect.X, rect.Y), back);
        path.MoveTo(corner.X, corner.Y);
        foreach (
            Vector2 next in (ReadOnlySpan<Vector2>)
                [new(rect.Right, rect.Y), new(rect.Right, rect.Bottom), new(rect.X, rect.Bottom)]
        )
        {
            corner = Vector2.Transform(next, back);
            path.LineTo(corner.X, corner.Y);
        }

        _surface.Clip(path.Close().ToPath());
    }

    private static DisplayRect Common(DisplayRect a, DisplayRect b)
    {
        float x = Math.Max(a.X, b.X),
            y = Math.Max(a.Y, b.Y);
        return new DisplayRect(x, y, Math.Max(0, Math.Min(a.Right, b.Right) - x), Math.Max(0, Math.Min(a.Bottom, b.Bottom) - y));
    }

    // What of a rectangle may show on the page, where the items are now.
    private DisplayRect SeenOf(DisplayRect rect) =>
        Matrix3x2.Invert(_matrix, out Matrix3x2 back) ? Common(rect, Placed(Grown(_part, Hair), back)) : rect;

    internal static DisplayRect Placed(DisplayRect rect, Matrix3x2 matrix)
    {
        if (matrix.IsIdentity)
            return rect;
        Vector2 a = Vector2.Transform(new Vector2(rect.X, rect.Y), matrix),
            b = Vector2.Transform(new Vector2(rect.Right, rect.Y), matrix),
            c = Vector2.Transform(new Vector2(rect.X, rect.Bottom), matrix),
            d = Vector2.Transform(new Vector2(rect.Right, rect.Bottom), matrix),
            least = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d)),
            most = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
        return new DisplayRect(least.X, least.Y, most.X - least.X, most.Y - least.Y);
    }

    private bool Shows(DisplayRect rect)
    {
        rect = Placed(rect, _matrix);
        float hair = _isPaper ? 0 : Math.Min(Hair, (_axis.IsVertical ? rect.Width : rect.Height) / 2);
        (float across, float down) = _axis.IsVertical ? (hair, 0f) : (0f, hair);
        return rect.X + across < _part.Right
            && rect.Right - across > _part.X
            && rect.Y + down < _part.Bottom
            && rect.Bottom - down > _part.Y;
    }

    // The end of a page belongs to the next one.
    private bool Holds(Vector2 middle)
    {
        if (_isPaper)
            return true;
        float place = _axis.PlaceOf(Vector2.Transform(middle, _matrix));
        return place >= _ends.From && place < _ends.To;
    }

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
        DrawText(run.Text, run.Font, run.Context, run.X, run.Baseline, run.Advances, run.Color, run.Shadows);
    }

    private void DrawText(
        string text,
        FontHandle font,
        TextRunContext? context,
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

        IReadOnlyList<PlacedRun> runs = _measurer.Place(font, text, context, advances);
        if (runs.Count == 0 || runs[0].Size > LargestFont)
            return;
        if (shadows.Any(shadow => !shadow.Color.IsTransparent))
        {
            var letters = new PathSink(new PathBuilder(), x, baseline);
            _measurer.TryWriteOutline(font, text, context, advances, letters);
            GraphicsPath path = letters.Path.ToPath();
            CastShadows(shadows, paint => _surface.Fill(path, paint), path.Verbs.Length);
        }

        // Text that is not seen can still be found, as that over a scanned page.
        SolidPaint? own = color.IsTransparent ? null : PaintOf(color);
        foreach (PlacedRun placed in runs)
            _surface.DrawRun(text, placed, new PointD(x, baseline), own);
    }

    // The last shadow lies lowest.
    private void CastShadows(IReadOnlyList<TextShadow> shadows, Action<Paint> draw, int work)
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
                if ((_shadowWork -= work) < 0)
                    return;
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
        CastShadows(decoration.Shadows, Draw, 8 * parts.Count);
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
            _measurer.TryWriteOutline(run.Font, run.Text, run.Context, run.Advances, outline);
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
        PathBuilder? page = null;
        Matrix3x2 turn = default;
        foreach (DisplayItem shape in shapes)
            if (shape is PushTransformItem turned)
                (page, path, turn) = (path, new PathBuilder(), turned.Transform);
            else if (shape is PopItem && page is not null)
            {
                path = page.AddPath(path.ToPath(), MatrixOf(turn));
                page = null;
            }
            else if (shape is DecorationItem decoration)
                foreach ((float from, float to) in PartsOf(decoration))
                    path.AddRectangle(new RectD(from, decoration.Bounds.Y, to - from, decoration.Bounds.Height));
            else if (shape is TextRunItem run && run.Advances.Count >= run.Text.Length)
                _measurer.TryWriteOutline(run.Font, run.Text, run.Context, run.Advances, new PathSink(path, run.X, run.Baseline));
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
        if (_images is null || image.Destination.IsEmpty)
            return;
        ImageSampling sampling =
            image.Interpolation == ImageInterpolation.NearestNeighbor ? ImageSampling.Nearest : ImageSampling.Linear;
        if (!image.RepeatX && !image.RepeatY && _images.LocationOf(image) is { } location && _surface.HasFile(location))
        {
            InClip(image, () => _surface.DrawFile(location, ToRect(image.Destination)));
            return;
        }

        switch (_images.StateOf(image))
        {
            case WebImageState.NotShown:
                _isComplete = false;
                break;
            case WebImageState.Shown when _images.FrameOf(image) is { Width: > 0, Height: > 0 } frame:
                InClip(image, () => PaintFrame(image, frame, sampling));
                break;
            case WebImageState.Broken when !image.IsBackground && image.AltText is { Length: > 0 }:
                _surface.Save();
                _surface.Clip(BoxOf(image.Clip, default));
                foreach (TextRunItem run in image.GetAltRuns(_measurer, image.Clip.X, image.Clip.Right))
                    DrawText(run.Text, run.Font, run.Context, run.X, run.Baseline, run.Advances, run.Color, []);
                _surface.Restore();
                break;
        }
    }

    private void InClip(ImageItem image, Action paint)
    {
        if (image.ClipRadii.IsSquare && Holds(image.Clip, image.Destination) && !image.RepeatX && !image.RepeatY)
        {
            paint();
            return;
        }

        _surface.Save();
        _surface.Clip(BoxOf(image.Clip, image.ClipRadii));
        paint();
        _surface.Restore();
    }

    private void PaintFrame(ImageItem image, WebImageFrame frame, ImageSampling sampling)
    {
        DisplayRect tile = image.Destination;
        if ((image.RepeatX || image.RepeatY) && image is { SpacingX: <= 0, SpacingY: <= 0 })
        {
            Matrix3x2D place = new(tile.Width / frame.Width, 0, 0, tile.Height / frame.Height, tile.X, tile.Y);
            _surface.Fill(
                GraphicsPath.Rectangle(ToRect(AreaOf(tile, SeenOf(image.Clip), image.RepeatX, image.RepeatY))),
                _surface.PaintOf(frame, isTile: true, sampling).WithMatrix(place)
            );
            return;
        }

        string? location = _images!.LocationOf(image);
        foreach (
            DisplayRect place in Tiles(tile, SeenOf(image.Clip), image.RepeatX, image.RepeatY, image.SpacingX, image.SpacingY)
        )
            _surface.DrawImage(frame, location, ToRect(place), sampling);
    }

    // Where the copies of a tile lie.
    private static DisplayRect AreaOf(DisplayRect tile, DisplayRect clip, bool repeatX, bool repeatY) =>
        new(
            repeatX ? clip.X : tile.X,
            repeatY ? clip.Y : tile.Y,
            repeatX ? clip.Width : tile.Width,
            repeatY ? clip.Height : tile.Height
        );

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
        DisplayRect seen = SeenOf(item.Bounds);
        DisplayRect[] tiles =
        [
            .. Tiles(item.Tile, seen, item.RepeatX, item.RepeatY, item.SpacingX, item.SpacingY).Take(MostGradientTiles + 1),
        ];
        if (tiles.Length is > 0 and <= MostGradientTiles)
            foreach (DisplayRect tile in tiles)
                _surface.Fill(GraphicsPath.Rectangle(ToRect(tile)), paint.WithMatrix(Matrix3x2D.Translation(tile.X, tile.Y)));
        else if (!seen.IsEmpty)
            PaintTiles(item, paint, seen);
        _surface.Restore();
    }

    // Copies of one picture of the tile and the gap after it.
    private void PaintTiles(GradientItem item, Paint paint, DisplayRect seen)
    {
        DisplayRect tile = item.Tile;
        double width = tile.Width + (item.RepeatX ? Math.Max(0, item.SpacingX) : 0),
            height = tile.Height + (item.RepeatY ? Math.Max(0, item.SpacingY) : 0);
        using PixelBuffer pixels = PixelBuffer.Allocate(
            (int)Math.Clamp(Math.Ceiling(width * _scale), 1, MostTilePixels),
            (int)Math.Clamp(Math.Ceiling(height * _scale), 1, MostTilePixels),
            SvgDocument.PixelFormat
        );
        var canvas = new Canvas(pixels, cancellationToken: _cancellationToken);
        canvas.Transform(Matrix3x2D.Scale(pixels.Width / width, pixels.Height / height));
        canvas.Fill(GraphicsPath.Rectangle(new RectD(0, 0, tile.Width, tile.Height)), paint);
        _surface.Fill(
            GraphicsPath.Rectangle(ToRect(AreaOf(tile, seen, item.RepeatX, item.RepeatY))),
            new ImagePaint(pixels, TileMode.Repeat, TileMode.Repeat, ImageSampling.Linear).WithMatrix(
                new Matrix3x2D(width / pixels.Width, 0, 0, height / pixels.Height, tile.X, tile.Y)
            )
        );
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
