using System.Globalization;
using System.Net;
using System.Numerics;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;

namespace Darkraise.Web.Command;

// What a page shows from its top down to a height, as one HTML file of its own that a browser draws: a box for each step of the
// display list, and its text with the fonts it was measured with, that in a font of the page as outlines. It is for the eye and not exact.
internal sealed class PictureWriter
{
    // How far the page is scrolled at once, and how long it then has, so that images that wait to be seen are asked for.
    private const int ScrollStep = 600;
    private static readonly TimeSpan ScrollPause = TimeSpan.FromMilliseconds(200);

    private static readonly CodecRegistry Codecs = CodecRegistry.CreateDefault();

    private readonly TextWriter _output;
    private readonly DisplayList _list;
    private readonly WebImageStore? _images;
    private readonly ITextMeasurer _measurer;
    private readonly int _height;
    private readonly Dictionary<long, int> _pictures = [];
    private readonly Stack<bool> _groups = [];
    private int _names;
    private int _transforms;

    private PictureWriter(TextWriter output, DisplayList list, WebImageStore? images, ITextMeasurer measurer, int height)
    {
        _output = output;
        _list = list;
        _images = images;
        _measurer = measurer;
        _height = height;
    }

    internal static void Write(WebPage page, CommandHost host, ITextMeasurer measurer, int height, TextWriter output)
    {
        page.PaintsWhole = true;
        int down = 0;
        for (; down < height && page.ScrollBy(0, ScrollStep); down += ScrollStep)
            host.Wait(page, ScrollPause);
        page.ScrollBy(0, -down - ScrollStep);
        host.Wait(page, ScrollPause);
        if (host.Shown is { } frame)
            new PictureWriter(output, frame, page.Images, measurer, height).Write();
    }

    private void Write()
    {
        _output.Write(
            string.Create(
                CultureInfo.InvariantCulture,
                $$"""
                <!DOCTYPE html><meta charset="utf-8"><title>Picture</title>
                <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline'">
                <style>
                html{background:#fff}
                body{margin:0;position:relative;overflow:hidden;width:{{_list.Width}}px;height:{{_height}}px}
                div,svg{position:absolute;left:0;top:0;box-sizing:border-box}
                svg{width:1px;height:1px;overflow:visible}
                .m{width:{{_list.Width}}px;height:{{_height}}px}
                text{white-space:pre}
                </style><body>

                """
            )
        );
        for (int i = 0; i < _list.Items.Count; i++)
        {
            DisplayItem item = _list.Items[i];
            // The canvas is as large as the viewport, and the picture is taller.
            if (i < 3 && item is FillItem { Bounds: var all } canvas && all == new DisplayRect(0, 0, _list.Width, _list.Height))
                Box(all with { Height = _height }, default, $"background:{Color(canvas.Color)}");
            else
                Write(item);
        }
        while (_groups.Count > 0)
            Close();
    }

    private void Write(DisplayItem item)
    {
        switch (item)
        {
            case FillItem fill:
                Box(fill.Bounds, fill.Radii, $"background:{Color(fill.Color)}");
                break;
            case BorderItem border:
                Box(
                    border.Bounds,
                    border.Radii,
                    $"border-top:{Side(border.Top)};border-right:{Side(border.Right)};"
                        + $"border-bottom:{Side(border.Bottom)};border-left:{Side(border.Left)}"
                );
                break;
            case BoxShadowItem shadow:
                Box(
                    shadow.Bounds,
                    shadow.Radii,
                    $"box-shadow:{(shadow.IsInset ? "inset " : "")}{Px(shadow.OffsetX)} {Px(shadow.OffsetY)} {Px(shadow.Blur)} "
                        + $"{Px(shadow.Spread)} {Color(shadow.Color)}"
                );
                break;
            case GradientItem gradient:
                Box(gradient.Bounds, gradient.Radii, "background:" + Layer(gradient));
                break;
            case ImageItem image:
                Write(image);
                break;
            case TextRunItem run:
                if (Reaches(run.Baseline - 200) && !string.IsNullOrWhiteSpace(run.Text))
                    _output.Write($"<svg>{Text(run)}</svg>\n");
                break;
            case DecorationItem line:
                Write(line);
                break;
            case MarkerItem marker:
                Write(marker);
                break;
            case FormFieldItem field:
                Write(field);
                break;
            case PushClipItem clip:
                Open(
                    clip.Shape is { } shape
                        ? $"clip-path:path({(shape.IsEvenOdd ? "evenodd," : "")}'{Outline(shape)}')"
                        : $"clip-path:path('{Outline(clip.Bounds, clip.Radii)}')"
                );
                break;
            case PushScrollItem scroll:
                Open($"clip-path:path('{Outline(scroll.Viewport, scroll.Radii)}')");
                break;
            case PushTextClipItem clip:
                Open(clip);
                break;
            case PushOpacityItem opacity:
                Open($"opacity:{Number(opacity.Opacity)}");
                break;
            case PushTransformItem transform:
                Open($"transform-origin:0 0;transform:{Matrix(transform.Transform)}", isTransform: true);
                break;
            case PushLayerItem layer:
                Open(layer);
                break;
            case PopItem when _groups.Count > 0:
                Close();
                break;
        }
    }

    // Groups.

    private void Open(string style, string kind = "", bool isTransform = false)
    {
        _output.Write($"<div{kind} style=\"{style}\">\n");
        _groups.Push(isTransform);
        _transforms += isTransform ? 1 : 0;
    }

    private void Close()
    {
        _transforms -= _groups.Pop() ? 1 : 0;
        _output.Write("</div>\n");
    }

    private void Open(PushTextClipItem clip)
    {
        int name = ++_names;
        _output.Write($"<svg><clipPath id=\"n{name}\">");
        // A clipPath holds no groups: each shape of vertical text turns by itself.
        string turn = "";
        foreach (DisplayItem shape in clip.Shapes)
            if (shape is PushTransformItem turned)
                turn = Matrix(turned.Transform) + " ";
            else if (shape is PopItem)
                turn = "";
            else if (shape is TextRunItem run)
                _output.Write(Text(run, isClip: true, turn));
            else if (shape is DecorationItem { Bounds: var b })
                _output.Write(
                    $"<path{(turn.Length > 0 ? $" transform=\"{turn.TrimEnd()}\"" : "")} d=\"{Outline(b, default)}\"/>"
                );
        _output.Write("</clipPath></svg>");
        Open($"clip-path:url(#n{name})", " class=m");
    }

    private static string Matrix(Matrix3x2 m) =>
        $"matrix({Number(m.M11, 6)},{Number(m.M12, 6)},{Number(m.M21, 6)},{Number(m.M22, 6)},{Number(m.M31)},{Number(m.M32)})";

    private void Open(PushLayerItem layer)
    {
        string filter = Filter(layer.Filters);
        string backdrop = Filter(layer.BackdropFilters);
        string mask = Mask(layer.Mask);
        string style = $"opacity:{Number(layer.Opacity)}";
        if (layer.Blend != DisplayBlend.Normal)
            style += ";mix-blend-mode:" + NameOf(layer.Blend);
        if (filter.Length > 0)
            style += ";filter:" + filter;
        Open(style + mask, mask.Length > 0 ? " class=m" : "");
        if (backdrop.Length > 0)
            Box(layer.BackdropBounds, layer.BackdropRadii, "backdrop-filter:" + backdrop);
    }

    private static string NameOf(DisplayBlend blend) =>
        string.Concat(
            blend
                .ToString()
                .Select((c, i) => char.IsUpper(c) && i > 0 ? $"-{char.ToLowerInvariant(c)}" : $"{char.ToLowerInvariant(c)}")
        );

    private string Filter(IReadOnlyList<DisplayFilter> filters)
    {
        var parts = new List<string>();
        foreach (DisplayFilter filter in filters)
            switch (filter.Kind)
            {
                case DisplayFilterKind.Blur:
                    parts.Add($"blur({Px(filter.Deviation)})");
                    break;
                case DisplayFilterKind.DropShadow:
                    parts.Add(
                        $"drop-shadow({Px(filter.OffsetX)} {Px(filter.OffsetY)} {Px(2 * filter.Deviation)} {Color(filter.Color)})"
                    );
                    break;
                default:
                    int name = ++_names;
                    string matrix = string.Join(' ', filter.Matrix.Select(value => Number(value, 4)));
                    _output.Write(
                        $"<svg><filter id=\"n{name}\" color-interpolation-filters=\"sRGB\"><feColorMatrix values=\"{matrix}\"/></filter></svg>\n"
                    );
                    parts.Add($"url(#n{name})");
                    break;
            }
        return string.Join(' ', parts);
    }

    private string Mask(IReadOnlyList<MaskLayer> layers)
    {
        if (layers.Count == 0)
            return "";
        IEnumerable<string> images = layers.Select(layer =>
            layer.Image switch
            {
                GradientItem gradient => Layer(gradient, default),
                ImageItem image when Picture(image) is { } address => Placed(
                    address,
                    image.Destination,
                    default,
                    (image.RepeatX, image.RepeatY),
                    (image.SpacingX, image.SpacingY)
                ),
                _ => "linear-gradient(transparent,transparent)",
            }
        );
        string composites = string.Join(',', layers.Select(layer => layer.Composite.ToString().ToLowerInvariant()));
        return $";mask:{string.Join(',', images)};mask-composite:{composites}";
    }

    // Boxes.

    private bool Reaches(float top) => _transforms > 0 || top < _height;

    private void Box(DisplayRect at, BoxRadii radii, string style, string content = "")
    {
        if (!at.IsEmpty && Reaches(at.Y - 100))
            _output.Write(
                $"<div style=\"left:{Px(at.X)};top:{Px(at.Y)};width:{Px(at.Width)};height:{Px(at.Height)};"
                    + $"{(radii.IsSquare ? "" : $"border-radius:{Rounding(radii)};")}{style}\">{content}</div>\n"
            );
    }

    private static string Side(BorderSide side) =>
        side.IsVisible ? $"{Px(side.Width)} {side.Style.ToString().ToLowerInvariant()} {Color(side.Color)}"
        : side.Width > 0 ? $"{Px(side.Width)} solid transparent"
        : "0";

    private static string Rounding(BoxRadii r) =>
        $"{Px(r.TopLeft.X)} {Px(r.TopRight.X)} {Px(r.BottomRight.X)} {Px(r.BottomLeft.X)}/"
        + $"{Px(r.TopLeft.Y)} {Px(r.TopRight.Y)} {Px(r.BottomRight.Y)} {Px(r.BottomLeft.Y)}";

    private static string Outline(DisplayShape shape) =>
        string.Concat(
            shape.Outlines.Select(line => $"M{string.Join('L', line.Select(point => $"{Number(point.X)} {Number(point.Y)}"))}Z")
        );

    private static string Outline(DisplayRect at, BoxRadii r)
    {
        if (r.IsSquare)
            return $"M{Number(at.X)} {Number(at.Y)}H{Number(at.Right)}V{Number(at.Bottom)}H{Number(at.X)}Z";
        return $"M{Number(at.X + r.TopLeft.X)} {Number(at.Y)}H{Number(at.Right - r.TopRight.X)}"
            + Corner(r.TopRight, at.Right, at.Y + r.TopRight.Y)
            + $"V{Number(at.Bottom - r.BottomRight.Y)}"
            + Corner(r.BottomRight, at.Right - r.BottomRight.X, at.Bottom)
            + $"H{Number(at.X + r.BottomLeft.X)}"
            + Corner(r.BottomLeft, at.X, at.Bottom - r.BottomLeft.Y)
            + $"V{Number(at.Y + r.TopLeft.Y)}"
            + Corner(r.TopLeft, at.X + r.TopLeft.X, at.Y)
            + "Z";

        static string Corner(CornerRadius by, float x, float y) =>
            by.IsSquare ? "" : $"A{Number(by.X)} {Number(by.Y)} 0 0 1 {Number(x)} {Number(y)}";
    }

    // Images and gradients.

    private void Write(ImageItem image)
    {
        if (!Reaches(image.Clip.Y))
            return;
        if (Picture(image) is { } address)
            Box(
                image.Clip,
                image.ClipRadii,
                (image.Interpolation == ImageInterpolation.NearestNeighbor ? "image-rendering:pixelated;" : "")
                    + "background:"
                    + Placed(
                        address,
                        image.Destination,
                        image.Clip,
                        (image.RepeatX, image.RepeatY),
                        (image.SpacingX, image.SpacingY)
                    )
            );
        else if (!image.IsBackground && _images?.StateOf(image) == WebImageState.Broken)
            Box(image.Clip, default, "border:1px solid #c0c0c0;overflow:hidden;font:12px sans-serif", Shown(image.AltText ?? ""));
    }

    // The address of an image's pixels, which the first one that shows them brings; null while there are none.
    private string? Picture(ImageItem image)
    {
        if (_images?.FrameOf(image) is not { } frame)
            return null;
        if (!_pictures.TryGetValue(frame.Version, out int name))
        {
            _pictures[frame.Version] = name = _pictures.Count + 1;
            _output.Write(
                $"<style>:root{{--i{name}:url(data:image/png;base64,{Png(frame.Pixels.Span, frame.Width, frame.Height, frame.Stride)})}}</style>\n"
            );
        }
        return $"var(--i{name})";
    }

    private static string Png(ReadOnlySpan<byte> premultiplied, int width, int height, int stride)
    {
        using PixelBuffer pixels = PixelBuffer.Allocate(width, height, PixelFormat.Bgra8);
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> from = premultiplied.Slice(y * stride, 4 * width);
            Span<byte> row = pixels.GetRow(0, y);
            for (int x = 0; x < from.Length; x += 4)
            {
                int alpha = from[x + 3];
                for (int channel = 0; channel < 3; channel++)
                    row[x + channel] = alpha == 0 ? (byte)0 : (byte)Math.Min(255, (from[x + channel] * 255 + alpha / 2) / alpha);
                row[x + 3] = (byte)alpha;
            }
        }
        using var file = new MemoryStream();
        Codecs.Encode("png", [new EncodeFrame(pixels)], file, new PngEncoderOptions());
        return Convert.ToBase64String(file.GetBuffer(), 0, (int)file.Length);
    }

    private static string Placed(
        string image,
        DisplayRect tile,
        DisplayRect within,
        (bool X, bool Y) repeats,
        (float X, float Y) spacing
    ) =>
        $"{image} {Px(tile.X - within.X)} {Px(tile.Y - within.Y)}/{Px(tile.Width)} {Px(tile.Height)} "
        + $"{Repeat(repeats.X, spacing.X)} {Repeat(repeats.Y, spacing.Y)}";

    private static string Repeat(bool repeats, float spacing) =>
        !repeats ? "no-repeat"
        : spacing > 0 ? "space"
        : "repeat";

    private static string Layer(GradientItem item) => Layer(item, item.Bounds);

    private static string Layer(GradientItem item, DisplayRect within) =>
        Placed(Image(item.Gradient), item.Tile, within, (item.RepeatX, item.RepeatY), (item.SpacingX, item.SpacingY));

    private static string Image(DisplayGradient gradient)
    {
        string repeating = gradient.IsRepeating ? "repeating-" : "";
        switch (gradient.Kind)
        {
            case GradientKind.Linear:
                // The line of CSS goes through the middle, as long as its direction takes to pass the corners.
                var way = new Vector2(gradient.EndX - gradient.StartX, gradient.EndY - gradient.StartY);
                float length = way.Length();
                if (length <= 0)
                    break;
                Vector2 along = way / length;
                float whole = Math.Abs(along.X) * gradient.Width + Math.Abs(along.Y) * gradient.Height;
                Vector2 start = new Vector2(gradient.Width, gradient.Height) / 2 - along * whole / 2;
                float first = Vector2.Dot(new Vector2(gradient.StartX, gradient.StartY) - start, along);
                double angle = Math.Atan2(along.X, -along.Y) * 180 / Math.PI;
                return $"{repeating}linear-gradient({Number(angle, 4)}deg,{Stops(stop => Px(first + stop * length))})";
            case GradientKind.Radial when gradient is { RadiusX: > 0, RadiusY: > 0 }:
                return $"{repeating}radial-gradient({Px(gradient.RadiusX)} {Px(gradient.RadiusY)} at {Px(gradient.CenterX)} "
                    + $"{Px(gradient.CenterY)},{Stops(stop => Number(stop * 100, 4) + "%")})";
            case GradientKind.Conic:
                return $"{repeating}conic-gradient(from {Number(gradient.StartAngle, 4)}deg at {Px(gradient.CenterX)} "
                    + $"{Px(gradient.CenterY)},{Stops(stop => Number(stop * 360, 4) + "deg")})";
        }
        string last = Color(gradient.Stops[^1].Color);
        return $"linear-gradient({last},{last})";

        string Stops(Func<float, string> place) =>
            string.Join(',', gradient.Stops.Select(stop => $"{Color(stop.Color)} {place(stop.Offset)}"));
    }

    // Text and the parts of controls.

    private string Text(TextRunItem run, bool isClip = false, string turn = "")
    {
        string style = $"fill:{Color(run.Color)}";
        if (run.Shadows.Count > 0)
            style +=
                ";filter:"
                + string.Join(
                    ' ',
                    run.Shadows.Select(shadow =>
                        $"drop-shadow({Px(shadow.OffsetX)} {Px(shadow.OffsetY)} {Px(shadow.Blur)} {Color(shadow.Color)})"
                    )
                );
        if (run.PageFont is { } own)
        {
            string place = $"transform=\"{turn}translate({Number(run.X)} {Number(run.Baseline)})\"";
            IReadOnlyList<PageGlyph> glyphs = isClip ? [] : own.Place(run.Text, run.Context, run.Advances);
            if (glyphs.Any(glyph => own.IsPicture(glyph.Glyph)))
                return $"<g {place} style=\"{style}\" opacity=\"{Number(run.Color.A, 3)}\">{Pictures(own, glyphs, run.Color)}</g>";
            var outline = new OutlineText();
            own.WriteOutline(run.Text, run.Context, run.Advances, outline);
            return $"<path {place} d=\"{outline}\" style=\"{style}\"/>";
        }
        if (_measurer is not FontFolderTextMeasurer named)
        {
            var outline = new OutlineText();
            _measurer.TryWriteOutline(run.Font, run.Text, run.Context, run.Advances, outline);
            return $"<path transform=\"{turn}translate({Number(run.X)} {Number(run.Baseline)})\" d=\"{outline}\" style=\"{style}\"/>";
        }
        (string family, FontQuery asked) = named.NameOf(run.Font);
        string slant = asked.Slant == FontSlant.Normal ? "" : "italic ";
        string families = string.Join(',', asked.Families.Prepend(family).Select(Family).Where(name => name.Length > 0));
        style = $"font:{slant}{Number(Math.Clamp(asked.Weight, 1, 1000))} {Px(asked.Size)} {families};" + style;
        string turned = turn.Length > 0 ? $"transform=\"{turn.TrimEnd()}\" " : "";
        string at = $"{turned}x=\"{Number(run.X)}\" y=\"{Number(run.Baseline)}\"";
        if (run.Context is { IsUpright: true })
        {
            at =
                $"transform=\"{turn}translate({Number(run.X)} {Number(run.Baseline + named.GetMetrics(run.Font).Middle)}) rotate(-90)\"";
            style += ";writing-mode:vertical-rl;text-orientation:upright";
        }
        else if (run.Context is { IsRightToLeft: true })
        {
            at = $"{turned}x=\"{Number(run.X + run.Width)}\" y=\"{Number(run.Baseline)}\"";
            style += ";direction:rtl;unicode-bidi:bidi-override";
        }
        return $"<text {at} textLength=\"{Number(run.Width)}\" style=\"{style}\">{Shown(run.Text)}</text>";
    }

    // A run that has colour glyphs, all of it as pixels.
    private static string Pictures(PageTextFont font, IReadOnlyList<PageGlyph> glyphs, DisplayColor color)
    {
        const float scale = 2;
        var images = new StringBuilder();
        foreach (PageGlyph glyph in glyphs)
            if (font.DrawGlyph(glyph.Glyph, scale, color) is { Bounds: var at } picture)
                images.Append(
                    CultureInfo.InvariantCulture,
                    $"<image transform=\"translate({Number(glyph.X)} {Number(glyph.Y)}){(glyph.IsUpright ? " rotate(-90)" : "")}\" "
                        + $"x=\"{Number(at.X)}\" y=\"{Number(at.Y)}\" width=\"{Number(at.Width)}\" "
                        + $"height=\"{Number(at.Height)}\" href=\"data:image/png;base64,{Png(picture.Pixels, picture.Width, picture.Height, 4 * picture.Width)}\"/>"
                );
        return images.ToString();
    }

    // An outline as the data of an SVG path.
    private sealed class OutlineText : IGlyphOutlineSink
    {
        private readonly StringBuilder _data = new();

        public void MoveTo(float x, float y) => Write('M', x, y);

        public void LineTo(float x, float y) => Write('L', x, y);

        public void QuadraticTo(float controlX, float controlY, float x, float y) => Write('Q', controlX, controlY, x, y);

        public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
            Write('C', control1X, control1Y, control2X, control2Y, x, y);

        public void Close() => _data.Append('Z');

        public override string ToString() => _data.ToString();

        private void Write(char command, params ReadOnlySpan<float> places)
        {
            _data.Append(command);
            foreach (float place in places)
                _data.Append(CultureInfo.InvariantCulture, $"{place:0.###} ");
        }
    }

    private static string Family(string name) =>
        name is "serif" or "sans-serif" or "monospace" or "system-ui" or "cursive" or "fantasy"
            ? name
            : $"'{string.Concat(name.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_'))}'";

    private void Write(DecorationItem line)
    {
        string color = Color(line.Color);
        float height = line.Bounds.Height;
        Box(
            line.Bounds,
            default,
            line.Style switch
            {
                DecorationLineStyle.Double =>
                    $"border-top:{Px(height / 3)} solid {color};border-bottom:{Px(height / 3)} solid {color}",
                DecorationLineStyle.Dotted => $"border-top:{Px(height)} dotted {color}",
                DecorationLineStyle.Dashed => $"border-top:{Px(height)} dashed {color}",
                _ => $"background:{color}",
            }
        );
    }

    private void Write(MarkerItem marker) =>
        Box(
            marker.Bounds,
            default,
            marker.Shape switch
            {
                MarkerShape.Disc => $"border-radius:50%;background:{Color(marker.Color)}",
                MarkerShape.Circle => $"border-radius:50%;border:1px solid {Color(marker.Color)}",
                MarkerShape.Square => $"background:{Color(marker.Color)}",
                MarkerShape.DisclosureOpen => $"background:{Color(marker.Color)};clip-path:polygon(0 15%,100% 15%,50% 85%)",
                MarkerShape.DisclosureClosedLeft => $"background:{Color(marker.Color)};clip-path:polygon(85% 0,15% 50%,85% 100%)",
                _ => $"background:{Color(marker.Color)};clip-path:polygon(15% 0,85% 50%,15% 100%)",
            }
        );

    private void Write(FormFieldItem field)
    {
        string accent = field.HasAccentColor ? Color(field.Accent) : "#0075ff";
        bool isOn = field.IsChecked || field.IsIndeterminate;
        DisplayRect at = field.Bounds;
        switch (field.Kind)
        {
            case FormFieldKind.CheckBox:
                string mark = field.IsIndeterminate ? "\u2212" : "\u2713";
                Box(
                    at,
                    default,
                    (isOn ? $"background:{accent}" : "background:#fff;border:1px solid #767676")
                        + $";border-radius:2px;color:#fff;font:bold {Px(at.Height)}/{Px(at.Height)} sans-serif;text-align:center",
                    isOn ? mark : ""
                );
                break;
            case FormFieldKind.Radio:
                Box(
                    at,
                    default,
                    $"background:#fff;border-radius:50%;border:{(isOn ? $"4px solid {accent}" : "1px solid #767676")}"
                );
                break;
            case FormFieldKind.Range:
                float middle = at.Y + at.Height / 2;
                DisplayRect thumb = FormFieldItem.RangeThumb(at, field.Value, field.IsRightToLeft);
                Box(
                    new DisplayRect(at.X, middle - 4, at.Width, 8),
                    default,
                    "background:#efefef;border:1px solid #b2b2b2;border-radius:4px"
                );
                float filled = thumb.X + 8;
                Box(
                    field.IsRightToLeft
                        ? new DisplayRect(filled, middle - 4, at.Right - filled, 8)
                        : new DisplayRect(at.X, middle - 4, filled - at.X, 8),
                    default,
                    $"background:{accent};border-radius:4px"
                );
                Box(thumb, default, $"background:{accent};border-radius:50%");
                break;
            case FormFieldKind.Progress or FormFieldKind.Meter:
                Box(at, default, "background:#efefef;border:1px solid #b2b2b2;border-radius:4px");
                float done = at.Width * field.Value;
                Box(
                    at with
                    {
                        X = field.IsRightToLeft ? at.Right - done : at.X,
                        Width = done,
                    },
                    default,
                    $"background:{accent};border-radius:4px"
                );
                break;
            case FormFieldKind.Select:
                Box(
                    new DisplayRect(field.IsRightToLeft ? at.X + 4 : at.Right - 14, at.Y + at.Height / 2 - 3, 10, 6),
                    default,
                    $"background:{(field.UsesDarkScheme ? "#fff" : "#000")};clip-path:polygon(0 0,50% 100%,100% 0,100% 25%,50% 100%,0 25%)"
                );
                break;
        }
    }

    // Values.

    private static string Shown(string text) => WebUtility.HtmlEncode(text);

    private static string Px(float value) => Number(value) + "px";

    private static string Number(double value, int digits = 2) =>
        double.IsFinite(value) ? Math.Round(value, digits).ToString("0.######", CultureInfo.InvariantCulture) : "0";

    private static string Color(DisplayColor color)
    {
        return $"rgb({Channel(color.R)} {Channel(color.G)} {Channel(color.B)}/{Number(color.A, 3)})";

        static string Channel(float value) => Number(value * 255, 1);
    }
}
