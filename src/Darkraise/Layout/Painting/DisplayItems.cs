using System.Numerics;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Unicode;

namespace Darkraise.Layout.Painting;

/// <summary>
/// One step of a <see cref="DisplayList"/>: something to draw, or the start or end of a group (a clip, an opacity
/// layer, a transform or a scroll container) that applies to the steps between them. Coordinates are CSS pixels in the
/// space the enclosing transforms give, from the viewport's top left when there are none.
/// </summary>
public abstract class DisplayItem
{
    private protected DisplayItem(HtmlElement? element) => Element = element;

    /// <summary>The element whose box the item paints; null for an anonymous box, generated content or a group's end.</summary>
    public HtmlElement? Element { get; }
}

/// <summary>A background colour over a rectangle with rounded corners.</summary>
public sealed class FillItem : DisplayItem
{
    internal FillItem(HtmlElement? element, DisplayRect bounds, BoxRadii radii, DisplayColor color)
        : base(element) => (Bounds, Radii, Color) = (bounds, radii, color);

    /// <summary>The area filled: the box's border, padding or content box, as <c>background-clip</c> says.</summary>
    public DisplayRect Bounds { get; }

    /// <summary>The area's corner radii.</summary>
    public BoxRadii Radii { get; }

    /// <summary>The colour.</summary>
    public DisplayColor Color { get; }
}

/// <summary>One side of a border or outline.</summary>
/// <param name="Width">The width in CSS pixels; zero when the style is <see cref="BorderLineStyle.None"/>.</param>
/// <param name="Style">The line style.</param>
/// <param name="Color">The colour.</param>
public readonly record struct BorderSide(float Width, BorderLineStyle Style, DisplayColor Color)
{
    /// <summary>Whether the side draws anything.</summary>
    public bool IsVisible => Width > 0 && Style != BorderLineStyle.None && !Color.IsTransparent;
}

/// <summary>
/// A box's border, or an outline, drawn inside <see cref="Bounds"/>: each side's band runs from the outer edge in by its
/// width, and adjacent sides meet on the diagonal of their corner.
/// </summary>
public sealed class BorderItem : DisplayItem
{
    internal BorderItem(
        HtmlElement? element,
        DisplayRect bounds,
        BoxRadii radii,
        BorderSide top,
        BorderSide right,
        BorderSide bottom,
        BorderSide left
    )
        : base(element)
    {
        Bounds = bounds;
        Radii = radii;
        Top = top;
        Right = right;
        Bottom = bottom;
        Left = left;
    }

    /// <summary>The outer edge of the border: the border box, or the outline's outer edge.</summary>
    public DisplayRect Bounds { get; }

    /// <summary>The outer edge's corner radii.</summary>
    public BoxRadii Radii { get; }

    /// <summary>The top side.</summary>
    public BorderSide Top { get; }

    /// <summary>The right side.</summary>
    public BorderSide Right { get; }

    /// <summary>The bottom side.</summary>
    public BorderSide Bottom { get; }

    /// <summary>The left side.</summary>
    public BorderSide Left { get; }

    /// <summary>Whether this is an outline rather than a border.</summary>
    public bool IsOutline { get; init; }
}

/// <summary>
/// One shadow of <c>box-shadow</c>. An outer shadow is the box's border box moved by the offset, grown by the spread
/// and blurred, drawn only outside the border box; an inset shadow is drawn only inside the padding box, around a hole
/// that is the padding box moved by the offset and shrunk by the spread.
/// </summary>
public sealed class BoxShadowItem : DisplayItem
{
    internal BoxShadowItem(
        HtmlElement? element,
        DisplayRect bounds,
        BoxRadii radii,
        float offsetX,
        float offsetY,
        float blur,
        float spread,
        DisplayColor color,
        bool inset
    )
        : base(element)
    {
        Bounds = bounds;
        Radii = radii;
        OffsetX = offsetX;
        OffsetY = offsetY;
        Blur = blur;
        Spread = spread;
        Color = color;
        IsInset = inset;
    }

    /// <summary>The border box for an outer shadow, the padding box for an inset one.</summary>
    public DisplayRect Bounds { get; }

    /// <summary>That box's corner radii.</summary>
    public BoxRadii Radii { get; }

    /// <summary>The horizontal offset.</summary>
    public float OffsetX { get; }

    /// <summary>The vertical offset.</summary>
    public float OffsetY { get; }

    /// <summary>
    /// The blur radius: the shadow's edge fades over twice this distance, centred on the sharp edge; past 256 device pixels
    /// it is drawn as 256.
    /// </summary>
    public float Blur { get; }

    /// <summary>The spread distance; negative shrinks the shadow.</summary>
    public float Spread { get; }

    /// <summary>The colour.</summary>
    public DisplayColor Color { get; }

    /// <summary>Whether the shadow is inset.</summary>
    public bool IsInset { get; }

    /// <summary>
    /// Whether the box has an opaque background colour. An outer shadow then reaches one device pixel under the box, so that
    /// nothing shows between the two along a round corner.
    /// </summary>
    public bool IsBoxOpaque { get; init; }
}

/// <summary>
/// A gradient background layer: <see cref="Tile"/> holds one image of the gradient, repeated from there on each axis
/// that repeats with <see cref="SpacingX"/> and <see cref="SpacingY"/> between images, and drawn only inside
/// <see cref="Bounds"/> with its <see cref="Radii"/>.
/// </summary>
public sealed class GradientItem : DisplayItem
{
    internal GradientItem(HtmlElement? element, DisplayRect bounds, BoxRadii radii, DisplayRect tile, DisplayGradient gradient)
        : base(element) => (Bounds, Radii, Tile, Gradient) = (bounds, radii, tile, gradient);

    /// <summary>The area painted: the box's border, padding or content box, as <c>background-clip</c> says.</summary>
    public DisplayRect Bounds { get; }

    /// <summary>The area's corner radii.</summary>
    public BoxRadii Radii { get; }

    /// <summary>
    /// One image of the gradient; the gradient's own coordinates start at its top left. Its size comes from the device pixels
    /// the box covers at the page's <c>devicePixelRatio</c>, so an image that fills the box ends with it. A host draws each
    /// image between the device pixels nearest to its edges.
    /// </summary>
    public DisplayRect Tile { get; }

    /// <summary>The gradient.</summary>
    public DisplayGradient Gradient { get; }

    /// <summary>Whether the image repeats across the area horizontally.</summary>
    public bool RepeatX { get; init; }

    /// <summary>Whether the image repeats across the area vertically.</summary>
    public bool RepeatY { get; init; }

    /// <summary>The gap between horizontally repeated images (<c>background-repeat: space</c>).</summary>
    public float SpacingX { get; init; }

    /// <summary>The gap between vertically repeated images.</summary>
    public float SpacingY { get; init; }
}

/// <summary>
/// An image: the source's pixels scaled to <see cref="Destination"/> and drawn only inside <see cref="Clip"/>, once or,
/// for a background layer, repeated from there on each axis that repeats. The pixels come from the page's image store;
/// while they are not there, nothing is drawn.
/// </summary>
public sealed class ImageItem : DisplayItem
{
    internal ImageItem(
        HtmlElement? element,
        string source,
        DisplayRect destination,
        DisplayRect clip,
        ImageInterpolation interpolation
    )
        : base(element)
    {
        Source = source;
        Destination = destination;
        Clip = clip;
        Interpolation = interpolation;
    }

    /// <summary>
    /// The source as the document gives it (an <c>src</c> attribute, or the address in a background's <c>url()</c>); empty for
    /// an inline <c>svg</c> element.
    /// </summary>
    public string Source { get; }

    /// <summary>
    /// Where the whole image is drawn, after <c>object-fit</c> and <c>object-position</c>; a background's first image, whose
    /// size is measured as that of <see cref="GradientItem.Tile"/>.
    /// </summary>
    public DisplayRect Destination { get; }

    /// <summary>
    /// The element's content box, or the area a background layer paints, outside which nothing of the image shows.
    /// </summary>
    public DisplayRect Clip { get; }

    /// <summary>
    /// Whether this is a background layer (<c>background-image: url()</c>): a missing one shows nothing, not a broken image.
    /// </summary>
    public bool IsBackground { get; init; }

    /// <summary>The corner radii of <see cref="Clip"/>.</summary>
    public BoxRadii ClipRadii { get; init; }

    /// <summary>Whether a background's image repeats across <see cref="Clip"/> horizontally.</summary>
    public bool RepeatX { get; init; }

    /// <summary>Whether a background's image repeats across <see cref="Clip"/> vertically.</summary>
    public bool RepeatY { get; init; }

    /// <summary>The gap between horizontally repeated images (<c>background-repeat: space</c>).</summary>
    public float SpacingX { get; init; }

    /// <summary>The gap between vertically repeated images.</summary>
    public float SpacingY { get; init; }

    // The image store of the page whose list drew it: a frame's images stand in the list of the page around it.
    internal object? Store { get; set; }

    // The file of the style sheet a background's address is relative to; null for the document's own.
    internal string? Sheet { get; init; }

    /// <summary>How the pixels are sampled.</summary>
    public ImageInterpolation Interpolation { get; }

    /// <summary>
    /// The element's <c>alt</c> attribute, which a broken image shows beside its icon; null when the element has none.
    /// </summary>
    public string? AltText { get; init; }

    /// <summary>
    /// Whether the element's text runs from right to left: a broken image then has its icon at the right, and
    /// <see cref="AltText"/> begins beside it.
    /// </summary>
    public bool IsRightToLeft { get; init; }

    /// <summary>The element's font, for <see cref="AltText"/>.</summary>
    public FontHandle AltFont { get; init; }

    /// <summary>The baseline of <see cref="AltText"/>, on the content box's first line.</summary>
    public float AltBaseline { get; init; }

    /// <summary>The element's text colour, for <see cref="AltText"/>.</summary>
    public DisplayColor AltColor { get; init; }

    /// <summary>
    /// <see cref="AltText"/> as the runs it is drawn as, from the left: it begins at <paramref name="left"/>, or ends at
    /// <paramref name="right"/> when it runs from right to left.
    /// </summary>
    /// <param name="measurer">The page's.</param>
    /// <param name="left">The left edge of the room for it.</param>
    /// <param name="right">The right edge.</param>
    public IReadOnlyList<TextRunItem> GetAltRuns(ITextMeasurer measurer, float left, float right)
    {
        ArgumentNullException.ThrowIfNull(measurer);
        if (AltText is not { Length: > 0 } text)
            return [];
        long steps = 0;
        BidiRun[] parts = FieldRuns.Resolve(text, IsRightToLeft, ref steps) ?? [new BidiRun(0, text.Length, 0)];
        JoiningText? joining = parts is [{ Level: 0 }] ? null : new JoiningText(text, []);
        var runs = new List<TextRunItem>(parts.Length);
        float x = left;
        foreach (BidiRun part in parts)
        {
            string shown = text.Substring(part.Start, part.Length);
            TextRunContext? context = joining?.ContextOf(part.Start, part.Length, part.IsRightToLeft);
            float[] carets = new float[shown.Length + 1],
                advances = new float[shown.Length];
            if (context is null)
                measurer.MeasureRun(AltFont, shown, carets, out _);
            else
                measurer.MeasureRun(AltFont, shown, context, carets, out _);
            for (int i = 0; i < advances.Length; i++)
                advances[i] = carets[i + 1] - carets[i];
            runs.Add(new TextRunItem(Element, shown, AltFont, x, AltBaseline, advances, AltColor) { Context = context });
            x += carets[^1];
        }

        return IsRightToLeft ? [.. runs.Select(run => run.At(run.X + right - x))] : runs;
    }
}

/// <summary>One shadow of <c>text-shadow</c>.</summary>
/// <param name="OffsetX">The horizontal offset.</param>
/// <param name="OffsetY">The vertical offset.</param>
/// <param name="Blur">The blur radius.</param>
/// <param name="Color">The colour.</param>
public readonly record struct TextShadow(float OffsetX, float OffsetY, float Blur, DisplayColor Color);

/// <summary>
/// A run of text in one font and colour, set left to right from <see cref="X"/> on <see cref="Baseline"/>: each UTF-16
/// unit advances by its <see cref="Advances"/> entry (letter and word spacing and justification included; a unit inside
/// a cluster advances by zero). With a <see cref="Context"/> from right to left the first unit is the rightmost one, and the
/// others follow to its left. Its shadows are drawn first, the last one lowest.
/// </summary>
public sealed class TextRunItem : DisplayItem
{
    private readonly float[] _advances;

    internal TextRunItem(
        HtmlElement? element,
        string text,
        FontHandle font,
        float x,
        float baseline,
        float[] advances,
        DisplayColor color
    )
        : base(element)
    {
        Text = text;
        Font = font;
        X = x;
        Baseline = baseline;
        _advances = advances;
        Color = color;
    }

    /// <summary>The text, after white-space processing and <c>text-transform</c>.</summary>
    public string Text { get; }

    /// <summary>
    /// The font, as the host's <see cref="ITextMeasurer"/> resolved it. Of text in a font of the page's own
    /// (<see cref="PageFont"/>) it is the one that stands in for it.
    /// </summary>
    public FontHandle Font { get; }

    /// <summary>
    /// The font of the page's own that the run is set in, which gives the glyphs to paint; null for text in a font of the host.
    /// </summary>
    public PageTextFont? PageFont { get; init; }

    /// <summary>
    /// The runs to paint in the place of this one, where its characters are in several fonts; empty for a run of one. Only the
    /// run of <see cref="DecorationItem.SkippedInk"/> has some: in a display list each is an item of its own.
    /// </summary>
    public IReadOnlyList<TextRunItem> Parts { get; init; } = [];

    /// <summary>
    /// The run's direction and the letters around it that it joins, to be shaped with; null for a run from left to right on its
    /// own.
    /// </summary>
    public TextRunContext? Context { get; init; }

    /// <summary>The run's left edge, whatever its direction.</summary>
    public float X { get; }

    /// <summary>The baseline's y.</summary>
    public float Baseline { get; }

    /// <summary>Each UTF-16 unit's advance, in the order of the text; as many as the text has units.</summary>
    public IReadOnlyList<float> Advances => _advances;

    /// <summary>The text colour.</summary>
    public DisplayColor Color { get; }

    /// <summary>The run's shadows, in the order <c>text-shadow</c> lists them (the first is on top).</summary>
    public IReadOnlyList<TextShadow> Shadows { get; init; } = [];

    // The DOM text node the run shows and each unit's offset in its data, for selection; null for generated text and a
    // hyphen. A field's text has no node, and offsets, into its value, only where text-transform moved its characters.
    // LineTop and LineBottom bound the run's line fragment.
    internal HtmlTextNode? Node { get; init; }

    internal int[]? Offsets { get; init; }

    internal float LineTop { get; init; }

    internal float LineBottom { get; init; }

    internal TextRunItem With(DisplayColor color, IReadOnlyList<TextShadow>? shadows = null) => With(X, color, shadows);

    internal TextRunItem At(float x) => With(x, Color, null);

    private TextRunItem With(float x, DisplayColor color, IReadOnlyList<TextShadow>? shadows) =>
        new(Element, Text, Font, x, Baseline, _advances, color)
        {
            Shadows = shadows ?? Shadows,
            PageFont = PageFont,
            Parts = Parts,
            Context = Context,
            Node = Node,
            Offsets = Offsets,
            LineTop = LineTop,
            LineBottom = LineBottom,
        };

    internal TextRunItem In(FontHandle font, PageTextFont? pageFont, IReadOnlyList<TextRunItem>? parts = null, float down = 0) =>
        font == Font && pageFont is null && parts is null && down == 0
            ? this
            : new TextRunItem(Element, Text, font, X, Baseline + down, _advances, Color)
            {
                Shadows = Shadows,
                Context = Context,
                PageFont = pageFont,
                Parts = parts ?? [],
                Node = Node,
                Offsets = Offsets,
                LineTop = LineTop,
                LineBottom = LineBottom,
            };

    // The run from one of its characters to another, which has its left edge at x.
    internal TextRunItem Part(int from, int to, float x)
    {
        if (from == 0 && to == Text.Length)
            return this;
        return new TextRunItem(Element, Text[from..to], Font, x, Baseline, _advances[from..to], Color)
        {
            Shadows = Shadows,
            PageFont = PageFont,
            Context = TextRunContext.OfPart(Context, Text, from, to - from),
            Node = Node,
            Offsets = Offsets?[from..to],
            LineTop = LineTop,
            LineBottom = LineBottom,
        };
    }

    /// <summary>The run's width: the sum of its advances.</summary>
    public float Width
    {
        get
        {
            float sum = 0;
            foreach (float advance in _advances)
                sum += advance;
            return sum;
        }
    }
}

/// <summary>
/// A text decoration line (underline, overline or line-through) filling <see cref="Bounds"/> in its style. Its shadows,
/// those of its text, are drawn first, the last one lowest.
/// </summary>
public sealed class DecorationItem : DisplayItem
{
    internal DecorationItem(HtmlElement? element, DisplayRect bounds, DecorationLineStyle style, DisplayColor color)
        : base(element) => (Bounds, Style, Color) = (bounds, style, color);

    /// <summary>The line's extent: its length and its thickness.</summary>
    public DisplayRect Bounds { get; }

    /// <summary>The line style.</summary>
    public DecorationLineStyle Style { get; }

    /// <summary>The colour.</summary>
    public DisplayColor Color { get; }

    /// <summary>The line's shadows, in the order <c>text-shadow</c> lists them (the first is on top).</summary>
    public IReadOnlyList<TextShadow> Shadows { get; init; } = [];

    /// <summary>
    /// The letters the line and its shadows leave a gap around where they cross it (<c>text-decoration-skip-ink</c>), or
    /// null for a line without gaps. It is the text as it is drawn, with spaces in place of what the line runs through.
    /// </summary>
    public TextRunItem? SkippedInk { get; init; }

    /// <summary>How far a gap reaches past the letter on either side.</summary>
    public float InkMargin { get; init; }
}

/// <summary>The shape of a list marker the renderer draws rather than a character.</summary>
public enum MarkerShape
{
    /// <summary>A filled circle.</summary>
    Disc,

    /// <summary>A hollow circle.</summary>
    Circle,

    /// <summary>A filled square.</summary>
    Square,

    /// <summary>A filled triangle pointing down: an open <c>details</c> element's summary.</summary>
    DisclosureOpen,

    /// <summary>A filled triangle pointing right: a closed <c>details</c> element's summary.</summary>
    DisclosureClosed,

    /// <summary>A filled triangle pointing left: that summary in a page from right to left.</summary>
    DisclosureClosedLeft,
}

/// <summary>A list marker's symbol, filling or stroking the shape inscribed in <see cref="Bounds"/>.</summary>
public sealed class MarkerItem : DisplayItem
{
    internal MarkerItem(HtmlElement? element, DisplayRect bounds, MarkerShape shape, DisplayColor color)
        : base(element) => (Bounds, Shape, Color) = (bounds, shape, color);

    /// <summary>The symbol's square.</summary>
    public DisplayRect Bounds { get; }

    /// <summary>The shape.</summary>
    public MarkerShape Shape { get; }

    /// <summary>The colour.</summary>
    public DisplayColor Color { get; }
}

/// <summary>The kind of form control a <see cref="FormFieldItem"/> draws.</summary>
public enum FormFieldKind
{
    /// <summary>A one-line text input.</summary>
    TextField,

    /// <summary>A text area.</summary>
    TextArea,

    /// <summary>A drop-down select.</summary>
    Select,

    /// <summary>A select shown as a list.</summary>
    ListBox,

    /// <summary>A checkbox.</summary>
    CheckBox,

    /// <summary>A radio button.</summary>
    Radio,

    /// <summary>A range slider.</summary>
    Range,

    /// <summary>A colour well.</summary>
    Color,

    /// <summary>A progress bar.</summary>
    Progress,

    /// <summary>A meter.</summary>
    Meter,
}

/// <summary>
/// The part of a form control CSS does not draw (a check mark, a slider's track and thumb, a select's arrow, a field's
/// value), over the control's content box; its background and border are fills and borders before it.
/// </summary>
public sealed class FormFieldItem : DisplayItem
{
    internal FormFieldItem(HtmlElement? element, FormFieldKind kind, DisplayRect bounds, DisplayColor accent)
        : base(element) => (Kind, Bounds, Accent) = (kind, bounds, accent);

    /// <summary>The kind of control.</summary>
    public FormFieldKind Kind { get; }

    /// <summary>The control's content box.</summary>
    public DisplayRect Bounds { get; }

    /// <summary>The control's text colour, or its <c>accent-color</c> when one is set.</summary>
    public DisplayColor Accent { get; }

    /// <summary>
    /// Whether <see cref="Accent"/> comes from <c>accent-color</c>; when false a painter may use its own accent for the
    /// checked and filled parts, as browsers do for <c>accent-color: auto</c>.
    /// </summary>
    public bool HasAccentColor { get; init; }

    /// <summary>Whether the control is drawn in a dark colour scheme: its used <c>color-scheme</c>.</summary>
    public bool UsesDarkScheme { get; init; }

    /// <summary>Whether a checkbox or radio button is checked.</summary>
    public bool IsChecked { get; init; }

    /// <summary>Whether a checkbox shows a dash in place of its check mark, whatever <see cref="IsChecked"/> says.</summary>
    public bool IsIndeterminate { get; init; }

    /// <summary>Whether the control is disabled.</summary>
    public bool IsDisabled { get; init; }

    /// <summary>
    /// Whether the control runs from right to left: a range, a progress bar and a meter then start at their right end, and a
    /// select's arrow is at its left.
    /// </summary>
    public bool IsRightToLeft { get; init; }

    /// <summary>
    /// Where a range's thumb, a progress bar's or a meter's fill stands, from 0 at the start to 1 at the end; 0 for other
    /// controls.
    /// </summary>
    public float Value { get; init; }

    /// <summary>How good a meter's value is, from its <c>low</c>, <c>high</c> and <c>optimum</c>.</summary>
    public GaugeLevel Level { get; init; }

    /// <summary>
    /// The text the control shows: a text field's value (masked for a password) or placeholder, a select's chosen
    /// option; null for none. The text is also drawn as runs after this item, clipped to <see cref="Bounds"/>.
    /// </summary>
    public string? Text { get; init; }

    /// <summary>Whether <see cref="Text"/> is the placeholder, shown because the field is empty.</summary>
    public bool IsPlaceholder { get; init; }

    private const float RangeThumbSize = 16;

    /// <summary>
    /// Where a range's thumb stands, for a painter and for the page that follows its drag: 16 by 16, inside the control at
    /// either end, and centred over it where it is lower.
    /// </summary>
    /// <param name="bounds">The control's <see cref="Bounds"/>.</param>
    /// <param name="value">The control's <see cref="Value"/>.</param>
    /// <param name="isRightToLeft">Whether the range starts at its right end (<see cref="IsRightToLeft"/>).</param>
    /// <returns>The thumb's box.</returns>
    public static DisplayRect RangeThumb(DisplayRect bounds, float value, bool isRightToLeft = false) =>
        new(
            bounds.X + Math.Clamp(isRightToLeft ? 1 - value : value, 0, 1) * Math.Max(0, bounds.Width - RangeThumbSize),
            bounds.Y + (bounds.Height - RangeThumbSize) / 2,
            RangeThumbSize,
            RangeThumbSize
        );

    // The value of a range whose thumb has its centre at a place.
    internal static double RangeValueAt(DisplayRect bounds, double x, bool isRightToLeft)
    {
        double way = bounds.Width - RangeThumbSize;
        if (way <= 0)
            return 0;
        double at = Math.Clamp((x - bounds.X - RangeThumbSize / 2) / way, 0, 1);
        return isRightToLeft ? 1 - at : at;
    }
}

/// <summary>How good a meter's value is: whether it lies in the range that holds the optimum, next to it or beyond.</summary>
public enum GaugeLevel
{
    /// <summary>In the range that holds the optimum, drawn green.</summary>
    Optimum,

    /// <summary>In a range next to it, drawn yellow.</summary>
    Suboptimum,

    /// <summary>In the range farthest from it, drawn red.</summary>
    Poor,
}

/// <summary>
/// Starts a clip to text, for a background layer with <c>background-clip: text</c>: until the matching
/// <see cref="PopItem"/>, nothing is drawn outside the letters and lines of <see cref="Shapes"/>, whatever their colours.
/// </summary>
public sealed class PushTextClipItem : DisplayItem
{
    internal PushTextClipItem(HtmlElement? element, DisplayRect bounds, IReadOnlyList<DisplayItem> shapes)
        : base(element) => (Bounds, Shapes) = (bounds, shapes);

    /// <summary>The box of the background.</summary>
    public DisplayRect Bounds { get; }

    /// <summary>
    /// The <see cref="TextRunItem"/>s and <see cref="DecorationItem"/>s inside the box, which the list draws later; those of vertical
    /// text between the <see cref="PushTransformItem"/> that turns them and its <see cref="PopItem"/>.
    /// </summary>
    public IReadOnlyList<DisplayItem> Shapes { get; }
}

/// <summary>
/// Starts a clip: until the matching <see cref="PopItem"/>, nothing is drawn outside the <see cref="Shape"/>, or where there is
/// none outside the rounded rectangle.
/// </summary>
public sealed class PushClipItem : DisplayItem
{
    internal PushClipItem(HtmlElement? element, DisplayRect bounds, BoxRadii radii)
        : base(element) => (Bounds, Radii) = (bounds, radii);

    internal PushClipItem(HtmlElement? element, DisplayShape shape)
        : base(element) => (Bounds, Shape) = (shape.Bounds, shape);

    /// <summary>The clip rectangle, around the <see cref="Shape"/> where there is one.</summary>
    public DisplayRect Bounds { get; }

    /// <summary>Its corner radii.</summary>
    public BoxRadii Radii { get; }

    /// <summary>The polygon or path of a <c>clip-path</c>; null for a rounded rectangle.</summary>
    public DisplayShape? Shape { get; }

    internal bool Contains(float x, float y) => Shape?.Contains(x, y) ?? Radii.Contains(Bounds, x, y);
}

/// <summary>
/// Starts a scroll container's content: a clip to its scrollport (the padding box) until the matching
/// <see cref="PopItem"/>. The content between is already drawn at the container's scroll offset; the offsets and
/// scrollable size let a host draw scrollbars.
/// </summary>
public sealed class PushScrollItem : DisplayItem
{
    internal PushScrollItem(
        HtmlElement? element,
        DisplayRect viewport,
        BoxRadii radii,
        float scrollX,
        float scrollY,
        float scrollWidth,
        float scrollHeight
    )
        : base(element)
    {
        Viewport = viewport;
        Radii = radii;
        ScrollX = scrollX;
        ScrollY = scrollY;
        ScrollWidth = scrollWidth;
        ScrollHeight = scrollHeight;
    }

    /// <summary>The scrollport: the container's padding box.</summary>
    public DisplayRect Viewport { get; }

    /// <summary>The scrollport's corner radii.</summary>
    public BoxRadii Radii { get; }

    /// <summary>The horizontal scroll offset.</summary>
    public float ScrollX { get; }

    /// <summary>The vertical scroll offset.</summary>
    public float ScrollY { get; }

    /// <summary>The scrollable area's width, at least the scrollport's.</summary>
    public float ScrollWidth { get; }

    /// <summary>The scrollable area's height, at least the scrollport's.</summary>
    public float ScrollHeight { get; }

    /// <summary>Whether the container's scrollbars are dark: its used <c>color-scheme</c>.</summary>
    public bool UsesDarkScheme { get; init; }
}

// Where an iframe shows its page: the page runtime puts that page's items there. Nothing is drawn for one without a page.
internal sealed class FrameItem(HtmlElement element, DisplayRect bounds, BoxRadii radii, bool usesDarkScheme)
    : DisplayItem(element)
{
    public DisplayRect Bounds { get; } = bounds;

    public BoxRadii Radii { get; } = radii;

    public bool UsesDarkScheme { get; } = usesDarkScheme;
}

/// <summary>
/// Starts an opacity group: the items until the matching <see cref="PopItem"/> are drawn together, then blended with
/// this opacity.
/// </summary>
public sealed class PushOpacityItem : DisplayItem
{
    internal PushOpacityItem(HtmlElement? element, float opacity)
        : base(element) => Opacity = opacity;

    /// <summary>The group's opacity, from 0 to 1.</summary>
    public float Opacity { get; }
}

/// <summary>
/// Starts a transform: the items until the matching <see cref="PopItem"/> are in a space that this matrix maps into the
/// enclosing one (row vectors, as <see cref="Matrix3x2"/> applies them).
/// </summary>
public sealed class PushTransformItem : DisplayItem
{
    internal PushTransformItem(HtmlElement? element, Matrix3x2 transform)
        : base(element) => Transform = transform;

    /// <summary>The matrix, with the transform origin already applied.</summary>
    public Matrix3x2 Transform { get; }
}

/// <summary>Ends the most recent group that has not ended.</summary>
public sealed class PopItem : DisplayItem
{
    internal static readonly PopItem Instance = new();

    private PopItem()
        : base(null) { }
}
