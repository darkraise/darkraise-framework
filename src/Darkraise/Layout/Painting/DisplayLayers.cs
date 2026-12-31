using System.Numerics;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout.Painting;

/// <summary>What a <see cref="DisplayFilter"/> does to a picture.</summary>
public enum DisplayFilterKind
{
    /// <summary>A Gaussian blur of <see cref="DisplayFilter.Deviation"/>.</summary>
    Blur,

    /// <summary>
    /// The picture over its own shape in <see cref="DisplayFilter.Color"/>, moved by <see cref="DisplayFilter.OffsetX"/> and
    /// <see cref="DisplayFilter.OffsetY"/> and blurred.
    /// </summary>
    DropShadow,

    /// <summary>Each pixel's colour through <see cref="DisplayFilter.Matrix"/>, then limited to 0 to 1.</summary>
    ColorMatrix,
}

/// <summary>One function of <c>filter</c> or <c>backdrop-filter</c>.</summary>
public sealed class DisplayFilter
{
    private readonly float[] _matrix = [];

    private DisplayFilter(DisplayFilterKind kind) => Kind = kind;

    private DisplayFilter(float[] matrix)
        : this(DisplayFilterKind.ColorMatrix) => _matrix = matrix;

    /// <summary>What the function does.</summary>
    public DisplayFilterKind Kind { get; }

    /// <summary>The Gaussian's standard deviation in CSS pixels, of a blur or a shadow; 0 for a sharp shadow.</summary>
    public float Deviation { get; private init; }

    /// <summary>A shadow's horizontal offset.</summary>
    public float OffsetX { get; private init; }

    /// <summary>A shadow's vertical offset.</summary>
    public float OffsetY { get; private init; }

    /// <summary>A shadow's colour.</summary>
    public DisplayColor Color { get; private init; }

    /// <summary>
    /// A colour function's twenty factors, as in SVG's <c>feColorMatrix</c>: a row each for the red, green, blue and alpha that
    /// come out, and in it the factors of the red, green, blue and alpha that go in, not premultiplied and from 0 to 1, and
    /// what is added. Empty for the other kinds.
    /// </summary>
    public IReadOnlyList<float> Matrix => _matrix;

    // How far past a picture its blur shows.
    private const float ReachPerDeviation = 3;

    internal static DisplayFilter Blurring(float deviation) => new(DisplayFilterKind.Blur) { Deviation = deviation };

    internal static DisplayFilter Shadow(float x, float y, float deviation, DisplayColor color) =>
        new(DisplayFilterKind.DropShadow)
        {
            OffsetX = x,
            OffsetY = y,
            Deviation = deviation,
            Color = color,
        };

    // The matrix of a colour function (Filter Effects 1 §9.2), or null when it changes nothing.
    internal static DisplayFilter? OfColors(string name, float amount)
    {
        const float red = 0.2126f;
        const float green = 0.7152f;
        const float blue = 0.0722f;
        float left = 1 - amount;
        switch (name)
        {
            case "brightness" when amount != 1:
                return Scaled(amount, 0, 1);
            case "contrast" when amount != 1:
                return Scaled(amount, 0.5f - 0.5f * amount, 1);
            case "invert" when amount != 0:
                return Scaled(1 - 2 * amount, amount, 1);
            case "opacity" when amount != 1:
                return Scaled(1, 0, amount);
            case "grayscale" when amount != 0:
                return Saturated(red, green, blue, left);
            // The factors of feColorMatrix's saturate have three digits.
            case "saturate" when amount != 1:
                return Saturated(0.213f, 0.715f, 0.072f, amount);
            case "sepia" when amount != 0:
                return new DisplayFilter([
                    0.393f + 0.607f * left,
                    0.769f - 0.769f * left,
                    0.189f - 0.189f * left,
                    0,
                    0,
                    0.349f - 0.349f * left,
                    0.686f + 0.314f * left,
                    0.168f - 0.168f * left,
                    0,
                    0,
                    0.272f - 0.272f * left,
                    0.534f - 0.534f * left,
                    0.131f + 0.869f * left,
                    0,
                    0,
                    0,
                    0,
                    0,
                    1,
                    0,
                ]);
            case "hue-rotate" when amount % 360 != 0:
                (float sin, float cos) = MathF.SinCos(amount % 360 * MathF.PI / 180);
                return new DisplayFilter([
                    0.213f + cos * 0.787f - sin * 0.213f,
                    0.715f - cos * 0.715f - sin * 0.715f,
                    0.072f - cos * 0.072f + sin * 0.928f,
                    0,
                    0,
                    0.213f - cos * 0.213f + sin * 0.143f,
                    0.715f + cos * 0.285f + sin * 0.140f,
                    0.072f - cos * 0.072f - sin * 0.283f,
                    0,
                    0,
                    0.213f - cos * 0.213f - sin * 0.787f,
                    0.715f - cos * 0.715f + sin * 0.715f,
                    0.072f + cos * 0.928f + sin * 0.072f,
                    0,
                    0,
                    0,
                    0,
                    0,
                    1,
                    0,
                ]);
            default:
                return null;
        }
    }

    private static DisplayFilter Scaled(float factor, float added, float alpha) =>
        new([factor, 0, 0, 0, added, 0, factor, 0, 0, added, 0, 0, factor, 0, added, 0, 0, 0, alpha, 0]);

    private static DisplayFilter Saturated(float red, float green, float blue, float amount)
    {
        float left = 1 - amount;
        return new DisplayFilter([
            red * left + amount,
            green * left,
            blue * left,
            0,
            0,
            red * left,
            green * left + amount,
            blue * left,
            0,
            0,
            red * left,
            green * left,
            blue * left + amount,
            0,
            0,
            0,
            0,
            0,
            1,
            0,
        ]);
    }

    /// <summary>Where a picture that fills a rectangle shows after the function.</summary>
    /// <param name="bounds">The rectangle.</param>
    /// <returns>The rectangle, grown by three deviations of a blur, and with a shadow's.</returns>
    public DisplayRect Spread(DisplayRect bounds)
    {
        if (Kind == DisplayFilterKind.ColorMatrix || bounds.IsEmpty)
            return bounds;
        float reach = ReachPerDeviation * Deviation;
        var blurred = new DisplayRect(
            bounds.X + OffsetX - reach,
            bounds.Y + OffsetY - reach,
            bounds.Width + 2 * reach,
            bounds.Height + 2 * reach
        );
        return Kind == DisplayFilterKind.Blur ? blurred : LayerBounds.Union(bounds, blurred);
    }

    /// <summary>What has to be drawn of a picture for a rectangle of the function's result.</summary>
    /// <param name="shown">The rectangle that is shown.</param>
    /// <returns>The rectangle with all from which a blur or a shadow reaches into it.</returns>
    public DisplayRect Source(DisplayRect shown) =>
        Kind switch
        {
            DisplayFilterKind.ColorMatrix => shown,
            DisplayFilterKind.Blur => Spread(shown),
            _ => Shadow(-OffsetX, -OffsetY, Deviation, Color).Spread(shown),
        };
}

/// <summary>How a layer's colours join those under it: <c>mix-blend-mode</c>.</summary>
public enum DisplayBlend
{
    /// <summary>The layer lies over what is under it.</summary>
    Normal,

    /// <summary><c>multiply</c>.</summary>
    Multiply,

    /// <summary><c>screen</c>.</summary>
    Screen,

    /// <summary><c>overlay</c>.</summary>
    Overlay,

    /// <summary><c>darken</c>.</summary>
    Darken,

    /// <summary><c>lighten</c>.</summary>
    Lighten,

    /// <summary><c>color-dodge</c>.</summary>
    ColorDodge,

    /// <summary><c>color-burn</c>.</summary>
    ColorBurn,

    /// <summary><c>hard-light</c>.</summary>
    HardLight,

    /// <summary><c>soft-light</c>.</summary>
    SoftLight,

    /// <summary><c>difference</c>.</summary>
    Difference,

    /// <summary><c>exclusion</c>.</summary>
    Exclusion,

    /// <summary><c>hue</c>.</summary>
    Hue,

    /// <summary><c>saturation</c>.</summary>
    Saturation,

    /// <summary><c>color</c>.</summary>
    Color,

    /// <summary><c>luminosity</c>.</summary>
    Luminosity,

    /// <summary><c>plus-lighter</c>: the sum of both.</summary>
    PlusLighter,
}

/// <summary>How a mask's layer joins the ones listed after it: <c>mask-composite</c>.</summary>
public enum MaskComposite
{
    /// <summary>The layer lies over them.</summary>
    Add,

    /// <summary>The layer where they are not.</summary>
    Subtract,

    /// <summary>The layer where they are, too.</summary>
    Intersect,

    /// <summary>Each where the other is not.</summary>
    Exclude,
}

/// <summary>One layer of a <c>mask</c>, of which the alpha counts.</summary>
/// <param name="Image">
/// The <see cref="GradientItem"/> or <see cref="ImageItem"/> to draw; null, as for a picture that did not load, for a layer that
/// is transparent throughout.
/// </param>
/// <param name="Composite">How it joins the layers after it.</param>
public readonly record struct MaskLayer(DisplayItem? Image, MaskComposite Composite);

/// <summary>
/// Starts a layer: the items until the matching <see cref="PopItem"/> are drawn together into a transparent picture. It goes
/// through <see cref="Filters"/>, lies over what is under it filtered by <see cref="BackdropFilters"/>, is cut to
/// <see cref="Mask"/>, and is then blended in with <see cref="Blend"/> and <see cref="Opacity"/>. A host without such pictures
/// draws the items as they are, with the opacity.
/// </summary>
public sealed class PushLayerItem : DisplayItem
{
    internal PushLayerItem(HtmlElement? element)
        : base(element) { }

    /// <summary>
    /// What the items cover, before the filters: a host need not draw more. What a backdrop filter covers is
    /// <see cref="BackdropBounds"/>.
    /// </summary>
    public DisplayRect Bounds { get; internal set; }

    /// <summary>The functions of <c>filter</c>, the first one first.</summary>
    public IReadOnlyList<DisplayFilter> Filters { get; init; } = [];

    /// <summary>The functions of <c>backdrop-filter</c>, for what is under the layer inside <see cref="BackdropBounds"/>.</summary>
    public IReadOnlyList<DisplayFilter> BackdropFilters { get; init; } = [];

    /// <summary>The element's border box.</summary>
    public DisplayRect BackdropBounds { get; init; }

    /// <summary>Its corner radii.</summary>
    public BoxRadii BackdropRadii { get; init; }

    /// <summary>The mask's layers, the topmost first; empty without a mask.</summary>
    public IReadOnlyList<MaskLayer> Mask { get; init; } = [];

    /// <summary>The layer's opacity, from 0 to 1.</summary>
    public float Opacity { get; init; } = 1;

    /// <summary>How the layer joins what is under it.</summary>
    public DisplayBlend Blend { get; init; }

    /// <summary>
    /// Whether an item inside the layer blends with what the layer shows so far, or filters it: the layer then needs a picture
    /// of its own even where its own effects do not.
    /// </summary>
    public bool IsReadInside { get; init; }
}

// What the items of each layer cover, found in one pass over a finished list.
internal static class LayerBounds
{
    private struct Group
    {
        internal DisplayItem? Start;
        internal DisplayRect Covered;
        internal bool Any;
    }

    internal static void Measure(IReadOnlyList<DisplayItem> items, Func<TextRunItem, DisplayRect> reach)
    {
        var open = new Stack<Group>();
        var group = default(Group);
        foreach (DisplayItem item in items)
        {
            if (
                item
                is PushClipItem
                    or PushTextClipItem
                    or PushScrollItem
                    or PushOpacityItem
                    or PushTransformItem
                    or PushLayerItem
            )
            {
                open.Push(group);
                group = new Group { Start = item };
            }
            else if (item is PopItem)
            {
                if (open.Count == 0)
                    return;
                Group ended = group;
                group = open.Pop();
                if (ended.Start is PushLayerItem layer)
                    layer.Bounds = ended.Covered;
                if (ended.Any || ended.Start is PushLayerItem { BackdropFilters.Count: > 0 })
                    Cover(ref group, After(ended));
            }
            else
                Cover(ref group, BoundsOf(item, reach));
        }
    }

    private static void Cover(ref Group group, DisplayRect rect)
    {
        if (rect.IsEmpty)
            return;
        group.Covered = group.Any ? Union(group.Covered, rect) : rect;
        group.Any = true;
    }

    private static DisplayRect After(Group ended)
    {
        switch (ended.Start)
        {
            case PushClipItem clip:
                return Common(ended.Covered, clip.Bounds);
            case PushTextClipItem clip:
                return Common(ended.Covered, clip.Bounds);
            case PushScrollItem scroll:
                // The scrollbars.
                return scroll.Viewport;
            case PushTransformItem { Transform: var m }:
                return Moved(ended.Covered, m);
            case PushLayerItem layer:
                DisplayRect covered = ended.Covered;
                foreach (DisplayFilter filter in layer.Filters)
                    covered = filter.Spread(covered);
                return layer.BackdropFilters.Count > 0 ? Union(covered, layer.BackdropBounds) : covered;
            default:
                return ended.Covered;
        }
    }

    private static DisplayRect Moved(DisplayRect rect, Matrix3x2 m)
    {
        Vector2 centre = Vector2.Transform(new Vector2(rect.X + rect.Width / 2, rect.Y + rect.Height / 2), m);
        float across = (Math.Abs(m.M11) * rect.Width + Math.Abs(m.M21) * rect.Height) / 2;
        float down = (Math.Abs(m.M12) * rect.Width + Math.Abs(m.M22) * rect.Height) / 2;
        return new DisplayRect(centre.X - across, centre.Y - down, 2 * across, 2 * down);
    }

    // Generous: what is drawn past it is cut off.
    private static DisplayRect BoundsOf(DisplayItem item, Func<TextRunItem, DisplayRect> reach)
    {
        switch (item)
        {
            case FillItem fill:
                return Grown(fill.Bounds, 1);
            case BorderItem border:
                return Grown(border.Bounds, 1);
            case GradientItem gradient:
                return Grown(gradient.Bounds, 1);
            case ImageItem image:
                return Grown(image.Clip, 1);
            case MarkerItem marker:
                return Grown(marker.Bounds, 1);
            // A slider's thumb and a focus ring lie past the field.
            case FormFieldItem field:
                return Grown(field.Bounds, 16);
            case BoxShadowItem { IsInset: true } inset:
                return Grown(inset.Bounds, 1);
            case BoxShadowItem shadow:
                return Offset(
                    Grown(shadow.Bounds, Math.Max(0, shadow.Spread) + 1.5f * shadow.Blur + 1),
                    shadow.OffsetX,
                    shadow.OffsetY
                );
            case DecorationItem line:
                return WithShadows(Grown(line.Bounds, 3 * Math.Max(1, line.Bounds.Height)), line.Shadows);
            case TextRunItem run:
                return WithShadows(reach(run), run.Shadows);
            default:
                return default;
        }
    }

    private static DisplayRect WithShadows(DisplayRect rect, IReadOnlyList<TextShadow> shadows)
    {
        DisplayRect covered = rect;
        foreach (TextShadow shadow in shadows)
            covered = Union(covered, Offset(Grown(rect, 1.5f * shadow.Blur + 1), shadow.OffsetX, shadow.OffsetY));
        return covered;
    }

    private static DisplayRect Offset(DisplayRect rect, float x, float y) => rect with { X = rect.X + x, Y = rect.Y + y };

    private static DisplayRect Grown(DisplayRect rect, float by) =>
        new(rect.X - by, rect.Y - by, rect.Width + 2 * by, rect.Height + 2 * by);

    internal static DisplayRect Union(DisplayRect a, DisplayRect b)
    {
        float x = Math.Min(a.X, b.X);
        float y = Math.Min(a.Y, b.Y);
        return new DisplayRect(x, y, Math.Max(a.Right, b.Right) - x, Math.Max(a.Bottom, b.Bottom) - y);
    }

    private static DisplayRect Common(DisplayRect a, DisplayRect b)
    {
        float x = Math.Max(a.X, b.X);
        float y = Math.Max(a.Y, b.Y);
        return new DisplayRect(x, y, Math.Max(0, Math.Min(a.Right, b.Right) - x), Math.Max(0, Math.Min(a.Bottom, b.Bottom) - y));
    }
}
