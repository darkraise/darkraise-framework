using System.Globalization;
using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;
using Darkraise.Layout.Painting;

namespace Darkraise.Documents.Rendering;

// Boxes, borders, shadows, list marks and form fields.
internal sealed partial class PagePainter
{
    private static readonly DisplayColor FieldBorder = new(0.46f, 0.46f, 0.46f, 1);
    private static readonly DisplayColor TrackFill = new(0.94f, 0.94f, 0.94f, 1);
    private static readonly DisplayColor White = new(1, 1, 1, 1);

    private static GraphicsPath BoxOf(DisplayRect rect, BoxRadii radii)
    {
        var path = new PathBuilder();
        AddBox(path, rect, radii);
        return path.ToPath();
    }

    private static GraphicsPath PathOf(DisplayShape shape)
    {
        var path = new PathBuilder();
        foreach (IReadOnlyList<Vector2> outline in shape.Outlines)
        {
            for (int i = 0; i < outline.Count; i++)
                if (i == 0)
                    path.MoveTo(outline[i].X, outline[i].Y);
                else
                    path.LineTo(outline[i].X, outline[i].Y);
            path.Close();
        }
        return path.ToPath();
    }

    private static void AddBox(PathBuilder path, DisplayRect r, BoxRadii radii)
    {
        if (radii.IsSquare)
        {
            path.AddRectangle(ToRect(r));
            return;
        }

        path.MoveTo(r.X + X(radii.TopLeft), r.Y).LineTo(r.Right - X(radii.TopRight), r.Y);
        Turn(radii.TopRight, r.Right, r.Y + Y(radii.TopRight));
        path.LineTo(r.Right, r.Bottom - Y(radii.BottomRight));
        Turn(radii.BottomRight, r.Right - X(radii.BottomRight), r.Bottom);
        path.LineTo(r.X + X(radii.BottomLeft), r.Bottom);
        Turn(radii.BottomLeft, r.X, r.Bottom - Y(radii.BottomLeft));
        path.LineTo(r.X, r.Y + Y(radii.TopLeft));
        Turn(radii.TopLeft, r.X + X(radii.TopLeft), r.Y);
        path.Close();

        static float X(CornerRadius corner) => corner.IsSquare ? 0 : corner.X;
        static float Y(CornerRadius corner) => corner.IsSquare ? 0 : corner.Y;

        void Turn(CornerRadius corner, float x, float y)
        {
            if (!corner.IsSquare)
                path.ArcTo(corner.X, corner.Y, 0, largeArc: false, clockwise: true, x, y);
        }
    }

    private static (DisplayRect Rect, BoxRadii Radii) Inset(DisplayRect r, BoxRadii radii, BorderSide[] sides, float part)
    {
        float top = sides[0].Width * part,
            right = sides[1].Width * part,
            bottom = sides[2].Width * part,
            left = sides[3].Width * part;
        return (
            new DisplayRect(r.X + left, r.Y + top, Math.Max(0, r.Width - left - right), Math.Max(0, r.Height - top - bottom)),
            radii.IsSquare ? default : radii.Shrink(top, right, bottom, left)
        );
    }

    private void PaintBorder(BorderItem border)
    {
        BorderSide[] sides = [border.Top, border.Right, border.Bottom, border.Left];
        BorderSide[] wide = Array.FindAll(sides, side => side.Width > 0);
        if (!Array.Exists(wide, side => side.IsVisible))
            return;
        BorderSide first = wide[0];
        bool isLine = first.Style is BorderLineStyle.Dashed or BorderLineStyle.Dotted;
        bool isShaded = first.Style is >= BorderLineStyle.Groove;
        // In one shape, since the mitres between sides of one colour would show as seams.
        if (!isLine && !isShaded && Array.TrueForAll(wide, side => side.Style == first.Style && side.Color == first.Color))
        {
            foreach ((float from, float to, DisplayColor color) in Stripes(first, 0))
                FillRing(border.Bounds, border.Radii, sides, from, to, color);
            return;
        }

        if (isLine && !border.Radii.IsSquare && wide.Length == 4 && Array.TrueForAll(wide, side => side == first))
        {
            (DisplayRect middle, BoxRadii radii) = Inset(border.Bounds, border.Radii, sides, 0.5f);
            StrokeDashed(BoxOf(middle, radii), first, 2 * (middle.Width + middle.Height));
            return;
        }

        for (int side = 0; side < 4; side++)
            if (sides[side].IsVisible)
                PaintSide(border.Bounds, border.Radii, sides, side);
    }

    private void PaintSide(DisplayRect r, BoxRadii radii, BorderSide[] sides, int side)
    {
        BorderSide own = sides[side];
        bool isAlone = sides[(side + 1) % 4].Width <= 0 && sides[(side + 3) % 4].Width <= 0 && radii.IsSquare;
        if (!isAlone)
        {
            _surface.Save();
            _surface.Clip(MitreOf(r, radii, sides, side));
        }

        if (own.Style is BorderLineStyle.Dashed or BorderLineStyle.Dotted)
        {
            double half = own.Width / 2;
            (PointD from, PointD to) = side switch
            {
                0 => (new PointD(r.X, r.Y + half), new PointD(r.Right, r.Y + half)),
                1 => (new PointD(r.Right - half, r.Y), new PointD(r.Right - half, r.Bottom)),
                2 => (new PointD(r.X, r.Bottom - half), new PointD(r.Right, r.Bottom - half)),
                _ => (new PointD(r.X + half, r.Y), new PointD(r.X + half, r.Bottom)),
            };
            if (radii.IsSquare)
                DashedLine(from, to, own.Width, own.Style == BorderLineStyle.Dotted, PaintOf(own.Color));
            else
            {
                (DisplayRect middle, BoxRadii corners) = Inset(r, radii, sides, 0.5f);
                StrokeDashed(BoxOf(middle, corners), own, 2 * (middle.Width + middle.Height));
            }
        }
        else
            foreach ((float from, float to, DisplayColor color) in Stripes(own, side))
                FillRing(r, radii, sides, from, to, color);
        if (!isAlone)
            _surface.Restore();
    }

    // The part of the box a side is drawn in: out to the box's corners, in along the lines where it meets those beside it.
    private static GraphicsPath MitreOf(DisplayRect r, BoxRadii radii, BorderSide[] sides, int side)
    {
        CornerRadius[] corners = [radii.TopLeft, radii.TopRight, radii.BottomRight, radii.BottomLeft];
        PointD[] outer = [new(r.X, r.Y), new(r.Right, r.Y), new(r.Right, r.Bottom), new(r.X, r.Bottom)];
        PointD[] inner = new PointD[4];
        for (int corner = 0; corner < 4; corner++)
        {
            double across = sides[corner is 0 or 3 ? 3 : 1].Width,
                down = sides[corner is 0 or 1 ? 0 : 2].Width,
                times = 1;
            // Past a round corner the line goes on to where the sides are straight.
            if (!corners[corner].IsSquare && across > 0 && down > 0)
                times = Math.Max(1, Math.Max(corners[corner].X / across, corners[corner].Y / down));
            times = Math.Min(times, Math.Min(across > 0 ? r.Width / 2 / across : times, down > 0 ? r.Height / 2 / down : times));
            inner[corner] = new PointD(
                outer[corner].X + (corner is 0 or 3 ? across : -across) * times,
                outer[corner].Y + (corner is 0 or 1 ? down : -down) * times
            );
        }

        int next = (side + 1) % 4;
        return new PathBuilder()
            .MoveTo(outer[side].X, outer[side].Y)
            .LineTo(outer[next].X, outer[next].Y)
            .LineTo(inner[next].X, inner[next].Y)
            .LineTo(inner[side].X, inner[side].Y)
            .Close()
            .ToPath();
    }

    private void FillRing(DisplayRect r, BoxRadii radii, BorderSide[] sides, float from, float to, DisplayColor color)
    {
        if (color.IsTransparent)
            return;
        (DisplayRect outer, BoxRadii outerRadii) = Inset(r, radii, sides, from);
        (DisplayRect inner, BoxRadii innerRadii) = Inset(r, radii, sides, to);
        var path = new PathBuilder();
        AddBox(path, outer, outerRadii);
        if (!inner.IsEmpty)
            AddBox(path, inner, innerRadii);
        _surface.Fill(path.ToPath(), PaintOf(color), FillRule.EvenOdd);
    }

    // The colours of a side between fractions of its width from the outer edge in.
    private static (float From, float To, DisplayColor Color)[] Stripes(BorderSide side, int at)
    {
        bool isTopLeft = at is 0 or 3;
        return side.Style switch
        {
            BorderLineStyle.Double when side.Width >= 2 => [(0, 1 / 3f, side.Color), (2 / 3f, 1, side.Color)],
            BorderLineStyle.Groove or BorderLineStyle.Ridge when side.Width >= 2 =>
            [
                (0, 0.5f, Bevelled(side.Color, (side.Style == BorderLineStyle.Groove) == isTopLeft)),
                (0.5f, 1, Bevelled(side.Color, (side.Style == BorderLineStyle.Groove) != isTopLeft)),
            ],
            BorderLineStyle.Inset or BorderLineStyle.Outset =>
            [
                (0, 1, Bevelled(side.Color, (side.Style == BorderLineStyle.Inset) == isTopLeft)),
            ],
            _ => [(0, 1, side.Color)],
        };
    }

    // A step darker or lighter than the colour, as Chromium's; nearly black ones are made lighter for both.
    private static DisplayColor Bevelled(DisplayColor color, bool isDark)
    {
        float brightest = Math.Max(color.R, Math.Max(color.G, color.B));
        if (brightest <= 0.12f)
            return isDark ? new DisplayColor(0.33f, 0.33f, 0.33f, color.A) : new DisplayColor(0.66f, 0.66f, 0.66f, color.A);
        float times =
            Math.Clamp(
                brightest
                    + (
                        isDark ? -0.33f
                        : brightest > 0.9f ? 0
                        : 0.33f
                    ),
                0,
                1
            ) / brightest;
        return new DisplayColor(color.R * times, color.G * times, color.B * times, color.A);
    }

    private void DashedLine(PointD from, PointD to, double width, bool isDotted, Paint paint)
    {
        double length = Math.Abs(to.X - from.X) + Math.Abs(to.Y - from.Y);
        if (!(length > 0) || !(width > 0))
            return;
        bool isRound = isDotted && width > 3;
        if (isRound && length > width)
        {
            // Round dots lie within the line's ends.
            double part = width / 2 / length;
            (from, to) = (Between(part), Between(1 - part));
            length -= width;
        }

        _surface.Stroke(
            new PathBuilder().MoveTo(from.X, from.Y).LineTo(to.X, to.Y).ToPath(),
            PenOf(width, length, isDotted, isClosed: false),
            paint
        );

        PointD Between(double at) => new(from.X + (to.X - from.X) * at, from.Y + (to.Y - from.Y) * at);
    }

    private void StrokeDashed(GraphicsPath path, BorderSide side, double length) =>
        _surface.Stroke(
            path,
            PenOf(side.Width, length, side.Style == BorderLineStyle.Dotted, isClosed: true),
            PaintOf(side.Color)
        );

    // Browsers' dashes: twice as long as the line is wide with gaps of its width, thrice with gaps of two widths on thin lines;
    // the gaps are changed so that whole dashes fit.
    private static Stroke PenOf(double width, double length, bool isDotted, bool isClosed)
    {
        bool isRound = isDotted && width > 3;
        double dash = isRound ? 0
            : isDotted ? width
            : width >= 3 ? 2 * width
            : 3 * width,
            gap = isRound || (!isDotted && width < 3) ? 2 * width : width;
        double count = Math.Round((isClosed ? length : length + gap) / (dash + gap)),
            gaps = isClosed ? count : count - 1;
        if (gaps < 1 || (length - count * dash) / gaps is not (> 0) and var _)
            return new Stroke(width) { Cap = isRound ? LineCap.Round : LineCap.Butt };
        return new Stroke(width)
        {
            Cap = isRound ? LineCap.Round : LineCap.Butt,
            // A little less, so that rounding does not drop the last one.
            Dashes = [dash, (length - count * dash) / gaps * 0.9999],
        };
    }

    // Shadows.

    private static DisplayRect Cast(BoxShadowItem shadow)
    {
        float spread = shadow.IsInset ? -shadow.Spread : shadow.Spread;
        DisplayRect box = shadow.Bounds;
        return new DisplayRect(
            box.X + shadow.OffsetX - spread,
            box.Y + shadow.OffsetY - spread,
            Math.Max(0, box.Width + 2 * spread),
            Math.Max(0, box.Height + 2 * spread)
        );
    }

    private static DisplayRect ReachOf(BoxShadowItem shadow) =>
        shadow.IsInset ? shadow.Bounds : Grown(Cast(shadow), 1.5f * shadow.Blur + 1);

    private void PaintShadow(BoxShadowItem shadow)
    {
        DisplayRect box = shadow.Bounds,
            cast = Cast(shadow);
        _surface.Save();
        if (shadow.IsInset)
            _surface.Clip(BoxOf(box, shadow.Radii));
        else
        {
            // The box itself is not drawn on.
            DisplayRect all = LayerBounds.Union(Grown(ReachOf(shadow), 1), Grown(box, 1));
            var around = new PathBuilder().AddRectangle(ToRect(all));
            AddBox(around, box, shadow.Radii);
            _surface.Clip(around.ToPath(), FillRule.EvenOdd);
        }

        if (shadow.Blur > 0.05f)
        {
            DisplayRect near = NearPage(shadow);
            foreach (
                ShadowPart part in ShadowRasterizer.Rasterize(ShadowShape.Of(shadow, near, _scale, isWhole: true)).PartsFor(near)
            )
                DrawPixels(part.Pixels, part.Width, part.Height, part.Bounds);
        }
        else
        {
            float spread = shadow.IsInset ? -shadow.Spread : shadow.Spread;
            BoxRadii radii = ShadowShape.Spreading(shadow.Radii, box.Width, box.Height, spread);
            var shape = new PathBuilder();
            if (shadow.IsInset)
                shape.AddRectangle(ToRect(Grown(box, 1)));
            if (!cast.IsEmpty)
                AddBox(shape, cast, radii);
            _surface.Fill(shape.ToPath(), PaintOf(shadow.Color), FillRule.EvenOdd);
        }

        _surface.Restore();
    }

    // The box without what is so far from the page that its edges and corners there change nothing on it. A box can go over
    // many pages, and its shadow is made for each.
    private DisplayRect NearPage(BoxShadowItem shadow)
    {
        BoxRadii radii = shadow.Radii;
        float corner = new[] { radii.TopLeft, radii.TopRight, radii.BottomRight, radii.BottomLeft }.Max(one =>
            Math.Max(one.X, one.Y)
        );
        float reach =
            1.5f * shadow.Blur
            + Math.Abs(shadow.Spread)
            + Math.Max(Math.Abs(shadow.OffsetX), Math.Abs(shadow.OffsetY))
            + 4 * corner
            + 2;
        DisplayRect box = shadow.Bounds,
            near = Common(box, Grown(SeenOf(Grown(box, reach)), reach));
        // Cut where pixels end, so that they are the same as those of the whole box.
        float x = box.X + MathF.Floor((near.X - box.X) * _scale) / _scale,
            y = box.Y + MathF.Floor((near.Y - box.Y) * _scale) / _scale;
        return new DisplayRect(
            x,
            y,
            Math.Min(box.Right - x, MathF.Ceiling((near.Right - x) * _scale) / _scale),
            Math.Min(box.Bottom - y, MathF.Ceiling((near.Bottom - y) * _scale) / _scale)
        );
    }

    private void DrawPixels(byte[] pixels, int width, int height, DisplayRect place)
    {
        if (place.IsEmpty)
            return;
        using PixelBuffer image = PixelBuffer.Wrap(pixels, width, height, SvgDocument.PixelFormat, 4 * width);
        _surface.Fill(
            GraphicsPath.Rectangle(ToRect(place)),
            new ImagePaint(image, TileMode.None, TileMode.None, ImageSampling.Linear).WithMatrix(
                new Matrix3x2D((double)place.Width / width, 0, 0, (double)place.Height / height, place.X, place.Y)
            )
        );
    }

    // List marks and form fields.

    private void PaintMarker(MarkerItem marker)
    {
        DisplayRect r = marker.Bounds;
        Paint paint = PaintOf(marker.Color);
        switch (marker.Shape)
        {
            case MarkerShape.Disc:
                _surface.Fill(GraphicsPath.Ellipse(ToRect(r)), paint);
                break;
            case MarkerShape.Circle:
                float line = Math.Max(1, r.Width / 8);
                _surface.Stroke(GraphicsPath.Ellipse(ToRect(Grown(r, -line / 2))), new Stroke(line), paint);
                break;
            case MarkerShape.Square:
                _surface.Fill(GraphicsPath.Rectangle(ToRect(r)), paint);
                break;
            case MarkerShape.DisclosureOpen:
                _surface.Fill(
                    Polygon(
                        (r.X, r.Y + r.Height * 0.07f),
                        (r.Right, r.Y + r.Height * 0.07f),
                        (r.X + r.Width / 2, r.Y + r.Height * 0.93f)
                    ),
                    paint
                );
                break;
            case MarkerShape.DisclosureClosedLeft:
                _surface.Fill(
                    Polygon((r.Right, r.Y), (r.Right - r.Width * 0.86f, r.Y + r.Height / 2), (r.Right, r.Bottom)),
                    paint
                );
                break;
            default:
                _surface.Fill(Polygon((r.X, r.Y), (r.X + r.Width * 0.86f, r.Y + r.Height / 2), (r.X, r.Bottom)), paint);
                break;
        }
    }

    private static GraphicsPath Polygon(params ReadOnlySpan<(float X, float Y)> points)
    {
        PathBuilder path = Lines(points);
        return path.Close().ToPath();
    }

    private static PathBuilder Lines(ReadOnlySpan<(float X, float Y)> points)
    {
        var path = new PathBuilder().MoveTo(points[0].X, points[0].Y);
        foreach ((float x, float y) in points[1..])
            path.LineTo(x, y);
        return path;
    }

    // The parts of fields that a page's own boxes do not draw, in one light look.
    private void PaintField(FormFieldItem field)
    {
        DisplayRect r = field.Bounds;
        DisplayColor accent = field.IsDisabled ? FieldBorder : field.Accent;
        float size = Math.Min(r.Width, r.Height);
        DisplayRect square = new(r.X + (r.Width - size) / 2, r.Y + (r.Height - size) / 2, size, size);
        switch (field.Kind)
        {
            case FormFieldKind.CheckBox:
                bool isOn = field.IsChecked || field.IsIndeterminate;
                Round(square, 2, isOn ? accent : White, isOn ? accent : FieldBorder);
                if (isOn)
                    _surface.Stroke(
                        (
                            field.IsIndeterminate
                                ? Lines([At(0.2f, 0.5f), At(0.8f, 0.5f)])
                                : Lines([At(0.2f, 0.5f), At(0.4f, 0.7f), At(0.8f, 0.2f)])
                        ).ToPath(),
                        new Stroke(size * 0.16f),
                        PaintOf(White)
                    );
                break;
            case FormFieldKind.Radio:
                Round(square, size / 2, White, field.IsChecked ? accent : FieldBorder);
                if (field.IsChecked)
                    _surface.Fill(GraphicsPath.Ellipse(ToRect(Grown(square, -size * 0.2f))), PaintOf(accent));
                break;
            case FormFieldKind.Range:
                Bar(r with { Y = r.Y + r.Height / 2 - 4, Height = 8 }, field.Value, accent, field.IsRightToLeft);
                _surface.Fill(
                    GraphicsPath.Ellipse(ToRect(FormFieldItem.RangeThumb(r, field.Value, field.IsRightToLeft))),
                    PaintOf(accent)
                );
                break;
            case FormFieldKind.Progress:
                Bar(r with { Y = r.Y + r.Height / 4, Height = r.Height / 2 }, field.Value, accent, field.IsRightToLeft);
                break;
            case FormFieldKind.Meter:
                Bar(
                    r with
                    {
                        Y = r.Y + r.Height / 4,
                        Height = r.Height / 2,
                    },
                    field.Value,
                    field.Level switch
                    {
                        GaugeLevel.Optimum => new DisplayColor(0.06f, 0.49f, 0.06f, 1),
                        GaugeLevel.Suboptimum => new DisplayColor(1, 0.73f, 0, 1),
                        _ => new DisplayColor(0.85f, 0.23f, 0, 1),
                    },
                    field.IsRightToLeft
                );
                break;
            case FormFieldKind.Select:
                float middle = r.Y + r.Height / 2;
                float arrow = field.IsRightToLeft ? r.X + 4 : r.Right - 12;
                _surface.Stroke(
                    Lines([(arrow, middle - 2), (arrow + 4, middle + 2), (arrow + 8, middle - 2)]).ToPath(),
                    new Stroke(1.5),
                    PaintOf(field.Accent)
                );
                break;
            case FormFieldKind.Color:
                DisplayColor chosen = new(0, 0, 0, 1);
                if (
                    field.Text is { Length: 7 } text
                    && text[0] == '#'
                    && int.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb)
                )
                    chosen = new DisplayColor((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f, 1);
                Round(r with { X = r.X + 2, Y = r.Y + 4, Width = r.Width - 4, Height = r.Height - 8 }, 0, chosen, FieldBorder);
                break;
        }

        (float, float) At(float x, float y) => (square.X + size * x, square.Y + size * y);
    }

    private void Bar(DisplayRect r, float value, DisplayColor color, bool isRightToLeft)
    {
        if (r.IsEmpty)
            return;
        Round(r, r.Height / 2, TrackFill, FieldBorder);
        float filled = r.Width * Math.Clamp(float.IsNaN(value) ? 0 : value, 0, 1);
        if (filled <= 0)
            return;
        _surface.Save();
        _surface.Clip(GraphicsPath.Rectangle(ToRect(r with { X = isRightToLeft ? r.Right - filled : r.X, Width = filled })));
        Round(r, r.Height / 2, color, color);
        _surface.Restore();
    }

    private void Round(DisplayRect r, float radius, DisplayColor fill, DisplayColor line)
    {
        if (r.IsEmpty)
            return;
        var corner = new CornerRadius(radius, radius);
        GraphicsPath path = BoxOf(
            Grown(r, -0.5f),
            radius > 0.5f ? new BoxRadii(corner, corner, corner, corner).Shrink(0.5f, 0.5f, 0.5f, 0.5f) : default
        );
        _surface.Fill(path, PaintOf(fill));
        _surface.Stroke(path, new Stroke(1), PaintOf(line));
    }
}
