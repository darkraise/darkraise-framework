using System.Numerics;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;
using Darkraise.Web;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Color = Darkraise.Win32UI.Graphics.Color;
using CornerRadius = Darkraise.Win32UI.Graphics.CornerRadius;
using PageCorner = Darkraise.Layout.Painting.CornerRadius;

namespace Darkraise.Win32UI.Controls.Web;

// How a frame is painted: the zoom the context is scaled by, the device scale under it (gradients and images are
// rasterized at their product), and the scrollbars' state.
internal sealed record WebPaintOptions
{
    public float Zoom { get; init; } = 1;

    public float DeviceScale { get; init; } = 1;

    public WebScrollbars? Scrollbars { get; init; }

    public TimeSpan Now { get; init; }

    /// <summary>The text field a live editor lies over, whose value the editor draws.</summary>
    public HtmlElement? Edited { get; init; }
}

// Maps a page's display list onto IDrawingContext and IShapedTextContext (D8): the list is in CSS pixels, so the frame
// is drawn under a scale by the zoom; groups map onto the context's saved states. Items outside the visible area are
// skipped. Shaped runs, image uploads and gradient rasters are cached for the frames that keep drawing them and dropped
// the frame after they are not drawn. Used on the thread that paints.
[ThemeExempt(
    "A web page draws its own CSS colours, fonts and sizes and Chromium's form-control look, as a browser does, whatever the app theme."
)]
internal sealed partial class DisplayListPainter(IWebTextMeasurer measurer) : IDisposable
{
    private readonly IWebTextMeasurer _measurer = measurer ?? throw new ArgumentNullException(nameof(measurer));
    private readonly Dictionary<FontHandle, FontLineMetrics> _metrics = [];
    private long _frame;
    private float _scale = 1;
    private bool _darkPage;
    private bool _dark;
    private IShapedTextContext? _shaper;
    private HtmlElement? _edited;

    // The part of the page that can show, in the page's coordinates. Items are given in these, and clips narrow it, only while
    // _culling is set: until a transform opens.
    private DisplayRect _cull;
    private bool _culling;

    // What the open transform groups do to the page, the zoom left out.
    private Matrix3x2 _transform = Matrix3x2.Identity;

    // A scroll container's group can open more than once in a frame (CSS painting order passes over it for blocks,
    // inline content and layers); its bars are drawn over its last one only.
    private readonly Dictionary<HtmlElement, int> _lastScrollGroup = new(ReferenceEqualityComparer.Instance);

    private readonly record struct Group(
        uint State,
        PushScrollItem? Scroll,
        bool Opacity,
        DisplayRect Cull,
        bool Culling,
        Matrix3x2 Transform
    )
    {
        internal OpenPicture? Picture { get; init; }
    }

    private void FindLastScrollGroups(DisplayList list)
    {
        _lastScrollGroup.Clear();
        for (int i = 0; i < list.Items.Count; i++)
            if (list.Items[i] is PushScrollItem { Element: { } element })
                _lastScrollGroup[element] = i;
    }

    internal void Paint(IDrawingContext context, DisplayList list, WebImageStore? images, WebPaintOptions options)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(options);
        _frame++;
        (_shownPoints, _shownPixels, _spentOnText, LacksTime) = (0, 0, default, false);
        float zoom = options.Zoom > 0 && float.IsFinite(options.Zoom) ? options.Zoom : 1;
        float scale = zoom * (options.DeviceScale > 0 && float.IsFinite(options.DeviceScale) ? options.DeviceScale : 1);
        // A raster made for another zoom is not one a group's scale asked for.
        if (scale != _scale)
            _gradients.Clear();
        _scale = scale;
        _darkPage = list.UsesDarkScheme;
        _shaper = context as IShapedTextContext;
        // The page keeps drawing a placeholder until something is typed over it.
        _edited = list.Items.OfType<FormFieldItem>().Any(field => field.Element == options.Edited && field.IsPlaceholder)
            ? null
            : options.Edited;
        _cull = new DisplayRect(0, 0, list.Width, list.Height);
        _culling = true;
        _transform = Matrix3x2.Identity;
        ForgetOtherContext(context);
        uint outer = context.SaveState();
        var groups = new Stack<Group>();
        try
        {
            // Inside the transform in force: IDrawingContext.Scale applies outside it and would scale the control's position.
            context.MultiplyTransform(Matrix3x2.CreateScale(zoom));
            FindLastScrollGroups(list);
            _target = context;
            _images = images;
            for (int i = 0; i < list.Items.Count; i++)
                if (list.Items[i] is PushLayerItem layer && !Shows(layer))
                    i = EndOf(list.Items, i);
                else
                    PaintItem(_target, list.Items[i], i, images, groups, options, zoom);
            while (groups.Count > 0)
                EndGroup(_target, groups.Pop(), options, zoom);
            PaintBars(
                context,
                options,
                zoom,
                null,
                new DisplayRect(0, 0, list.Width, list.Height),
                list.ScrollX,
                list.ScrollY,
                list.ScrollWidth,
                list.ScrollHeight
            );
        }
        finally
        {
            // Left open only by a failure.
            foreach (Group group in groups)
                group.Picture?.Content.Dispose();
            _layerPixels = _openLayerPixels = 0;
            _images = null;
            _target = null;
            context.RestoreState(outer);
            ForgetTextClip();
            _shaper = null;
        }
        Evict();
    }

    // The shaped runs held for the next frame.
    internal int CachedRunCount => _runs.Count;

    public void Dispose()
    {
        foreach (RunEntry entry in _runs.Values)
            entry.Dispose();
        _runs.Clear();
        _pixels.Clear();
        _gradients.Clear();
        _sheets.Clear();
        _pieces.Clear();
        _shadows.Clear();
        _drawn.Clear();
        _outlines.Clear();
        _outlinePoints = 0;
        ForgetPageText();
    }

    private void PaintItem(
        IDrawingContext context,
        DisplayItem item,
        int index,
        WebImageStore? images,
        Stack<Group> groups,
        WebPaintOptions options,
        float zoom
    )
    {
        switch (item)
        {
            case FillItem fill when Visible(fill.Bounds) && !fill.Color.IsTransparent:
                Fill(context, Snap(fill.Bounds), fill.Radii, ToColor(fill.Color));
                break;
            case BorderItem border when Visible(border.Bounds):
                PaintBorder(context, border);
                break;
            case BoxShadowItem shadow:
                PaintShadow(context, shadow);
                break;
            case GradientItem gradient when Visible(gradient.Bounds):
                PaintGradient(context, gradient);
                break;
            case ImageItem image when Visible(image.Clip):
                PaintImage(context, image, images);
                break;
            case TextRunItem run when run.Element is null || run.Element != _edited:
                PaintRun(context, run);
                break;
            case DecorationItem decoration when Visible(Grown(decoration.Bounds, ReachOf(decoration))):
                PaintDecoration(context, decoration);
                break;
            case MarkerItem marker when Visible(marker.Bounds):
                PaintMarker(context, marker);
                break;
            // A slider's thumb of 16 px lies over the edges of a lower control.
            case FormFieldItem field when Visible(field.Kind == FormFieldKind.Range ? Grown(field.Bounds, 16) : field.Bounds):
                PaintField(context, field);
                break;
            case PushClipItem clip:
                groups.Push(new Group(context.SaveState(), null, false, _cull, _culling, _transform));
                if (clip.Shape is { } shape)
                    ClipTo(context, shape);
                else
                    ClipTo(context, Snap(clip.Bounds), clip.Radii);
                Narrow(clip.Bounds);
                break;
            case PushTextClipItem text:
                groups.Push(new Group(context.SaveState(), null, false, _cull, _culling, _transform));
                Narrow(text.Bounds);
                if (Visible(text.Bounds))
                    ClipToText(context, text.Shapes);
                break;
            case PushScrollItem scroll:
                bool last = scroll.Element is null || _lastScrollGroup[scroll.Element] == index;
                groups.Push(new Group(context.SaveState(), last ? scroll : null, false, _cull, _culling, _transform));
                ClipTo(context, Snap(scroll.Viewport), scroll.Radii);
                Narrow(scroll.Viewport);
                break;
            case PushOpacityItem opacity:
                groups.Push(new Group(context.SaveState(), null, true, _cull, _culling, _transform));
                context.PushOpacity(Math.Clamp(opacity.Opacity, 0, 1));
                break;
            case PushLayerItem layer:
                groups.Push(OpenLayer(context, layer));
                break;
            case PushTransformItem transform:
                groups.Push(new Group(context.SaveState(), null, false, _cull, _culling, _transform));
                context.MultiplyTransform(transform.Transform);
                _transform = transform.Transform * _transform;
                _culling = false;
                break;
            case PopItem when groups.Count > 0:
                EndGroup(context, groups.Pop(), options, zoom);
                break;
        }
    }

    private void EndGroup(IDrawingContext context, Group group, WebPaintOptions options, float zoom)
    {
        if (group.Scroll is { } scroll)
            PaintBars(
                context,
                options,
                zoom,
                scroll,
                scroll.Viewport,
                scroll.ScrollX,
                scroll.ScrollY,
                scroll.ScrollWidth,
                scroll.ScrollHeight
            );
        if (group.Opacity)
            context.PopOpacity();
        if (group.Picture is null)
            context.RestoreState(group.State);
        _cull = group.Cull;
        _culling = group.Culling;
        _transform = group.Transform;
        if (group.Picture is { } picture)
            CloseLayer(picture, group.State);
    }

    // Whether a rectangle's sides leave the screen's axes. Direct2D's rectangular clip then takes the box around it.
    private bool IsTurned
    {
        get
        {
            const float none = 1e-4f;
            Matrix3x2 m = _transform;
            return (Math.Abs(m.M12) > none || Math.Abs(m.M21) > none) && (Math.Abs(m.M11) > none || Math.Abs(m.M22) > none);
        }
    }

    // Whether device pixels stay device pixels: nothing is open but moves by whole ones.
    private bool KeepsPixels
    {
        get
        {
            Matrix3x2 m = _transform;
            return m.M11 == 1 && m.M22 == 1 && m.M12 == 0 && m.M21 == 0 && IsWhole(m.M31 * _scale) && IsWhole(m.M32 * _scale);
            static bool IsWhole(float value) => Math.Abs(value - MathF.Round(value)) < 0.001f;
        }
    }

    private bool Visible(DisplayRect rect)
    {
        if (!_culling)
            return ShowsTransformed(rect);
        return (rect.X < _cull.Right && rect.Right > _cull.X && rect.Y < _cull.Bottom && rect.Bottom > _cull.Y)
            // A zero-width or zero-height item (a hairline) still counts when it lies on the area.
            || (
                (rect.Width == 0 || rect.Height == 0)
                && rect.X <= _cull.Right
                && rect.Right >= _cull.X
                && rect.Y <= _cull.Bottom
                && rect.Bottom >= _cull.Y
            );
    }

    // Whether the box around a transformed rectangle touches the visible area, with the device pixel on each side by which
    // snapping moves boxes under the transform and clips on the page.
    private bool ShowsTransformed(DisplayRect rect)
    {
        Matrix3x2 m = _transform;
        // Nothing shows of what is flattened to a line or a point.
        if (m.GetDeterminant() == 0)
            return false;
        float pixel = 1 / _scale;
        DisplayRect shown = Grown(BoundsUnder(m, Grown(rect, pixel)), pixel);
        // Asked for what lies outside, because every comparison with a NaN is false.
        return !(shown.Right < _cull.X || shown.X > _cull.Right || shown.Bottom < _cull.Y || shown.Y > _cull.Bottom);
    }

    // The box around a rectangle that a matrix has moved.
    private static DisplayRect BoundsUnder(Matrix3x2 m, DisplayRect rect)
    {
        Vector2 centre = Vector2.Transform(new Vector2(rect.X + rect.Width / 2, rect.Y + rect.Height / 2), m);
        float across = (Math.Abs(m.M11) * rect.Width + Math.Abs(m.M21) * rect.Height) / 2;
        float down = (Math.Abs(m.M12) * rect.Width + Math.Abs(m.M22) * rect.Height) / 2;
        return new DisplayRect(centre.X - across, centre.Y - down, 2 * across, 2 * down);
    }

    private static DisplayRect Grown(DisplayRect rect, float by) =>
        new(rect.X - by, rect.Y - by, rect.Width + 2 * by, rect.Height + 2 * by);

    // How far a line is drawn past its bounds: the second line of a double one and a wave lie beside them, and a shadow where
    // its offsets put it, a blurred one up to twice its blur further.
    private static float ReachOf(DecorationItem decoration)
    {
        float beside = decoration.Style is DecorationLineStyle.Double or DecorationLineStyle.Wavy
            ? 3 * Math.Max(1, decoration.Bounds.Height)
            : 0;
        float reach = beside;
        foreach (TextShadow shadow in decoration.Shadows)
            reach = Math.Max(reach, beside + Math.Max(Math.Abs(shadow.OffsetX), Math.Abs(shadow.OffsetY)) + 2 * shadow.Blur);
        return reach;
    }

    // A position on the nearest device pixel, as Chrome paints boxes and text baselines; the page's origin is on one.
    private float Snap(float value) => Nearest(value * _scale) / _scale;

    // A half goes up, and so does what sums of fractions leave a hair below one, less than Chrome's 1/64 px.
    internal static float Nearest(float pixels) => MathF.Floor(pixels + 0.5f + 1 / 128f);

    // A place in the open groups on the nearest device pixel of the screen, across it or, in a group turned by a quarter, down.
    private float SnapOnScreenX(float x) => SnapOnScreen(x, _transform.M11, _transform.M31, _transform.M12, _transform.M32);

    private float SnapOnScreenY(float y) => SnapOnScreen(y, _transform.M22, _transform.M32, _transform.M21, _transform.M31);

    private float SnapOnScreen(float value, float along, float from, float turnedAlong, float turnedFrom)
    {
        if (Math.Abs(turnedAlong) > Math.Abs(along))
            (along, from) = (turnedAlong, turnedFrom);
        return (Snap(value * along + from) - from) / along;
    }

    // A line of text on a device pixel of the page and then, moved by its shadow's offset, on one of the screen: Chrome sets a
    // baseline on a whole pixel in every group where it runs along an axis, though it draws the group's boxes at their
    // fractions. Glyphs of more than 256 device pixels it draws as shapes, which it does not move.
    private float SnapBaseline(float baseline, float size, float offset = 0)
    {
        const float none = 1e-4f;
        float line = Snap(baseline) + offset;
        Matrix3x2 m = _transform;
        (float scaleX, float scaleY) = GroupScale;
        if (size * _scale * Math.Max(scaleX, scaleY) > 256)
            return line;
        float onScreen =
            Math.Abs(m.M12) <= none ? OnPixel(m.M22, m.M32)
            : Math.Abs(m.M11) <= none ? OnPixel(m.M21, m.M31)
            : line;
        return float.IsFinite(onScreen) ? onScreen : line;

        float OnPixel(float along, float from) => (Snap(line * along + from) - from) / along;
    }

    private DisplayRect Snap(DisplayRect rect) =>
        new(Snap(rect.X), Snap(rect.Y), SnapSize(rect.X, rect.Right), SnapSize(rect.Y, rect.Bottom));

    // What would round away covers one device pixel, unless it is no larger than 1/16 of one.
    private float SnapSize(float start, float end)
    {
        float size = Snap(end) - Snap(start);
        return size == 0 && (end - start) * _scale > 1 / 16f ? 1 / _scale : size;
    }

    private void Narrow(DisplayRect rect)
    {
        if (!_culling)
            return;
        float x = Math.Max(_cull.X, rect.X);
        float y = Math.Max(_cull.Y, rect.Y);
        _cull = new DisplayRect(
            x,
            y,
            Math.Max(0, Math.Min(_cull.Right, rect.Right) - x),
            Math.Max(0, Math.Min(_cull.Bottom, rect.Bottom) - y)
        );
    }

    // Scrollbars.

    private void PaintBars(
        IDrawingContext context,
        WebPaintOptions options,
        float zoom,
        PushScrollItem? scroll,
        DisplayRect port,
        float scrollX,
        float scrollY,
        float scrollWidth,
        float scrollHeight
    )
    {
        if (options.Scrollbars is not { } bars || !bars.IsVisible(scroll?.Element, options.Now))
            return;
        bool hovered = bars.IsHovered(scroll?.Element);
        bool scrollsX = scrollWidth > port.Width + 0.5f;
        bool scrollsY = scrollHeight > port.Height + 0.5f;
        Color thumb = (scroll?.UsesDarkScheme ?? _darkPage) ? new Color(255, 255, 255, 115) : new Color(0, 0, 0, 115);
        if (OverlayScrollbar.Thumb(port, scrollY, scrollHeight, true, scrollsX, zoom, hovered) is { } vertical)
            FillBar(context, vertical, thumb);
        if (OverlayScrollbar.Thumb(port, scrollX, scrollWidth, false, scrollsY, zoom, hovered) is { } horizontal)
            FillBar(context, horizontal, thumb);
    }

    private static void FillBar(IDrawingContext context, DisplayRect bar, Color color) =>
        context.FillRoundedRect(bar.X, bar.Y, bar.Width, bar.Height, Math.Min(bar.Width, bar.Height) / 2, color);

    // Boxes.

    private static void Fill(IDrawingContext context, DisplayRect rect, BoxRadii radii, Color color)
    {
        if (radii.IsSquare)
            context.FillRectangle(rect.X, rect.Y, rect.Width, rect.Height, color);
        else if (Circular(radii) is { } corners)
            context.FillRoundedRect(rect.X, rect.Y, rect.Width, rect.Height, corners, color);
        else
        {
            using IPathBuilder path = context.CreatePath();
            AddBox(path, rect, radii);
            context.FillPath(path, color);
        }
    }

    private void ClipTo(IDrawingContext context, DisplayRect rect, BoxRadii radii)
    {
        if (radii.IsSquare && !IsTurned)
            context.SetClip(rect.X, rect.Y, rect.Width, rect.Height, aliased: false);
        else if (!radii.IsSquare && Circular(radii) is { } corners)
            context.SetClipRoundedRect(rect.X, rect.Y, rect.Width, rect.Height, corners);
        else
        {
            using IPathBuilder path = context.CreatePath();
            AddBox(path, rect, radii);
            context.SetClipPath(path);
        }
    }

    private static void ClipTo(IDrawingContext context, DisplayShape shape)
    {
        using IPathBuilder path = context.CreatePath();
        if (!shape.IsEvenOdd)
            path.FillByWinding();
        foreach (IReadOnlyList<Vector2> outline in shape.Outlines)
        {
            for (int i = 0; i < outline.Count; i++)
                if (i == 0)
                    path.MoveTo(outline[i].X, outline[i].Y);
                else
                    path.LineTo(outline[i].X, outline[i].Y);
            path.CloseFigure();
        }
        context.SetClipPath(path);
    }

    // The radii as the context's circular corners, or null when a corner is elliptical.
    private static CornerRadius? Circular(BoxRadii radii)
    {
        static float? Radius(PageCorner corner) =>
            corner.IsSquare ? 0
            : Math.Abs(corner.X - corner.Y) < 0.01f ? corner.X
            : null;
        return
            Radius(radii.TopLeft) is { } tl
            && Radius(radii.TopRight) is { } tr
            && Radius(radii.BottomRight) is { } br
            && Radius(radii.BottomLeft) is { } bl
            ? new CornerRadius(tl, tr, br, bl)
            : null;
    }

    // A rounded rectangle with elliptical corners, traced as IPathBuilder.AddRoundedRect traces circular ones.
    private static void AddBox(IPathBuilder path, DisplayRect r, BoxRadii radii)
    {
        static (float X, float Y) Of(PageCorner corner) => corner.IsSquare ? (0, 0) : (corner.X, corner.Y);
        (float tlx, float tly) = Of(radii.TopLeft);
        (float trx, float try_) = Of(radii.TopRight);
        (float brx, float bry) = Of(radii.BottomRight);
        (float blx, float bly) = Of(radii.BottomLeft);
        path.MoveTo(r.X + tlx, r.Y);
        path.LineTo(r.Right - trx, r.Y);
        if (trx > 0)
            path.ArcTo(r.Right - trx * 2, r.Y, trx * 2, try_ * 2, 270, 90);
        path.LineTo(r.Right, r.Bottom - bry);
        if (brx > 0)
            path.ArcTo(r.Right - brx * 2, r.Bottom - bry * 2, brx * 2, bry * 2, 0, 90);
        path.LineTo(r.X + blx, r.Bottom);
        if (blx > 0)
            path.ArcTo(r.X, r.Bottom - bly * 2, blx * 2, bly * 2, 90, 90);
        path.LineTo(r.X, r.Y + tly);
        if (tlx > 0)
            path.ArcTo(r.X, r.Y, tlx * 2, tly * 2, 180, 90);
        path.CloseFigure();
    }

    private static BoxRadii Shrink(BoxRadii radii, float by) => Shrink(radii, by, by, by, by);

    private static BoxRadii Shrink(BoxRadii radii, float top, float right, float bottom, float left)
    {
        static PageCorner Less(PageCorner corner, float x, float y) => new(Math.Max(0, corner.X - x), Math.Max(0, corner.Y - y));
        return new BoxRadii(
            Less(radii.TopLeft, left, top),
            Less(radii.TopRight, right, top),
            Less(radii.BottomRight, right, bottom),
            Less(radii.BottomLeft, left, bottom)
        );
    }

    private void PaintBorder(IDrawingContext context, BorderItem border)
    {
        DisplayRect r = Snap(border.Bounds);
        BorderSide top = Drawn(border.Top);
        bool isUniform = top.IsVisible && border.Top == border.Right && border.Top == border.Bottom && border.Top == border.Left;
        if (isUniform && top.Style == BorderLineStyle.Solid)
        {
            Color color = ToColor(top.Color);
            if (border.Radii.IsSquare)
            {
                context.DrawRectangle(r.X, r.Y, r.Width, r.Height, color, top.Width);
                return;
            }
            if (IsRoundAlong(border.Radii, top.Width / 2) && Circular(border.Radii) is { } corners)
            {
                context.DrawRoundedRect(r.X, r.Y, r.Width, r.Height, corners, color, top.Width);
                return;
            }
        }
        BorderSide[] sides = [top, Drawn(border.Right), Drawn(border.Bottom), Drawn(border.Left)];
        BoxRadii inner = Inset(r, border.Radii, sides, 1).Radii;
        if (isUniform && IsLine(top) && Enumerable.Range(0, 4).All(side => IsCurved(inner, side)))
        {
            PaintDashedOutline(context, r, border.Radii, sides, top);
            return;
        }
        BorderSide[] drawn = Array.FindAll(sides, side => side.Width > 0);
        // In one fill, because the mitres between sides of one colour would show as seams.
        if (
            (drawn.Length > 1 || !border.Radii.IsSquare)
            && Array.TrueForAll(drawn, side => side.IsVisible && AreOneLine(side, drawn[0], shadesAgree: false))
        )
        {
            foreach ((float from, float to, Color color) in Stripes(drawn[0], 0, isRound: !border.Radii.IsSquare))
                FillRing(context, r, border.Radii, sides, from, to, color);
            return;
        }
        PaintSides(context, r, border.Radii, sides);
    }

    // Whether a line this far inside a border's edge still turns around its round corners: at those no larger it is square,
    // inside and out.
    private static bool IsRoundAlong(BoxRadii radii, float inset)
    {
        for (int i = 0; i < 4; i++)
            if (Corner(radii, i) is { IsSquare: false } corner && (corner.X <= inset || corner.Y <= inset))
                return false;
        return true;
    }

    // Chrome draws a side that is too thin for two lines or two shades as a solid one.
    private BorderSide Drawn(BorderSide side)
    {
        float width = DeviceWidth(side.Width);
        bool isThin = side.Style switch
        {
            BorderLineStyle.Double => width < 3,
            BorderLineStyle.Groove or BorderLineStyle.Ridge => width < 2,
            _ => false,
        };
        return isThin ? side with { Style = BorderLineStyle.Solid } : side;
    }

    private static bool IsLine(BorderSide side) => side.Style is BorderLineStyle.Dashed or BorderLineStyle.Dotted;

    // A side's line drawn all around the box, along the middle of its border.
    private void PaintDashedOutline(IDrawingContext context, DisplayRect r, BoxRadii radii, BorderSide[] sides, BorderSide side)
    {
        bool dotted = side.Style == BorderLineStyle.Dotted;
        bool isRound = dotted && IsWide(side.Width);
        // Chrome sets round dots an odd number of device pixels wide half a pixel further out, where the box's edge cuts them.
        float Half(float width) => isRound ? MathF.Floor(DeviceWidth(width) / 2) / _scale : width / 2;
        BorderSide[] halves = Array.ConvertAll(sides, s => s with { Width = Half(s.Width) });
        (DisplayRect middle, BoxRadii corners) = Inset(r, radii, halves, 1);
        uint state = context.SaveState();
        if (isRound && DeviceWidth(side.Width) % 2 != 0)
            ClipTo(context, r, radii);
        using IPathBuilder path = context.CreatePath();
        AddBox(path, middle, corners);
        if (Dashes(Perimeter(middle, corners), side.Width, dotted, isClosed: true) is { } dashes)
            context.StrokePath(path, ToColor(side.Color), side.Width, dashes, lineCap: isRound ? 2 : 0);
        else
            context.StrokePath(path, ToColor(side.Color), side.Width);
        context.RestoreState(state);
    }

    private static float Perimeter(DisplayRect rect, BoxRadii radii)
    {
        float length = 2 * (rect.Width + rect.Height);
        foreach (
            PageCorner corner in (ReadOnlySpan<PageCorner>)[radii.TopLeft, radii.TopRight, radii.BottomRight, radii.BottomLeft]
        )
        {
            if (corner.IsSquare)
                continue;
            (float a, float b) = (corner.X, corner.Y);
            // Ramanujan's approximation of an ellipse's perimeter.
            length += MathF.PI / 4 * (3 * (a + b) - MathF.Sqrt((3 * a + b) * (a + 3 * b))) - a - b;
        }
        return length;
    }

    // A line's width in device pixels, by which Chrome picks its dashes, without what dividing by the scale has left.
    private float DeviceWidth(float width) => MathF.Round(width * _scale, 3);

    // Chrome draws the dots of a thinner line as squares.
    private bool IsWide(float width) => DeviceWidth(width) > 3;

    // Chrome's dashes for a line: twice as long as it is wide with gaps of its width, thrice with gaps of two widths on lines
    // thinner than 3 px, the gaps stretched or shrunk so that whole dashes fit; dots are as far apart as they are wide. Lengths
    // are in line widths, as Direct2D counts them. Null is a line too short for a gap.
    private DashStyle? Dashes(float length, float width, bool dotted, bool isClosed)
    {
        if (!(width > 0) || !float.IsFinite(length))
            return null;
        length /= width;
        if (dotted && IsWide(width))
        {
            // Two dots that touch are one line with round ends in Chrome; no gap fits between them.
            if (Math.Abs(length - 2) < 0.001f)
                return DashStyle.Solid;
            return length < 2
                ? DashStyle.Dash(0, 2)
                // A little less, so that rounding does not drop the last dot.
                : DashStyle.Dash(0, Fit(length, 1, 1, isClosed) + 1 - 0.01f / width);
        }
        (float dash, float gap) = (dotted, DeviceWidth(width) >= 3) switch
        {
            (true, _) => (1f, 1f),
            (false, true) => (2f, 1f),
            _ => (3f, 2f),
        };
        if (length <= 2 * dash)
            return null;
        float shortest = 2 * dash + (isClosed ? 2 : 1) * gap;
        if (length <= shortest)
            return DashStyle.Dash(dash * length / shortest, gap * length / shortest);
        return DashStyle.Dash(dash, dotted ? gap : Fit(length, dash, gap, isClosed));
    }

    // The gap nearest the wanted one with which whole dashes fill a line: a dash at each end, or none left over on a closed one.
    private static float Fit(float length, float dash, float gap, bool isClosed)
    {
        float fewer = MathF.Floor((isClosed ? length : length + gap) / (dash + gap));
        float Gap(float dashes) => (length - dashes * dash) / (isClosed ? dashes : dashes - 1);
        float wide = Gap(fewer);
        float narrow = Gap(fewer + 1);
        // Of two that are as near, the narrow one.
        return !(narrow > 0) || Math.Abs(wide - gap) < Math.Abs(narrow - gap) - 0.0001f ? wide : narrow;
    }

    // A dashed or dotted line, across or down. The ends of a border's thin side are filled, so that its corners show, and the
    // dots between them centred.
    private void DashedLine(
        IDrawingContext context,
        DisplayRect line,
        bool isDown,
        Color color,
        float width,
        bool dotted,
        bool fillsEnds
    )
    {
        float length = isDown ? line.Height : line.Width;
        if (!(length > 0))
            return;
        if (Dashes(length, width, dotted, isClosed: false) is not { } dashes)
        {
            Stroke(0, length, DashStyle.Solid, 0);
            return;
        }
        if (dotted && IsWide(width))
            Stroke(width / 2, Math.Max(length - width / 2, width / 2 + 0.01f), dashes, 2);
        else if (dotted && fillsEnds)
        {
            // Counted in whole device pixels, as Chrome does.
            int dot = Math.Max(1, (int)MathF.Round(width * _scale));
            int all = (int)MathF.Round(length * _scale);
            int end = dot;
            int dots = (all - 2 * dot) / (2 * dot) * (2 * dot) - dot;
            int spare = all - 2 * dot - dots;
            int gap = spare > 2 * dot ? (spare + 1) / 2 : spare / 2;
            // Chrome then has one dot fewer at 3 px, and longer ends.
            if (dot == 3 && spare == 3)
                (end, dots, gap) = (4, dots - 6, 3);
            Stroke(0, end / _scale, DashStyle.Solid, 0);
            if (dots > 0)
            {
                float unit = dot / (width * _scale);
                Stroke((end + gap) / _scale, (end + gap + dots) / _scale, DashStyle.Dash(unit, unit), 0);
            }
            Stroke((all - end) / _scale, all / _scale, DashStyle.Solid, 0);
        }
        else
            Stroke(0, length, dashes, 0);

        void Stroke(float from, float to, DashStyle style, int cap)
        {
            using IPathBuilder path = context.CreatePath();
            path.MoveTo(isDown ? line.X : line.X + from, isDown ? line.Y + from : line.Y);
            path.LineTo(isDown ? line.X : line.X + to, isDown ? line.Y + to : line.Y);
            context.StrokePath(path, color, width, style, lineCap: cap);
        }
    }

    // A dashed or dotted side with square corners, from one corner of the box to the next whatever the sides beside it, as
    // Chrome draws it; a clip ends it on a mitre.
    private void PaintLine(IDrawingContext context, DisplayRect r, BorderSide s, int side)
    {
        float half = s.Width / 2;
        (DisplayRect line, bool isDown) = side switch
        {
            0 => (new DisplayRect(r.X, r.Y + half, r.Width, 0), false),
            1 => (new DisplayRect(r.Right - half, r.Y, 0, r.Height), true),
            2 => (new DisplayRect(r.X, r.Bottom - half, r.Width, 0), false),
            _ => (new DisplayRect(r.X + half, r.Y, 0, r.Height), true),
        };
        DashedLine(context, line, isDown, ToColor(s.Color), s.Width, s.Style == BorderLineStyle.Dotted, fillsEnds: true);
    }

    // The colours of a side that is neither dashed nor dotted, between fractions of its width from the outer edge in. The
    // stripes are whole device pixels wide.
    private (float From, float To, Color Color)[] Stripes(BorderSide s, int side, bool isRound)
    {
        Color color = ToColor(s.Color);
        bool topLeft = side is 0 or 3;
        int width = (int)MathF.Round(s.Width * _scale);
        switch (s.Style)
        {
            case BorderLineStyle.Double:
                float line = (width + 1) / 3 / (float)width;
                return [(0, line, color), (1 - line, 1, color)];
            case BorderLineStyle.Groove or BorderLineStyle.Ridge:
                bool outerDark = (s.Style == BorderLineStyle.Groove) == topLeft;
                // Chrome gives an odd pixel to the upper or left half, and to the inner one on a box with round corners.
                float half = (topLeft && !isRound ? width + 1 : width) / 2 / (float)width;
                // Around a corner the page would show between the halves, so there the outer one goes on under the inner one.
                float end = isRound ? 1 : half;
                return [(0, end, Bevelled(s.Color, outerDark)), (half, 1, Bevelled(s.Color, !outerDark))];
            case BorderLineStyle.Inset or BorderLineStyle.Outset:
                bool darkSide = (s.Style == BorderLineStyle.Inset) == topLeft;
                return [(0, 1, Bevelled(s.Color, darkSide))];
            default:
                return [(0, 1, color)];
        }
    }

    // Chromium's shades for the halves of groove, ridge, inset and outset borders (box_border_painter.cc): a step darker and a
    // step lighter than the colour, one and two lighter where it is nearly black, and itself where it is nearly white.
    private static Color Bevelled(DisplayColor color, bool isDark)
    {
        double luminance = ColorHelper.GetLuminance(ToColor(color));
        DisplayColor shade =
            luminance <= 0.014443844 ? Shaded(isDark ? color : Shaded(color, 0.33f), 0.33f)
            : isDark ? Shaded(color, -0.33f)
            : luminance > 0.83077 ? color
            : Shaded(color, 0.33f);
        return ToColor(shade);
    }

    private static DisplayColor Shaded(DisplayColor color, float by)
    {
        float v = Math.Max(color.R, Math.Max(color.G, color.B));
        if (v <= 0)
            return by < 0 ? color : new DisplayColor(0x54 / 255f, 0x54 / 255f, 0x54 / 255f, color.A);
        float multiplier = Math.Clamp(v + by, 0, 1) / v;
        return new DisplayColor(color.R * multiplier, color.G * multiplier, color.B * multiplier, color.A);
    }

    // Text decorations and list markers.

    private void PaintDecoration(IDrawingContext context, DecorationItem decoration)
    {
        DisplayRect line = decoration.Bounds;
        List<(float From, float To)> parts = PartsOf(decoration);
        for (int s = decoration.Shadows.Count - 1; s >= 0; s--)
        {
            TextShadow shadow = decoration.Shadows[s];
            Color color = ToColor(shadow.Color);
            float deviation = shadow.Blur / 2;
            if (color.A == 0 || deviation > ScatteredShadow.MostDeviation)
                continue;
            DisplayRect moved = line with { X = line.X + shadow.OffsetX, Y = Snap(line.Y) + shadow.OffsetY };
            // The blur of a text's shadow, which under a tenth of a pixel does not show, made of faint copies of the line.
            if (!(deviation * _scale > 0.1f))
            {
                DrawParts(context, moved, line.X, parts, decoration.Style, color);
                continue;
            }
            (int copies, Color faint) = ScatteredShadow.Copies(color, deviation);
            for (int i = 0; i < copies; i++)
            {
                (float dx, float dy) = ScatteredShadow.Scattered(i, copies, deviation);
                DrawParts(context, moved with { X = moved.X + dx, Y = moved.Y + dy }, line.X, parts, decoration.Style, faint);
            }
        }
        DrawParts(context, line with { Y = Snap(line.Y) }, line.X, parts, decoration.Style, ToColor(decoration.Color));
    }

    // Draws the parts of a line, given as they are where the line starts at an x of its own.
    private void DrawParts(
        IDrawingContext context,
        DisplayRect line,
        float own,
        List<(float From, float To)> parts,
        DecorationLineStyle style,
        Color color
    )
    {
        float moved = line.X - own;
        if (parts.Count == 0)
            return;
        if (style is DecorationLineStyle.Solid or DecorationLineStyle.Double)
        {
            foreach ((float from, float to) in parts)
                DrawDecoration(context, line with { X = from + moved, Width = to - from }, style, color);
            return;
        }
        if (parts.Count == 1 && parts[0].From == own && parts[0].To == own + line.Width)
        {
            DrawDecoration(context, line, style, color);
            return;
        }
        // The dots, dashes and waves go on under the letters.
        uint state = context.SaveState();
        using (IPathBuilder path = context.CreatePath())
        {
            float reach = 4 * line.Height + 2;
            foreach ((float from, float to) in parts)
                AddBox(path, new DisplayRect(from + moved, line.Y - reach, to - from, line.Height + 2 * reach), default);
            context.SetClipPath(path);
        }
        DrawDecoration(context, line, style, color);
        context.RestoreState(state);
    }

    private void DrawDecoration(IDrawingContext context, DisplayRect r, DecorationLineStyle style, Color color)
    {
        float middle = r.Y + r.Height / 2;
        switch (style)
        {
            case DecorationLineStyle.Double:
                context.FillRectangle(r.X, r.Y, r.Width, r.Height, color);
                context.FillRectangle(r.X, r.Y + 2 * r.Height, r.Width, r.Height, color);
                break;
            case DecorationLineStyle.Dotted or DecorationLineStyle.Dashed:
                bool dotted = style == DecorationLineStyle.Dotted;
                DashedLine(context, new DisplayRect(r.X, middle, r.Width, 0), false, color, r.Height, dotted, fillsEnds: false);
                break;
            case DecorationLineStyle.Wavy:
                float amplitude = Math.Max(1, r.Height);
                float half = Math.Max(2, r.Height * 3);
                using (IPathBuilder path = context.CreatePath())
                {
                    path.MoveTo(r.X, middle);
                    float x = r.X;
                    for (int i = 0; x < r.Right && i < 100_000; i++, x += half)
                    {
                        float peak = i % 2 == 0 ? middle - amplitude : middle + amplitude;
                        path.BezierTo(x + half / 3, peak, x + half * 2 / 3, peak, x + half, middle);
                    }
                    context.StrokePath(path, color, r.Height);
                }
                break;
            default:
                context.FillRectangle(r.X, r.Y, r.Width, r.Height, color);
                break;
        }
    }

    private void PaintMarker(IDrawingContext context, MarkerItem marker)
    {
        DisplayRect r = Snap(marker.Bounds);
        Color color = ToColor(marker.Color);
        switch (marker.Shape)
        {
            case MarkerShape.Disc:
                context.FillEllipse(r.X, r.Y, r.Width, r.Height, color);
                break;
            case MarkerShape.Circle:
                float stroke = Math.Max(1, r.Width / 8);
                context.DrawEllipse(r.X + stroke / 2, r.Y + stroke / 2, r.Width - stroke, r.Height - stroke, color, stroke);
                break;
            case MarkerShape.Square:
                context.FillRectangle(r.X, r.Y, r.Width, r.Height, color);
                break;
            default:
                // Chrome's triangles, at fractional pixels.
                DisplayRect box = marker.Bounds;
                using (IPathBuilder path = context.CreatePath())
                {
                    if (marker.Shape == MarkerShape.DisclosureOpen)
                    {
                        path.MoveTo(box.X, box.Y + box.Height * 0.07f);
                        path.LineTo(box.Right, box.Y + box.Height * 0.07f);
                        path.LineTo(box.X + box.Width / 2, box.Y + box.Height * 0.93f);
                    }
                    else if (marker.Shape == MarkerShape.DisclosureClosedLeft)
                    {
                        path.MoveTo(box.Right, box.Y);
                        path.LineTo(box.Right - box.Width * 0.86f, box.Y + box.Height / 2);
                        path.LineTo(box.Right, box.Bottom);
                    }
                    else
                    {
                        path.MoveTo(box.X, box.Y);
                        path.LineTo(box.X + box.Width * 0.86f, box.Y + box.Height / 2);
                        path.LineTo(box.X, box.Bottom);
                    }
                    path.CloseFigure();
                    context.FillPath(path, color);
                }
                break;
        }
    }

    internal static Color ToColor(DisplayColor color)
    {
        static byte Byte(float value) => (byte)MathF.Round(Math.Clamp(float.IsNaN(value) ? 0 : value, 0, 1) * 255);
        return new Color(Byte(color.R), Byte(color.G), Byte(color.B), Byte(color.A));
    }
}
