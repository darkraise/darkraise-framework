using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Values;

namespace Darkraise.Layout;

/// <summary>
/// Size containment (CSS Containment 3 §3) as <c>container-type</c> asks for it: a box as wide, and with <c>size</c> as high, as
/// it would be empty, so that what is in it can be styled by its size.
/// </summary>
internal static class Containment
{
    private static readonly CssProperty ContainerType = CssProperties.Find("container-type")!;

    // While a box is laid out its width is the length of its lines, and its height how far they reach.
    internal static bool ContainsWidth(this LayoutBox box) =>
        box.Style.Get(ContainerType) is not CssKeyword { Name: "normal" } && IsEligible(box);

    internal static bool ContainsHeight(this LayoutBox box) =>
        box.Style.Get(ContainerType) is CssKeyword { Name: "size" } && IsEligible(box);

    // Unlike a size, whatever its box is, but not where it has none.
    internal static bool ContainsStyle(ComputedStyle style) =>
        style.Get(ContainerType) is not CssKeyword { Name: "normal" } && style.Keyword(BoxStyles.Display) != "contents";

    // An inline box, a table and its parts, but for a caption, are of the size their content gives them.
    private static bool IsEligible(LayoutBox box) =>
        box is { IsAnonymous: false, Kind: BoxKind.Block or BoxKind.Atomic, Replaced: ReplacedKind.None, Table: null }
        && box.Part is TablePart.None or TablePart.Caption;

    // What the queries and units of its descendants are of; nothing for a box that is not contained, or no box at all.
    internal static ContainerSize SizeOf(LayoutBox? box)
    {
        if (box is null || !box.ContainsWidth())
            return default;
        double perPixel = new LayoutUnits(box.Style).PerPixel;
        bool isBoth = box.ContainsHeight();
        return new ContainerSize(
            isBoth || !box.Flow.IsVertical ? Whole(box.ContentWidth) : null,
            isBoth || box.Flow.IsVertical ? Whole(box.ContentHeight) : null
        );

        // Chrome's sizes are whole units, which a float's error would put on the other side of a condition.
        double Whole(double pixels) => Math.Round(pixels * perPixel) / perPixel;
    }
}
