using System.Runtime.CompilerServices;
using Darkraise.Css;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

/// <summary>
/// What a layout may take over from the one before it: the boxes of the elements that nothing touched since, where they would be
/// built the same. A box taken over keeps the layout it has while it is asked for the same one (<see cref="KeptLayout"/>).
/// </summary>
internal sealed class LayoutReuse(LayoutBox root, HashSet<HtmlElement> touched)
{
    private const int MaxDepthOfWrappers = 8;

    // Whether something in the element, its style or that of one inside it changed.
    internal bool IsTouched(HtmlElement element) => touched.Contains(element);

    internal Dictionary<HtmlElement, LayoutBox>? OfRoot(LayoutBudget budget) => InsideOf(root, budget);

    // The boxes of the elements nearest inside a box of the last layout.
    internal static Dictionary<HtmlElement, LayoutBox>? InsideOf(LayoutBox? box, LayoutBudget budget)
    {
        if (box is null || box.Children.Count == 0)
            return null;
        Dictionary<HtmlElement, LayoutBox>? found = null;
        Collect(box, ref found, budget, depth: 0);
        return found;
    }

    private static void Collect(LayoutBox box, ref Dictionary<HtmlElement, LayoutBox>? found, LayoutBudget budget, int depth)
    {
        budget.Step(box.Children.Count);
        foreach (LayoutBox child in box.Children)
            if (child.Element is { } element)
                (found ??= new(ReferenceEqualityComparer.Instance)).TryAdd(element, child);
            else if (child.IsAnonymous && depth < MaxDepthOfWrappers)
                Collect(child, ref found, budget, depth + 1);
    }
}

/// <summary>
/// What a box was built from besides its element and the styles inside it, and what building it took. A box that depends on more
/// has none and is built each time.
/// </summary>
internal sealed record BuiltBox(
    int Depth,
    bool IsInFlowItem,
    bool IsPositionedItem,
    int AnnotationsAround,
    IReadOnlyList<ComputedStyle> Decorations,
    long ContentBytes,
    long SpanArea
)
{
    // The counters in scope before the box and after it, where it reads or changes one.
    internal (GeneratedContent.State Before, GeneratedContent.State After)? Counters { get; init; }

    // The number of the list around before the box and after it, where an item in it takes one.
    internal ((int Value, int Step) Before, int After)? Number { get; init; }

    // From when a layout takes the box over until it has looked at the heights in it.
    internal bool IsTaken { get; set; }

    internal bool HasDecorations(IReadOnlyList<ComputedStyle> decorations)
    {
        if (ReferenceEquals(decorations, Decorations))
            return true;
        if (decorations.Count != Decorations.Count)
            return false;
        for (int i = 0; i < decorations.Count; i++)
            if (!ReferenceEquals(decorations[i], Decorations[i]))
                return false;
        return true;
    }
}

/// <summary>
/// The last layout of a block or atomic box: what it was asked for, and what it left on the box and gave its container. Flex and
/// grid items have their own (<see cref="ItemLayout.Memory"/>).
/// </summary>
internal sealed class KeptLayout
{
    private readonly record struct Asked(
        float ContainerWidth,
        float? ContainerHeight,
        bool ShrinksToFit,
        bool IsFormattingRoot,
        float? ContentWidth,
        float? ContentHeight,
        HeightUse HeightUse,
        float? Room,
        Justification? Justify,
        int FilledCells,
        float ColumnLimit,
        bool FillsColumns
    );

    private int _pass;
    private int _overwrites;
    private Asked _asked;
    private LayoutResult _result;
    private CollapsedMargins _margins;

    // What the box is laid out at follows from what it is asked for alone: no float from outside comes into it, no width in it
    // follows a height that its container finds, as none does in a settled one, and no columns cut what is in it.
    private static bool IsAlone(LayoutBox box, LayoutContext context, bool isRoot) =>
        box.Item is null
        && box.Part is TablePart.None or TablePart.Table
        && (!box.HoldsFollowingWidth || box.IsSettled)
        && !context.MeasuresColumns
        && context.ColumnDepth == 0
        && (context.Floats is null || isRoot || BlockLayout.EstablishesFormattingContext(box));

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool TryGive(
        LayoutBox box,
        float cbWidth,
        float? cbHeight,
        LayoutContext context,
        bool shrinkToFit,
        bool formattingRoot,
        float? contentWidth,
        float? contentHeight,
        HeightUse heightUse,
        float? room,
        out CollapsedMargins margins
    )
    {
        margins = default;
        if (
            box.Kept is not { } kept
            || !context.Holds(box, kept._pass, kept._overwrites)
            || kept._asked
                != new Asked(
                    cbWidth,
                    cbHeight,
                    shrinkToFit,
                    formattingRoot,
                    contentWidth,
                    contentHeight,
                    heightUse,
                    room,
                    box.Justify,
                    context.FilledCells,
                    box.ColumnLimit,
                    box.FillsColumns
                )
            || !IsAlone(box, context, shrinkToFit || formattingRoot)
        )
            return false;
        kept._result.Restore(box);
        margins = kept._margins;
        return true;
    }

    // The box has been laid out.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Keep(
        LayoutBox box,
        float cbWidth,
        float? cbHeight,
        LayoutContext context,
        bool shrinkToFit,
        bool formattingRoot,
        float? contentWidth,
        float? contentHeight,
        HeightUse heightUse,
        float? room,
        in CollapsedMargins margins
    )
    {
        if (!IsAlone(box, context, shrinkToFit || formattingRoot))
        {
            box.Kept = null;
            return;
        }
        KeptLayout kept = box.Kept ??= new KeptLayout();
        (kept._pass, kept._overwrites) = (context.Pass, context.Overwrites);
        kept._asked = new Asked(
            cbWidth,
            cbHeight,
            shrinkToFit,
            formattingRoot,
            contentWidth,
            contentHeight,
            heightUse,
            room,
            box.Justify,
            context.FilledCells,
            box.ColumnLimit,
            box.FillsColumns
        );
        kept._result = LayoutResult.Of(box);
        kept._margins = margins;
    }
}

/// <summary>What a layout leaves on the box itself, which its container overwrites when it places the box.</summary>
internal struct LayoutResult
{
    private float _width;
    private float _height;
    private float _contentExtent;
    private float _legendSpace;
    private float _decorationShift;
    private float? _definiteHeight;
    private float? _containerBaseline;
    private BoxEdges _margin;
    private BoxEdges _border;
    private BoxEdges _padding;

    internal static LayoutResult Of(LayoutBox box) =>
        new()
        {
            _width = box.Width,
            _height = box.Height,
            _contentExtent = box.ContentExtent,
            _legendSpace = box.LegendSpace,
            _decorationShift = box.DecorationShift,
            _definiteHeight = box.DefiniteHeight,
            _containerBaseline = box.ContainerBaseline,
            _margin = box.Margin,
            _border = box.Border,
            _padding = box.Padding,
        };

    internal readonly void Restore(LayoutBox box)
    {
        (box.Width, box.Height, box.ContentExtent) = (_width, _height, _contentExtent);
        (box.LegendSpace, box.DecorationShift) = (_legendSpace, _decorationShift);
        (box.DefiniteHeight, box.ContainerBaseline) = (_definiteHeight, _containerBaseline);
        (box.Margin, box.Border, box.Padding) = (_margin, _border, _padding);
    }
}
