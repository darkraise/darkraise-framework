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
// skipped while no transform is open. Shaped runs, image uploads and gradient rasters are cached for the frames that
// keep drawing them and dropped the frame after they are not drawn. Used on the thread that paints.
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
    private DisplayRect _cull;
    private bool _culling;

    // A scroll container's group can open more than once in a frame (CSS painting order passes over it for blocks,
    // inline content and layers); its bars are drawn over its last one only.
    private readonly Dictionary<HtmlElement, int> _lastScrollGroup = new(ReferenceEqualityComparer.Instance);

    private readonly record struct Group(uint State, PushScrollItem? Scroll, bool Opacity, DisplayRect Cull, bool Culling);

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
        float zoom = options.Zoom > 0 && float.IsFinite(options.Zoom) ? options.Zoom : 1;
        _scale = zoom * (options.DeviceScale > 0 && float.IsFinite(options.DeviceScale) ? options.DeviceScale : 1);
        _darkPage = list.UsesDarkScheme;
        _shaper = context as IShapedTextContext;
        // The page keeps drawing a placeholder until something is typed over it.
        _edited = list.Items.OfType<FormFieldItem>().Any(field => field.Element == options.Edited && field.IsPlaceholder)
            ? null
            : options.Edited;
        _cull = new DisplayRect(0, 0, list.Width, list.Height);
        _culling = true;
        uint outer = context.SaveState();
        try
        {
            // Inside the transform in force: IDrawingContext.Scale applies outside it and would scale the control's position.
            context.MultiplyTransform(Matrix3x2.CreateScale(zoom));
            var groups = new Stack<Group>();
            FindLastScrollGroups(list);
            for (int i = 0; i < list.Items.Count; i++)
                PaintItem(context, list.Items[i], i, images, groups, options, zoom);
            while (groups.Count > 0)
                EndGroup(context, groups.Pop(), options, zoom);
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
            context.RestoreState(outer);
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
            case DecorationItem decoration when Visible(decoration.Bounds):
                PaintDecoration(context, decoration);
                break;
            case MarkerItem marker when Visible(marker.Bounds):
                PaintMarker(context, marker);
                break;
            case FormFieldItem field when Visible(field.Bounds):
                PaintField(context, field);
                break;
            case PushClipItem clip:
                groups.Push(new Group(context.SaveState(), null, false, _cull, _culling));
                ClipTo(context, Snap(clip.Bounds), clip.Radii);
                Narrow(clip.Bounds);
                break;
            case PushScrollItem scroll:
                bool last = scroll.Element is null || _lastScrollGroup[scroll.Element] == index;
                groups.Push(new Group(context.SaveState(), last ? scroll : null, false, _cull, _culling));
                ClipTo(context, Snap(scroll.Viewport), scroll.Radii);
                Narrow(scroll.Viewport);
                break;
            case PushOpacityItem opacity:
                groups.Push(new Group(context.SaveState(), null, true, _cull, _culling));
                context.PushOpacity(Math.Clamp(opacity.Opacity, 0, 1));
                break;
            case PushTransformItem transform:
                groups.Push(new Group(context.SaveState(), null, false, _cull, _culling));
                context.MultiplyTransform(transform.Transform);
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
        context.RestoreState(group.State);
        _cull = group.Cull;
        _culling = group.Culling;
    }

    private bool Visible(DisplayRect rect) =>
        !_culling
        || (rect.X < _cull.Right && rect.Right > _cull.X && rect.Y < _cull.Bottom && rect.Bottom > _cull.Y)
        // A zero-width or zero-height item (a hairline) still counts when it lies on the area.
        || (
            (rect.Width == 0 || rect.Height == 0)
            && rect.X <= _cull.Right
            && rect.Right >= _cull.X
            && rect.Y <= _cull.Bottom
            && rect.Bottom >= _cull.Y
        );

    // A position on the nearest device pixel, as Chrome paints boxes and text baselines; the page's origin is on one.
    private float Snap(float value) => MathF.Floor(value * _scale + 0.5f) / _scale;

    private DisplayRect Snap(DisplayRect rect)
    {
        float x = Snap(rect.X);
        float y = Snap(rect.Y);
        return new DisplayRect(x, y, Snap(rect.Right) - x, Snap(rect.Bottom) - y);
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

    private static void ClipTo(IDrawingContext context, DisplayRect rect, BoxRadii radii)
    {
        if (radii.IsSquare)
            context.SetClip(rect.X, rect.Y, rect.Width, rect.Height, aliased: false);
        else if (Circular(radii) is { } corners)
            context.SetClipRoundedRect(rect.X, rect.Y, rect.Width, rect.Height, corners);
        else
        {
            using IPathBuilder path = context.CreatePath();
            AddBox(path, rect, radii);
            context.SetClipPath(path);
        }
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

    private static BoxRadii Shrink(BoxRadii radii, float by)
    {
        static PageCorner Less(PageCorner corner, float by) => new(Math.Max(0, corner.X - by), Math.Max(0, corner.Y - by));
        return new BoxRadii(
            Less(radii.TopLeft, by),
            Less(radii.TopRight, by),
            Less(radii.BottomRight, by),
            Less(radii.BottomLeft, by)
        );
    }

    private void PaintBorder(IDrawingContext context, BorderItem border)
    {
        DisplayRect r = Snap(border.Bounds);
        BorderSide top = border.Top;
        if (
            top.IsVisible
            && top.Style == BorderLineStyle.Solid
            && top == border.Right
            && top == border.Bottom
            && top == border.Left
        )
        {
            Color color = ToColor(top.Color);
            float width = top.Width;
            if (border.Radii.IsSquare)
                context.DrawRectangle(r.X, r.Y, r.Width, r.Height, color, width);
            else if (Circular(border.Radii) is { } corners)
                context.DrawRoundedRect(r.X, r.Y, r.Width, r.Height, corners, color, width);
            else
            {
                float half = width / 2;
                using IPathBuilder path = context.CreatePath();
                var inner = new DisplayRect(r.X + half, r.Y + half, Math.Max(0, r.Width - width), Math.Max(0, r.Height - width));
                AddBox(path, inner, Shrink(border.Radii, half));
                context.StrokePath(path, color, width);
            }
            return;
        }
        uint state = context.SaveState();
        if (!border.Radii.IsSquare)
            ClipTo(context, r, border.Radii);
        BorderSide[] sides = [border.Top, border.Right, border.Bottom, border.Left];
        for (int side = 0; side < 4; side++)
            if (sides[side].IsVisible)
                PaintSide(context, r, sides, side);
        context.RestoreState(state);
    }

    // One side of a border: its band between fractions f0 and f1 of its width runs from the outer edge in, and meets the
    // adjacent sides on the diagonals of the corners.
    private static void PaintSide(IDrawingContext context, DisplayRect r, BorderSide[] sides, int side)
    {
        BorderSide s = sides[side];
        Color color = ToColor(s.Color);
        bool topLeft = side is 0 or 3;
        switch (s.Style)
        {
            case BorderLineStyle.Dashed or BorderLineStyle.Dotted:
                ((float X, float Y) start, (float X, float Y) end) = Edge(r, sides, side, 0.5f);
                if (s.Style == BorderLineStyle.Dashed)
                    context.DrawLine(start.X, start.Y, end.X, end.Y, color, s.Width, DashStyle.Dash(3, 3));
                else
                {
                    using IPathBuilder path = context.CreatePath();
                    path.MoveTo(start.X, start.Y);
                    path.LineTo(end.X, end.Y);
                    context.StrokePath(path, color, s.Width, DashStyle.Dash(0, 2), lineCap: 2);
                }
                break;
            case BorderLineStyle.Double when s.Width >= 3:
                Band(context, r, sides, side, 0, 1 / 3f, color);
                Band(context, r, sides, side, 2 / 3f, 1, color);
                break;
            case BorderLineStyle.Groove or BorderLineStyle.Ridge:
                Color dark = ToColor(Dark(s.Color));
                bool outerDark = (s.Style == BorderLineStyle.Groove) == topLeft;
                Band(context, r, sides, side, 0, 0.5f, outerDark ? dark : color);
                Band(context, r, sides, side, 0.5f, 1, outerDark ? color : dark);
                break;
            case BorderLineStyle.Inset or BorderLineStyle.Outset:
                bool darkSide = (s.Style == BorderLineStyle.Inset) == topLeft;
                Band(context, r, sides, side, 0, 1, darkSide ? ToColor(Dark(s.Color)) : color);
                break;
            default:
                Band(context, r, sides, side, 0, 1, color);
                break;
        }
    }

    private static void Band(
        IDrawingContext context,
        DisplayRect r,
        BorderSide[] sides,
        int side,
        float f0,
        float f1,
        Color color
    )
    {
        ((float X, float Y) a, (float X, float Y) b) = Edge(r, sides, side, f0);
        ((float X, float Y) c, (float X, float Y) d) = Edge(r, sides, side, f1);
        using IPathBuilder path = context.CreatePath();
        path.MoveTo(a.X, a.Y);
        path.LineTo(b.X, b.Y);
        path.LineTo(d.X, d.Y);
        path.LineTo(c.X, c.Y);
        path.CloseFigure();
        context.FillPath(path, color);
    }

    // The line a fraction f of a side's width in from the outer edge, from its start corner to its end corner (clockwise).
    private static ((float X, float Y) Start, (float X, float Y) End) Edge(DisplayRect r, BorderSide[] sides, int side, float f)
    {
        float t = sides[0].IsVisible ? sides[0].Width * f : 0;
        float right = sides[1].IsVisible ? sides[1].Width * f : 0;
        float b = sides[2].IsVisible ? sides[2].Width * f : 0;
        float l = sides[3].IsVisible ? sides[3].Width * f : 0;
        return side switch
        {
            0 => ((r.X + l, r.Y + t), (r.Right - right, r.Y + t)),
            1 => ((r.Right - right, r.Y + t), (r.Right - right, r.Bottom - b)),
            2 => ((r.Right - right, r.Bottom - b), (r.X + l, r.Bottom - b)),
            _ => ((r.X + l, r.Bottom - b), (r.X + l, r.Y + t)),
        };
    }

    // Chrome's darker shade for the dark halves of groove, ridge, inset and outset borders.
    private static DisplayColor Dark(DisplayColor color)
    {
        float v = Math.Max(color.R, Math.Max(color.G, color.B));
        if (v <= 0)
            return new DisplayColor(0x54 / 255f, 0x54 / 255f, 0x54 / 255f, color.A);
        float multiplier = Math.Max(0, (v - 0.33f) / v);
        return new DisplayColor(color.R * multiplier, color.G * multiplier, color.B * multiplier, color.A);
    }

    private void PaintShadow(IDrawingContext context, BoxShadowItem shadow)
    {
        if (shadow.Color.IsTransparent)
            return;
        DisplayRect r = Snap(shadow.Bounds);
        float reach = Math.Abs(shadow.OffsetX) + Math.Abs(shadow.OffsetY) + 2 * shadow.Blur + Math.Max(0, shadow.Spread);
        if (!Visible(new DisplayRect(r.X - reach, r.Y - reach, r.Width + 2 * reach, r.Height + 2 * reach)))
            return;
        context.DrawBoxShadow(
            r.X,
            r.Y,
            r.Width,
            r.Height,
            shadow.Radii.TopLeft.IsSquare ? 0 : shadow.Radii.TopLeft.X,
            new BoxShadow(shadow.OffsetX, shadow.OffsetY, shadow.Blur, shadow.Spread, ToColor(shadow.Color), shadow.IsInset)
        );
    }

    // Text decorations and list markers.

    private void PaintDecoration(IDrawingContext context, DecorationItem decoration)
    {
        DisplayRect r = decoration.Bounds with { Y = Snap(decoration.Bounds.Y) };
        Color color = ToColor(decoration.Color);
        float middle = r.Y + r.Height / 2;
        switch (decoration.Style)
        {
            case DecorationLineStyle.Double:
                context.FillRectangle(r.X, r.Y, r.Width, r.Height, color);
                context.FillRectangle(r.X, r.Y + 2 * r.Height, r.Width, r.Height, color);
                break;
            case DecorationLineStyle.Dotted:
                context.DrawLine(r.X, middle, r.Right, middle, color, r.Height, DashStyle.Dash(1, 1));
                break;
            case DecorationLineStyle.Dashed:
                context.DrawLine(r.X, middle, r.Right, middle, color, r.Height, DashStyle.Dash(3, 3));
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
