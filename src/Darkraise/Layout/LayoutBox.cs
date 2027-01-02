using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

internal enum BoxKind : byte
{
    // A block-level block container (block, list-item, flow-root, flex, grid; table until its layout exists).
    Block,

    // A non-atomic inline box (span), whose children are inline-level, or block-level for a block inside an inline.
    Inline,

    // An atomic inline: an inline-block, or a replaced element.
    Atomic,

    // A text node's text, or generated content; styled by its parent.
    Text,

    // A forced line break (br).
    LineBreak,
}

// The part of a table a box is (CSS 2.1 §17.2): its display for an element, its role for an anonymous box.
internal enum TablePart : byte
{
    None,
    Table,
    Caption,
    RowGroup,
    Row,
    Cell,
    Column,
    ColumnGroup,
}

/// <summary>Edges of a box in CSS pixels: margins, borders or padding.</summary>
internal readonly record struct BoxEdges(float Top, float Right, float Bottom, float Left)
{
    internal float Horizontal => Left + Right;

    internal float Vertical => Top + Bottom;
}

// Which of a box's edges its static position is for: the box then lies after the point, around it or before it.
internal enum StaticEdge : byte
{
    Start,
    Center,
    End,
}

internal static class StaticEdges
{
    internal static StaticEdge Opposite(this StaticEdge edge) => (StaticEdge)(StaticEdge.End - edge);

    // An alignment along the lines of a container, its left and right given as the start and the end they are there.
    internal static string ToLogical(string alignment, StyleFlow container)
    {
        if (!container.IsRightToLeft)
            return alignment;
        if (alignment.EndsWith("left", StringComparison.Ordinal))
            return alignment[..^4] + "end";
        return alignment.EndsWith("right", StringComparison.Ordinal) ? alignment[..^5] + "start" : alignment;
    }
}

// justify-self of a block in a block container: the edge it is put at, whether it then stays inside the container, and whether
// an auto width is its content's or, whatever a ratio makes of the height, the container's.
internal readonly record struct Justification(
    StaticEdge Edge,
    bool IsSafe,
    bool FitsContent,
    bool Stretches = false,
    EdgeBasis Basis = EdgeBasis.Container
);

/// <summary>What the start and the end of an alignment go by: the container's direction, the box's own, or neither (left and right).</summary>
internal enum EdgeBasis : byte
{
    Container,
    Own,
    Physical,
}

/// <summary>
/// One axis of a grid as laid out: each track's size, the index of the template's first track (implicit ones may come
/// before it) and how often an auto repetition repeated.
/// </summary>
internal sealed record UsedTracks(float[] Sizes, int First, int Repetitions)
{
    // They are those of the grid around it.
    internal bool IsSubgrid { get; init; }
}

/// <summary>A rectangle in CSS pixels.</summary>
internal readonly record struct LayoutRect(float X, float Y, float Width, float Height)
{
    internal float Right => X + Width;

    internal float Bottom => Y + Height;

    internal LayoutRect Offset(float dx, float dy) => new(X + dx, Y + dy, Width, Height);

    internal LayoutRect Union(LayoutRect other)
    {
        float left = Math.Min(X, other.X);
        float top = Math.Min(Y, other.Y);
        return new(left, top, Math.Max(Right, other.Right) - left, Math.Max(Bottom, other.Bottom) - top);
    }

    // As Chrome joins the parts of an element's box: one without a width or a height adds nothing.
    internal LayoutRect UnionShown(LayoutRect other) =>
        Width <= 0 || Height <= 0 ? other
        : other.Width <= 0 || other.Height <= 0 ? this
        : Union(other);
}

/// <summary>
/// A box of the box tree: what an element, a text node or a pseudo-element generates, with its layout results. Block
/// and atomic boxes are placed relative to the border box of the box they are laid out in (the block container that
/// holds them, or the block container whose lines hold them); fragments of inline and text boxes are relative to the
/// border box of the block container whose lines hold them.
/// </summary>
internal sealed class LayoutBox(BoxKind kind, ComputedStyle style, HtmlElement? element)
{
    internal BoxKind Kind { get; } = kind;

    // A restyle that moves nothing gives a box its new one (StyleRebinding).
    internal ComputedStyle Style { get; set; } = style;

    // Which way the box's own lines and children run: its style's flow, and for the root the body's (BoxFlows).
    internal StyleFlow Flow { get; set; }

    // The flow of the block, flex, grid or table container the box is in. It decides which margin gives way, where the static
    // position is and which side inline-start is of. An out-of-flow box's insets go by its ContainingBlock instead.
    internal StyleFlow OuterFlow { get; set; }

    // The border of flows the box is, for one whose lines lie another way than those of its container; null for any other box.
    internal FlowCrossing? Crossing { get; set; }

    // Whether an atomic inline stands on its line at a level (UAX #9) from right to left; null for a box that is on no line.
    internal bool? RunsToLeft { get; set; }

    // The side the box floats to; None for one in flow. Whether it is one that can float is the box tree's to say.
    internal FloatSides FloatSide => Style.FloatSide(OuterFlow);

    // The floats the box goes below.
    internal FloatSides ClearedSides => Style.ClearedSides(OuterFlow);

    // The element the box is for; null for an anonymous box, a text box and generated content.
    internal HtmlElement? Element { get; } = element;

    // The element the pointer hits on a box that is none of its element's own (a dialog's backdrop).
    internal HtmlElement? HitElement { get; init; }

    // A text box's DOM node; null for generated text.
    internal HtmlNode? Node { get; init; }

    // Where a text box's text starts in its node's, which a first letter splits.
    internal int NodeStart { get; init; }

    // A text box whose style is its box's, the ::first-letter's.
    internal bool IsInFirstLetter { get; init; }

    // The element whose ::before or ::after a generated text box is; null for any other box.
    internal HtmlElement? Origin { get; init; }

    // The element whose style, or whose pseudo-element's, a box with no Element, Node or Origin takes; null where that is its
    // parent's.
    internal HtmlElement? StyledBy { get; init; }

    internal string? Pseudo { get; init; }

    // An anonymous block: its non-inherited properties take their initial values.
    internal bool IsAnonymous { get; init; }

    // An anonymous block after a block in flow: its first line is not the first one of the element.
    internal bool FollowsBlock { get; init; }

    internal string Text { get; init; } = "";

    internal List<LayoutBox> Children { get; } = [];

    // A block or atomic box whose children are all inline-level: it lays them out in lines.
    internal bool ChildrenInline { get; set; }

    // A replaced element or form field: sized by its natural size and CSS, with no children.
    internal ReplacedKind Replaced { get; init; }

    // A button or a button input: its content is centred in its height.
    internal bool IsButton { get; init; }

    // A form control: as a block too, an auto width is that of its content.
    internal bool FitsContent => IsButton || Element is { LocalName: "input" };

    // position: absolute or fixed: out of flow, placed once the flow is laid out (Positioning).
    internal bool IsOutOfFlow { get; set; }

    // A box floated to a side of its block formatting context: out of the flow of blocks and lines, which make room for it.
    internal bool IsFloat { get; set; }

    // Whether a float is anywhere inside the box.
    internal bool HoldsFloats { get; set; }

    // Where an out-of-flow box's margin box would start in the flow: relative to the border box of the block
    // container whose layout met it, as X and Y are.
    internal float StaticX { get; set; }

    internal float StaticY { get; set; }

    // The edges that position is for: other than the start only in a flex or grid container, whose alignment places it.
    internal StaticEdge StaticEdgeX { get; private set; }

    internal StaticEdge StaticEdgeY { get; private set; }

    // The grid area an out-of-flow box is contained by, from its container's padding box; null where that is all of it.
    internal LayoutRect? AreaInContainer { get; set; }

    // The static position at the inline start of a rectangle of the container that begins and ends at these places.
    internal void SetStaticStart(float left, float right, float y, bool isRightToLeft)
    {
        (StaticX, StaticY) = (isRightToLeft ? right : left, y);
        StaticEdgeX = isRightToLeft ? StaticEdge.End : StaticEdge.Start;
    }

    // The static position of a child aligned in a rectangle of its container, whose start and end these are.
    internal void SetStaticPosition(LayoutRect area, StaticEdge x, StaticEdge y, bool isRightToLeft)
    {
        float across = At(x, area.Width);
        (StaticX, StaticY) = (area.X + (isRightToLeft ? area.Width - across : across), area.Y + At(y, area.Height));
        (StaticEdgeX, StaticEdgeY) = (isRightToLeft ? x.Opposite() : x, y);

        float At(StaticEdge edge, float size) =>
            edge switch
            {
                StaticEdge.Center => new LayoutUnits(Style).Part(size, 2),
                StaticEdge.End => size,
                _ => 0,
            };
    }

    // The static position as the page has it, or as the frame it was noted in: that of a vertical container so wide (VerticalFlow).
    internal void TurnStaticPosition(WritingMode mode, float across, bool isBack)
    {
        bool isFromRight = mode == WritingMode.VerticalRl;
        if (isBack)
            (StaticX, StaticY, StaticEdgeX, StaticEdgeY) = isFromRight
                ? (StaticY, across - StaticX, StaticEdgeY, StaticEdgeX.Opposite())
                : (StaticY, StaticX, StaticEdgeY, StaticEdgeX);
        else
            (StaticX, StaticY, StaticEdgeX, StaticEdgeY) = isFromRight
                ? (across - StaticY, StaticX, StaticEdgeY.Opposite(), StaticEdgeX)
                : (StaticY, StaticX, StaticEdgeY, StaticEdgeX);
    }

    // An out-of-flow box's containing block (Positioning); null for the initial containing block, or for a fixed box the
    // viewport.
    internal LayoutBox? ContainingBlock { get; set; }

    // A positioned box's used top, right, bottom and left (Positioning); null for a static or a sticky box.
    internal BoxEdges? Insets { get; set; }

    // A grid container's used columns and rows (GridLayout); null for any other box.
    internal (UsedTracks Columns, UsedTracks Rows)? Tracks { get; set; }

    // overflow other than visible and clip, on a box that is not the root's or the body's whose overflow the viewport
    // takes (CSS Overflow 3 §3.3), and not replaced.
    internal bool IsScrollContainer { get; init; }

    // A scroll container's scroll offset, and the size of its scrollable overflow area from its padding box's top
    // left (at least the padding box's).
    internal float ScrollX { get; set; }

    internal float ScrollY { get; set; }

    internal float ScrollWidth { get; set; }

    internal float ScrollHeight { get; set; }

    // A sticky box's offset at the current scroll offsets, set as the boxes are collected.
    internal float StickyX { get; set; }

    internal float StickyY { get; set; }

    internal TablePart Part { get; set; }

    // A table's rows, cells and columns (TableLayout), built with the box tree; null for any other box.
    internal TableGrid? Table { get; set; }

    // A table's or a cell's border widths in the collapsing border model: half of each collapsed edge, which the table
    // paints (TableLayout).
    internal BoxEdges? CollapsedBorder { get; set; }

    // A table's grid, its border box without the captions, relative to the table's border box.
    internal LayoutRect GridArea { get; set; }

    // Whether one of its containing blocks is a table cell or a flex or grid container.
    internal bool IsInItem { get; set; }

    // The size of the grid area a grid item was placed in, its containing block's; null for any other box.
    internal (float Width, float Height)? ItemArea { get; set; }

    // A fieldset's rendered legend (HTML §15.3.13): laid out in the block-start border, outside its children's flow.
    internal LayoutBox? Legend { get; set; }

    // The part of a fieldset's top padding its legend adds: the space the legend takes past the block-start border.
    internal float LegendSpace { get; set; }

    // What the legend leaves of a content height that counts its space.
    internal float? LessLegend(float? height) => height is { } given ? Math.Max(0, given - LegendSpace) : null;

    // How far below its border box's top a fieldset paints its background and border: to the middle of a taller legend.
    internal float DecorationShift { get; set; }

    // The anonymous box holding a closed details element's content (Chrome's content slot under content-visibility:
    // hidden): a formatting context of no height and no intrinsic size, laid out but never painted or hit.
    internal bool HidesContent { get; init; }

    // The anonymous box around what flows through the columns of its container (ColumnLayout), up to a box that spans them all.
    internal bool IsColumnFlow { get; set; }

    // The height that the container leaves the columns of a flow, and whether they take all of it instead of being balanced.
    internal float ColumnLimit { get; set; } = float.PositiveInfinity;

    internal bool FillsColumns { get; set; }

    // How many columns of a flow have something in them, how wide they are, and what is between two.
    internal (int Count, float Width, float Gap) FlowColumns { get; set; }

    // The parts of a box that goes on in another column, relative to its border box, which is the rectangle around them; null
    // for any other box.
    internal List<ColumnSlice>? Slices { get; set; }

    // The box is laid out again, or lies in one column now.
    internal void DropSlices(LayoutContext context)
    {
        if (Slices is not { } slices)
            return;
        context.Budget.TakeLines(-ColumnLayout.BytesOf(slices.Count));
        Slices = null;
    }

    // A list item's outside marker, placed beside its first line and outside the flow; null for none or inside.
    internal LayoutBox? Marker { get; set; }

    // A box that takes annotations.
    internal bool IsRuby =>
        Style.Keyword(BoxStyles.Display) is var display
        && (Kind == BoxKind.Inline && display == "ruby" || Kind == BoxKind.Block && display == "block ruby");

    // The annotation of a ruby element, which stands beside the line that holds its base.
    internal bool IsAnnotation { get; init; }

    // Where the parts of an annotation are on the page whose base is on several lines: its box is the first one.
    internal IEnumerable<LayoutRect> AnnotationParts =>
        IsAnnotation && Fragments is { } parts ? parts.Select(part => part.Offset(PaintX - X, PaintY - Y)) : [];

    // How far below the top of an annotation its base's line is.
    internal float AnnotationAnchor { get; set; }

    // A marker box: a list item's outside marker, or its inside marker among the item's inline content.
    internal bool IsMarker { get; init; }

    // The boxes whose text-decoration lines reach this text box, outermost first.
    internal IReadOnlyList<ComputedStyle> Decorations { get; set; } = [];

    // Geometry.
    internal float X { get; set; }

    internal float Y
    {
        get;
        set
        {
            field = value;
            ShiftY = 0;
        }
    }

    internal float Width { get; set; }

    internal float Height { get; set; }

    internal BoxEdges Margin { get; set; }

    internal BoxEdges Border { get; set; }

    internal BoxEdges Padding { get; set; }

    // An atomic inline's baseline from its border-box top; null when it is its bottom margin edge.
    internal float? Baseline { get; set; }

    // Quirks mode drops the margins that the user agent gives these elements at the edges of the body and of a cell. Chrome keeps
    // the bottom margins of the others.
    internal bool HasQuirkyTop =>
        IsQuirky
        && !Style.HasOwnMarginTop
        && (
            HasTextMargins
            || Element!.LocalName
                is "blockquote"
                    or "h1"
                    or "h2"
                    or "h3"
                    or "h4"
                    or "h5"
                    or "h6"
                    or "ul"
                    or "ol"
                    or "menu"
                    or "dir"
                    or "dl"
        );

    internal bool HasQuirkyBottom => IsQuirky && !Style.HasOwnMarginBottom && HasTextMargins;

    internal bool DropsQuirkyMargins => IsQuirky && (Part == TablePart.Cell || Element!.LocalName == "body");

    private bool IsQuirky => !IsAnonymous && Element is { OwnerDocument.IsQuirksMode: true };

    private bool HasTextMargins => Element!.LocalName is "p" or "pre" or "listing" or "xmp" or "plaintext";

    // The file that content: url() names, for the picture in a pseudo-element.
    internal CssUrl? Picture { get; init; }

    // A flex or grid container's first baseline from its border-box top (FlexLayout, GridLayout); null without items.
    internal float? ContainerBaseline { get; set; }

    // The content height the box's last layout found, which an auto height would have used: what a column flex item's
    // automatic minimum size and content-based flex basis read.
    internal float ContentExtent { get; set; }

    // The content height percentages of the box's content resolve against: null while it depends on the content. An
    // anonymous block passes on its parent's.
    internal float? DefiniteHeight { get; set; }

    // Whether the width of this box or of one in it follows a height, through a ratio or as the lines of a wrapping column do.
    // Such a box knows its content height, and the height that percentages of its own are of, before it is laid out: null where
    // nothing gives them yet (StyledHeights).
    internal bool HoldsFollowingWidth { get; set; }

    // How many grids are around a box that holds such a width.
    internal int GridsAround { get; set; }

    internal float? StyledHeight { get; set; }

    internal float? HeightBasis { get; set; }

    // Whether its container found another height for it than the sheet makes, and whether that is so of a box in it.
    internal bool WasGivenHeight { get; set; }

    internal bool HoldsGivenHeight { get; set; }

    // Where a block container puts this block, which would else start at its start and fill it.
    internal Justification? Justify { get; set; }

    // A flex or grid item's remembered layouts.
    internal ItemLayout.Memory? Item { get; set; }

    // A multi-line flex column's width by its lines, as a pass last found it.
    internal (int Pass, FlexLayout.ColumnsAsked Asked, float Width)? Columns { get; set; }

    internal bool IsStale => Item is { IsStale: true };

    // What it was built from, while the next layout may take it over with all that is in it (LayoutReuse).
    internal BuiltBox? Built { get; set; }

    internal KeptLayout? Kept { get; set; }

    // Everything in it stands where it ends up, relative to it, and nothing in it is placed by what is around it: until it is
    // laid out again there is nothing to place in it (Positioning).
    internal bool IsSettled { get; set; }

    // Whether the last walk over the boxes that came by set the places of all in it, which follow from its own (DocumentLayout).
    internal bool IsPlaced { get; set; }

    // From when a layout puts the box into its tree until the boxes it did not are let go of.
    internal bool IsTakenOver { get; set; }

    // What a settled box and all in it reach over, from its top left (ScrollableOverflow).
    internal LayoutRect? Reached { get; set; }

    // The pass that laid it out last; -1 for a box that none does, as the ones in it are laid out by what is around it.
    internal int LaidOutPass { get; set; } = -1;

    // The size it had then, which its container may give it after laying it out.
    internal (float Width, float Height, float? DefiniteHeight) SettledSize { get; set; }

    // How far down Positioning moved the box from where its container's layout put it, which ends any move before it (Y).
    internal float ShiftY { get; set; }

    // Where the layout of this box put one in it.
    internal static float FlowY(LayoutBox child) => child.Y - child.ShiftY;

    // Inline, text and line-break boxes: one rectangle per line they appear on (border boxes; content areas for text).
    internal List<LayoutRect>? Fragments { get; set; }

    // Which of an inline box's left and right edges each of its Fragments has. Null while they lie from left to right in their
    // order: the first one then has the left edge and the last one the right.
    internal List<BoxSides>? FragmentSides { get; set; }

    // Whether a line gave room in front of a letter or beside an annotation, or put a hyphen: those are part of the inline box
    // they are in, and not of the text there.
    internal bool IsWiderThanText { get; set; }

    // The edges of one of the box's fragments.
    internal BoxSides SidesOf(int fragment) =>
        FragmentSides is { } sides
            ? sides[fragment]
            : (fragment == 0 ? BoxSides.Left : BoxSides.None)
                | (fragment == Fragments!.Count - 1 ? BoxSides.Right : BoxSides.None);

    internal List<LineBox>? Lines { get; set; }

    // What the lines, or the tracks of a grid, count as against the pass's budget.
    internal long LineBytes { get; set; }

    // Each character's advance in the lines as placed, by the index of the inline content's text.
    internal float[]? PlacedAdvances { get; set; }

    // Where the box is on screen at the current scroll offsets, set as the boxes are collected: a block or atomic box's
    // border-box top left, or the origin its fragments are relative to (its line container's border box, moved by
    // sticky inline ancestors) for an inline, text or line-break box.
    internal float PaintX { get; set; }

    internal float PaintY { get; set; }

    // The flattened contents of the lines, rebuilt once per pass.
    internal InlineContent? Inline { get; set; }

    internal int InlinePass { get; set; } = -1;

    internal int IntrinsicPass { get; set; } = -1;

    internal (float Min, float Max) Intrinsic { get; set; }

    internal float ContentLeft => Border.Left + Padding.Left;

    internal float ContentTop => Border.Top + Padding.Top;

    internal float ClientWidth => Math.Max(0, Width - Border.Horizontal);

    internal float ClientHeight => Math.Max(0, Height - Border.Vertical);

    internal float ContentWidth => Math.Max(0, Width - Border.Horizontal - Padding.Horizontal);

    internal float ContentHeight => Math.Max(0, Height - Border.Vertical - Padding.Vertical);

    // A flex container that lays its children out as flex items (a button input's label is inline content instead).
    internal bool IsFlexContainer => !ChildrenInline && !IsAnonymous && Replaced == ReplacedKind.None && Style.IsFlexContainer();

    // A grid container that lays its children out as grid items.
    internal bool IsGridContainer => !ChildrenInline && !IsAnonymous && Replaced == ReplacedKind.None && Style.IsGridContainer();

    // Whether its lines run down the page, also before the walk over the finished tree gives it its flow.
    private bool IsVertical => Flow.IsVertical || Style.Flow.IsVertical;

    // A block container whose content is in columns.
    internal bool HasColumns => !IsVertical && CanHaveColumns;

    // Columns of vertical lines are not made: the content is laid out as without them.
    internal bool AsksForVerticalColumns => IsVertical && CanHaveColumns;

    private bool CanHaveColumns =>
        !IsAnonymous
        && Kind is BoxKind.Block or BoxKind.Atomic
        && Replaced == ReplacedKind.None
        && Part is TablePart.None or TablePart.Cell or TablePart.Caption
        && !IsButton
        && ColumnLayout.AsksForColumns(Style)
        && !Style.IsFlexContainer()
        && !Style.IsGridContainer();

    // A flex or grid container, whose baseline is its items' (ContainerBaseline).
    internal bool HasItems => IsFlexContainer || IsGridContainer;

    // A box whose first and last baselines are ContainerBaseline: a flex or grid container, or a table (its first row's).
    internal bool HasContainerBaseline => HasItems || Part == TablePart.Table;

    // The positioning scheme: an anonymous box shares its parent's style object but is never positioned itself.
    internal string Position => IsAnonymous ? "static" : Style.PositionScheme();

    // An inline box takes no transform.
    internal bool IsTransformed => Kind is BoxKind.Block or BoxKind.Atomic && !IsAnonymous && Style.HasTransform();

    // A transformed or filtered box, one with a perspective or that says it will have one of them, and one of contained layout or
    // paint are the containing block of their absolute and fixed descendants (CSS Transforms 1 §3, Filter Effects 1 §5); the
    // root's filter leaves them to the viewport.
    internal bool HoldsFixed =>
        IsTransformed
        || !IsAnonymous
            && (
                Kind is BoxKind.Block or BoxKind.Atomic && Style.HasPerspective()
                || Element?.LocalName != "html" && (Style.HasFilter() || Containment.MayTransform(Style))
                || this.ContainsLayoutOrPaint()
            );

    internal bool IsBlockLevel => Kind == BoxKind.Block && !IsOutOfFlow && !IsFloat;

    internal bool IsInlineLevel => Kind != BoxKind.Block && !IsOutOfFlow && !IsFloat;

    public override string ToString() =>
        $"{Kind} {(Element is not null ? Element.LocalName : IsAnonymous ? "(anonymous)" : Kind == BoxKind.Text ? $"\"{Text}\"" : "(generated)")}";
}

internal enum LineFragmentKind : byte
{
    Text,
    Atomic,
    Hyphen,
}

// The edges of an inline box that a fragment of it shows with their margin, border and padding. On a vertical line Left is its
// edge at the top, and Right the one at the bottom.
[Flags]
internal enum BoxSides : byte
{
    None = 0,
    Left = 1,
    Right = 2,
    Both = Left | Right,
}

/// <summary>
/// A piece of a line: a text box's characters of one bidi level and one orientation, an atomic inline, or the hyphen a soft
/// hyphen shows. The fragments of a line stand in the order of the text; only their rectangles say where each one lies.
/// </summary>
internal readonly record struct LineFragment(LineFragmentKind Kind, LayoutBox Box, int Start, int End, LayoutRect Rect)
{
    // The embedding level (UAX #9) of the characters.
    internal byte Level { get; init; }

    internal bool IsRightToLeft => (Level & 1) != 0;

    // Whether the characters stand upright on a vertical line, each below the one before; the others lie on it, turned to the right.
    internal bool IsUpright { get; init; }
}

/// <summary>One line of a block container, relative to the container's border box.</summary>
internal sealed class LineBox
{
    // Whether the line runs down the page. Top, Height and Baseline are then x, and Left and ContentWidth, like EllipsisX, y:
    // the line lies between Top and Top + Height from left to right, with the tops of its letters at the right.
    internal bool IsVertical { get; set; }

    internal float Top { get; set; }

    internal float Height { get; set; }

    internal float Baseline { get; set; }

    // The block inside an inline that is all the line holds; null for a line of text.
    internal LayoutBox? Block { get; set; }

    // Where the line's content starts and how wide it is (hanging white space left out).
    internal float Left { get; set; }

    internal float ContentWidth { get; set; }

    // Whether the line begins at its right, as the paragraph it is of does.
    internal bool IsRightToLeft { get; init; }

    // The extra advance each justification opportunity takes.
    internal float Expansion { get; set; }

    // How far annotations lie over the line before it and the one behind it, which have the room for them.
    internal (float Before, float Behind) Beyond { get; set; }

    // The ranges of the container's inline content the line holds.
    internal int StartEvent { get; set; }

    internal int EndEvent { get; set; }

    internal List<LineFragment> Fragments { get; } = [];

    // Where text-overflow or a line clamp puts an ellipsis: the character it replaces from and its x; -1 for none.
    internal int EllipsisAt { get; set; } = -1;

    internal float EllipsisX { get; set; }

    // The characters an ellipsis leaves of each of the Fragments, an empty range for one it hides: set only for a line that is
    // not in the order of its text, where it hides what is seen last. EllipsisAt is then the end of what it stands beside.
    internal List<(int Start, int End)>? Shown { get; set; }

    // The characters of one of the line's fragments that are painted.
    internal (int Start, int End) ShownOf(int fragment)
    {
        if (Shown is not null)
            return Shown[fragment];
        LineFragment whole = Fragments[fragment];
        return (whole.Start, EllipsisAt >= 0 ? Math.Min(whole.End, EllipsisAt) : whole.End);
    }
}
