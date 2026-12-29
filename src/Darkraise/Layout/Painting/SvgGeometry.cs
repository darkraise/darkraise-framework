using System.Numerics;
using Darkraise.Css;
using Darkraise.Css.Values;

namespace Darkraise.Layout.Painting;

/// <summary>
/// What the page's style sheets say of the place and size of an inline svg's elements: SVG 2's geometry properties and the
/// transform properties. Each stands in for the attribute of its name where a rule or the <c>style</c> attribute sets it.
/// </summary>
internal static class SvgGeometry
{
    private static readonly CssProperty TransformBox = CssProperties.Find("transform-box")!;

    /// <summary>The geometry properties, whose attributes have the same names.</summary>
    internal static readonly CssProperty[] Lengths =
    [
        .. new[] { "x", "y", "width", "height", "cx", "cy", "r", "rx", "ry" }.Select(name => CssProperties.Find(name)!),
    ];

    /// <summary>
    /// Whether an element of a name has a geometry property; others have the attribute alone, as a nested svg has in Chrome.
    /// </summary>
    internal static bool Takes(string element, string property) =>
        property switch
        {
            "x" or "y" => element is "rect" or "image" or "use",
            "width" or "height" => element is "rect" or "image",
            "cx" or "cy" => element is "circle" or "ellipse",
            "r" => element is "circle",
            "rx" or "ry" => element is "ellipse" or "rect",
            _ => false,
        };

    /// <summary>What a percentage of a geometry property or attribute is of, in a view of a size.</summary>
    internal static float Basis(string property, Vector2 view) =>
        property switch
        {
            "x" or "width" or "cx" or "rx" or "x1" or "x2" => view.X,
            "y" or "height" or "cy" or "ry" or "y1" or "y2" => view.Y,
            _ => view.Length() / MathF.Sqrt(2),
        };

    /// <summary>
    /// The length the style gives a geometry property, null for <c>auto</c>; false when the attribute gives it.
    /// </summary>
    internal static bool TryLength(ComputedStyle style, string element, CssProperty property, Vector2 view, out float? length)
    {
        length = null;
        if (!style.IsDeclared(property) || !Takes(element, property.Name))
            return false;
        if (
            style.Get(property) is CssNumeric numeric
            && (float)numeric.Resolve(style.Lengths, Basis(property.Name, view)) is var value
            && float.IsFinite(value)
        )
            length = value;
        return true;
    }

    /// <summary>Whether the style moves an element, or says about which point its <c>transform</c> attribute does.</summary>
    internal static bool Moves(ComputedStyle style) =>
        style.IsDeclared(PaintStyles.Transform)
        || style.IsDeclared(PaintStyles.TransformOrigin)
        || style.IsDeclared(PaintStyles.Translate)
        || style.IsDeclared(PaintStyles.Rotate)
        || style.IsDeclared(PaintStyles.Scale);

    /// <summary>Whether what moves an element depends on its own box.</summary>
    internal static bool IsAboutOwnBox(ComputedStyle style) => style.Keyword(TransformBox) == "fill-box";

    /// <summary>
    /// The matrix that moves an element (CSS Transforms 1 §8): about the start of its nearest view, or of its own box, unless
    /// <c>transform-origin</c> is set.
    /// </summary>
    internal static Matrix3x2 Transform(ComputedStyle style, Matrix3x2 attribute, Vector2 view, LayoutRect? own)
    {
        LayoutRect box = IsAboutOwnBox(style) ? own ?? default : new LayoutRect(0, 0, view.X, view.Y);
        Vector2 origin = style.IsDeclared(PaintStyles.TransformOrigin) ? style.OriginIn(box.Width, box.Height) : Vector2.Zero;
        Matrix3x2 list = style.IsDeclared(PaintStyles.Transform) ? style.TransformList(box.Width, box.Height) : attribute;
        return style.TransformAbout(new Vector2(box.X, box.Y) + origin, list, box.Width, box.Height);
    }
}
