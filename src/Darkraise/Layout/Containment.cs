using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Values;

namespace Darkraise.Layout;

/// <summary>
/// Containment (CSS Containment 3 §3) as <c>contain</c>, <c>content-visibility</c> and <c>container-type</c> ask for it, and what <c>will-change</c> says
/// before it is so. A box of contained size is as wide, and perhaps as high, as it would be empty.
/// </summary>
internal static class Containment
{
    private static readonly CssProperty ContainerType = CssProperties.Find("container-type")!;
    private static readonly CssProperty Contain = CssProperties.Find("contain")!;
    internal static readonly CssProperty ContentVisibility = CssProperties.Find("content-visibility")!;
    private static readonly CssProperty WillChange = CssProperties.Find("will-change")!;

    [Flags]
    private enum Kinds
    {
        None = 0,
        Width = 1,
        Height = 2,
        Layout = 4,
        Style = 8,
        Paint = 16,
    }

    private static Kinds KindsOf(ComputedStyle style) =>
        Asked(style)
        | style.Keyword(ContentVisibility) switch
        {
            "auto" => Kinds.Layout | Kinds.Style | Kinds.Paint,
            "hidden" => Kinds.Width | Kinds.Height | Kinds.Layout | Kinds.Style | Kinds.Paint,
            _ => Kinds.None,
        };

    private static Kinds Asked(ComputedStyle style)
    {
        switch (style.Get(Contain))
        {
            case CssKeyword { Name: "strict" }:
                return Kinds.Width | Kinds.Height | Kinds.Layout | Kinds.Style | Kinds.Paint;
            case CssKeyword { Name: "content" }:
                return Kinds.Layout | Kinds.Style | Kinds.Paint;
            case CssValueList words:
                Kinds kinds = Kinds.None;
                foreach (CssValue word in words.Items)
                    kinds |= ((CssKeyword)word).Name switch
                    {
                        "size" => Kinds.Width | Kinds.Height,
                        "inline-size" => Kinds.Width,
                        "layout" => Kinds.Layout,
                        "style" => Kinds.Style,
                        _ => Kinds.Paint,
                    };
                return kinds;
            default:
                return Kinds.None;
        }
    }

    // While a box is laid out its width is the length of its lines, and its height how far they reach.
    internal static bool ContainsWidth(this LayoutBox box) =>
        (box.Style.Get(ContainerType) is not CssKeyword { Name: "normal" } || (KindsOf(box.Style) & Kinds.Width) != 0)
        && IsEligible(box);

    internal static bool ContainsHeight(this LayoutBox box) =>
        (box.Style.Get(ContainerType) is CssKeyword { Name: "size" } || (KindsOf(box.Style) & Kinds.Height) != 0)
        && IsEligible(box);

    // One whose size its content may ask for has its margins to itself, as Chrome does it; contain alone does not ask for that.
    internal static bool IsQueryContainer(this LayoutBox box) =>
        box.Style.Get(ContainerType) is not CssKeyword { Name: "normal" } && IsEligible(box);

    // Unlike a size, whatever its box is, but not where it has none.
    internal static bool ContainsStyle(ComputedStyle style) =>
        (style.Get(ContainerType) is not CssKeyword { Name: "normal" } || (KindsOf(style) & Kinds.Style) != 0)
        && style.Keyword(BoxStyles.Display) != "contents";

    // Layout and paint containment have no effect on an inline box and on the inner parts of a table.
    private static bool ContainsAny(LayoutBox box, Kinds kinds) =>
        (KindsOf(box.Style) & kinds) != 0
        && box is { IsAnonymous: false, Kind: BoxKind.Block or BoxKind.Atomic }
        && box.Part is not (TablePart.Row or TablePart.RowGroup);

    internal static bool HidesContent(LayoutBox box) => box.Style.Keyword(ContentVisibility) == "hidden" && IsEligible(box);

    internal static bool ContainsLayoutOrPaint(this LayoutBox box) => ContainsAny(box, Kinds.Layout | Kinds.Paint);

    // Layout containment leaves a box without a baseline of its content.
    internal static bool HidesBaseline(this LayoutBox box) => ContainsAny(box, Kinds.Layout);

    // Nothing in the box is seen outside of its padding box.
    internal static bool ContainsPaint(this LayoutBox box) => ContainsAny(box, Kinds.Paint);

    // A change to come is one already for what the property would make of the box (CSS Will Change 1 §2.1).
    internal static bool MayTransform(ComputedStyle style) =>
        WillChangeOne(
            style,
            static name =>
                name
                    is "transform"
                        or "translate"
                        or "rotate"
                        or "scale"
                        or "perspective"
                        or "transform-style"
                        or "filter"
                        or "backdrop-filter"
                        or "contain"
        );

    internal static bool MayBePositioned(ComputedStyle style) => WillChangeOne(style, static name => name == "position");

    internal static bool MayStack(ComputedStyle style) =>
        WillChangeOne(
            style,
            static name =>
                name
                    is "opacity"
                        or "position"
                        or "clip-path"
                        or "mask"
                        or "mask-image"
                        or "mix-blend-mode"
                        or "isolation"
                        or "offset-path"
                        or "view-transition-name"
        ) || MayTransform(style);

    private static bool WillChangeOne(ComputedStyle style, Func<string, bool> isAsked)
    {
        if (style.Get(WillChange) is CssValueList names)
            foreach (CssValue name in names.Items)
                if (isAsked(Unprefixed(((CssCustomIdent)name).Name)))
                    return true;
        return false;
    }

    private static string Unprefixed(string name) =>
        name.StartsWith("-webkit-", StringComparison.Ordinal) ? name["-webkit-".Length..] : name;

    // An inline box, a table and its parts, but for a caption, are of the size their content gives them.
    private static bool IsEligible(LayoutBox box) =>
        box is { IsAnonymous: false, Kind: BoxKind.Block or BoxKind.Atomic, Replaced: ReplacedKind.None, Table: null }
        && box.Part is TablePart.None or TablePart.Caption;

    // What the queries and units of its descendants are of; nothing for a box that is not contained, or no box at all.
    internal static ContainerSize SizeOf(LayoutBox? box)
    {
        if (box is null || box.Style.Get(ContainerType) is CssKeyword { Name: "normal" } || !box.ContainsWidth())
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
