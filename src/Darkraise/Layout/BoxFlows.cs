using Darkraise.Css;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

/// <summary>
/// Gives the boxes of a finished tree their flows (CSS Writing Modes 4 §2.1 and §8), and in vertical ones the styles of their
/// frames (<see cref="VerticalFlow"/>): run only for a page one of whose styles has another flow than from left to right, since
/// the boxes begin with that one. The root has its own already.
/// </summary>
internal sealed class BoxFlows(LayoutBudget budget, Action<LayoutIssueKind, string> report)
{
    private readonly Stack<Step> _pending = [];

    // A box, and what the flow of it comes from: the box it is a child of, or itself, and its container's flow. Holder: the
    // nearest container. Changes: how often the mode changed on the way to the box.
    private readonly record struct Step(
        LayoutBox Box,
        LayoutBox Parent,
        StyleFlow Outer,
        LayoutBox? Holder,
        int Changes,
        bool IsOutsideMarker = false
    );

    // Whether any box lays its content out vertically.
    internal bool IsVertical { get; private set; }

    internal void Assign(LayoutBox root, IReadOnlyList<LayoutBox> topLayer)
    {
        root.OuterFlow = root.Flow;
        IsVertical = root.Flow.IsVertical;
        if (IsVertical)
            Turn(root, VerticalFlow.FrameOf(root.Flow.Mode));
        foreach (LayoutBox box in topLayer)
            _pending.Push(new Step(box, box, root.Flow, null, 0));
        PushChildren(root, null, 0);
        while (_pending.TryPop(out Step step))
        {
            budget.Step(1);
            LayoutBox box = step.Box;
            // An anonymous box and a text take the style of what is around them, whose flow may be the body's.
            bool isPart =
                box.Element is null && box != step.Parent && ReferenceEquals(box.Style.Physical, step.Parent.Style.Physical);
            box.Flow = isPart ? step.Parent.Flow : box.Style.Flow;
            box.OuterFlow = step.Outer;
            int changes = step.Changes;
            if (box.Flow.IsVertical || step.Outer.IsVertical)
                SetMode(step, ref changes);
            else if (box.Style.KeptHorizontal)
                ReportHorizontal(box);
            PushChildren(box, step.Holder, changes);
        }
    }

    private void PushChildren(LayoutBox box, LayoutBox? holder, int changes)
    {
        // What an inline box or a row holds is in the block or the table around it.
        bool isContainer = box.Kind != BoxKind.Inline && box.Part is not (TablePart.RowGroup or TablePart.Row);
        StyleFlow outer = isContainer ? box.Flow : box.OuterFlow;
        if (isContainer)
            holder = box;
        if (box.Marker is { } marker)
            _pending.Push(new Step(marker, box, outer, holder, changes, IsOutsideMarker: true));
        foreach (LayoutBox child in box.Children)
            _pending.Push(new Step(child, box, outer, holder, changes));
    }

    // The mode of a box where its own or its container's is vertical, the frame its numbers are in, and the border between the
    // two. An out-of-flow box is placed on the page.
    private void SetMode(in Step step, ref int changes)
    {
        LayoutBox box = step.Box;
        WritingMode around = step.Outer.Mode;
        WritingMode own = ModeOf(box, around);
        if (own != around && box.Replaced == ReplacedKind.None && ++changes > LayoutLimits.MaxFlowChanges)
        {
            own = around;
            report(LayoutIssueKind.WritingMode, "boxes inside too many changes of writing mode");
        }
        box.Flow = box.Flow.With(own);
        if (own != WritingMode.Horizontal)
            box.IsColumnFlow = false;
        IsVertical |= own != WritingMode.Horizontal;
        if (box.Style.KeptHorizontal || around != WritingMode.Horizontal && (IsField(box) || IsTableAround(box)))
            ReportHorizontal(box);
        FrameTop outer = box.IsOutOfFlow ? FrameTop.Top : VerticalFlow.FrameOf(around, box, step.IsOutsideMarker);
        if (outer != FrameTop.Top)
            Turn(box, outer);
        // A box on a line stands there otherwise where its mode is another, though both have one frame.
        bool isOfAnotherMode = box.Kind == BoxKind.Atomic && own != around;
        if (
            box.Kind is BoxKind.Block or BoxKind.Atomic
            && VerticalFlow.FrameOf(own) is var inner
            && (inner != outer || isOfAnotherMode)
        )
            box.Crossing = new FlowCrossing(
                box.IsOutOfFlow ? null : step.Holder,
                // A block inside an inline box stands in an anonymous one.
                isLimited: !box.IsOutOfFlow
                    && step.Holder is { IsAnonymous: false }
                    && (box.Kind == BoxKind.Atomic || step.Parent.Kind != BoxKind.Inline),
                outer,
                inner
            );
    }

    private static WritingMode ModeOf(LayoutBox box, WritingMode around) =>
        // Text and inline boxes are on the lines they are on.
        box.Kind
            is BoxKind.Inline
                or BoxKind.Text
                or BoxKind.LineBreak
        || box.IsAnnotation
            ? around
        // A bullet is of one shape whichever way it stands; any other picture is upright.
        : box.Replaced == ReplacedKind.MarkerSymbol ? around
        : box.Replaced != ReplacedKind.None ? WritingMode.Horizontal
        : box.Part is not (TablePart.None or TablePart.Cell or TablePart.Caption) ? WritingMode.Horizontal
        : box.Flow.Mode;

    private void Turn(LayoutBox box, FrameTop frame)
    {
        box.Style = box.Style.In(frame, out bool made);
        if (made)
            budget.TakeContent(box.Style.Bytes);
        if (box.CollapsedBorder is { } border)
            box.CollapsedBorder = VerticalFlow.FromPage(frame, border);
    }

    private static bool IsField(LayoutBox box) =>
        box.IsButton
        || box.Element is { LocalName: "fieldset" }
        || box.Replaced != ReplacedKind.None
            && !ReplacedLayout.IsMedia(box.Replaced)
            && box.Replaced != ReplacedKind.MarkerSymbol;

    // The table that cells without one get, whose style is that of the box they are in.
    private static bool IsTableAround(LayoutBox box) => box is { IsAnonymous: true, Part: TablePart.Table };

    private void ReportHorizontal(LayoutBox box) =>
        report(
            LayoutIssueKind.WritingMode,
            IsField(box)
                ? "form fields"
                : $"a box with display: {(IsTableAround(box) ? "table" : box.Style.Keyword(BoxStyles.Display))}"
        );

    // The root and the page have the flow of the body, whose computed style is not theirs, but for a body without a box and for
    // containment of either (CSS Containment 2 §2).
    internal static StyleFlow OfPage(StyleEngine styles, HtmlElement root, ComputedStyle rootStyle) =>
        root.OwnerDocument is { Body: HtmlElement body }
        && ReferenceEquals(body.ParentNode, root)
        && styles.StyleOf(body) is { } style
        && style.Keyword(BoxStyles.Display) is not ("none" or "contents")
        && !Containment.ContainsStyle(style)
        && !Containment.ContainsStyle(rootStyle)
            ? style.Flow
            : rootStyle.Flow;
}
