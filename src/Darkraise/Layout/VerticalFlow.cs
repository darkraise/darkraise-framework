using Darkraise.Css;

namespace Darkraise.Layout;

/// <summary>
/// Vertical pages (CSS Writing Modes 4): a vertical container lays its content out in a frame turned so that lines run to the
/// right and follow each other downwards, by the code of any page, and this turns the finished boxes back to their places.
/// </summary>
/// <remarks>
/// A box's own numbers (its place, size, edges and fragments) and its style are in the frame of the container it is in; those of
/// what it holds, its lines among them, are in its own. <see cref="BoxFlows"/> gives the boxes the styles of their frames before
/// layout. Once a container is turned everything in it is as the page has it.
/// </remarks>
internal static class VerticalFlow
{
    // The frame in which a container with lines of a mode puts a box: all letters have their tops at the right, and blocks of
    // vertical-lr begin at the left.
    internal static FrameTop FrameOf(WritingMode mode, LayoutBox box, bool isOutsideMarker) =>
        mode switch
        {
            WritingMode.Horizontal => FrameTop.Top,
            WritingMode.VerticalLr when box.Kind == BoxKind.Block || box.IsFloat || isOutsideMarker => FrameTop.Left,
            _ => FrameTop.Right,
        };

    // The frame in which a container of a mode stacks its blocks and lines.
    internal static FrameTop FrameOf(WritingMode mode) =>
        mode switch
        {
            WritingMode.VerticalRl => FrameTop.Right,
            WritingMode.VerticalLr => FrameTop.Left,
            _ => FrameTop.Top,
        };

    /// <summary>Edges of a frame as the page has them.</summary>
    internal static BoxEdges ToPage(FrameTop frame, BoxEdges edges) =>
        frame switch
        {
            FrameTop.Right => new BoxEdges(edges.Left, edges.Top, edges.Right, edges.Bottom),
            FrameTop.Left => new BoxEdges(edges.Left, edges.Bottom, edges.Right, edges.Top),
            _ => edges,
        };

    /// <summary>Edges of the page as a frame has them.</summary>
    internal static BoxEdges FromPage(FrameTop frame, BoxEdges edges) =>
        frame switch
        {
            FrameTop.Right => new BoxEdges(edges.Right, edges.Bottom, edges.Left, edges.Top),
            FrameTop.Left => new BoxEdges(edges.Left, edges.Bottom, edges.Right, edges.Top),
            _ => edges,
        };

    /// <summary>
    /// Turns a page whose root is laid out in the initial containing block: the root, and everything in flow in it. An
    /// out-of-flow box gets its static position; <see cref="Positioning"/> places it and has its content turned.
    /// </summary>
    internal static void TurnPage(LayoutBox root, LayoutContext context) =>
        new Turner(context, isBack: false, isPlaced: false).Page(root, context.ViewportWidth);

    /// <summary>Turns what a box holds, the box itself being in its place.</summary>
    internal static void TurnContent(LayoutBox box, LayoutContext context) =>
        new Turner(context, isBack: false, isPlaced: false).Content(box, box.Width);

    /// <summary>
    /// Gives a finished vertical page back the frame it was laid out in, where a page break is a y, and <see cref="FromFrame"/>
    /// turns it again. What a box of another mode holds stays as the page has it: no break is in it.
    /// </summary>
    internal static void ToFrame(LayoutBox root, LayoutContext context) =>
        new Turner(context, isBack: true, isPlaced: true).Page(root, context.ViewportWidth);

    internal static void FromFrame(LayoutBox root, LayoutContext context) =>
        new Turner(context, isBack: false, isPlaced: true).Page(root, context.ViewportWidth);

    // isBack: from the page to the frames. isPlaced: every box is in its place, those out of flow too, and only those of the
    // root's mode are turned.
    private readonly struct Turner(LayoutContext context, bool isBack, bool isPlaced)
    {
        // A box and the container it is in: its mode, and how wide the page has it, which the places in vertical-rl count from.
        private readonly record struct Step(LayoutBox Box, WritingMode Mode, float Across, bool IsOutsideMarker);

        internal void Page(LayoutBox root, float across)
        {
            float width = root.Width;
            if (root.Flow.IsVertical)
                Own(new Step(root, root.Flow.Mode, across, false));
            Content(root, isBack ? width : root.Width);
        }

        internal void Content(LayoutBox start, float across)
        {
            var open = new Stack<Step>();
            Enter(start, start.Flow.Mode, across, open);
            while (open.TryPop(out Step step))
            {
                LayoutBox box = step.Box;
                context.Step(1 + (box.Fragments?.Count ?? 0));
                float width = box.Width;
                if (step.Mode != WritingMode.Horizontal)
                    Own(step);
                if (box.Kind == BoxKind.Inline)
                    Enter(box, step.Mode, step.Across, open);
                else if (isPlaced ? box.Flow.Mode == step.Mode : !box.IsOutOfFlow)
                    Enter(box, box.Flow.Mode, isBack ? width : box.Width, open);
            }
        }

        private void Enter(LayoutBox box, WritingMode mode, float across, Stack<Step> open)
        {
            if (mode != WritingMode.Horizontal && box.Lines is { } lines)
                foreach (LineBox line in lines)
                    Turn(line, mode, across);
            if (box.Marker is { } marker)
                open.Push(new Step(marker, mode, across, true));
            foreach (LayoutBox child in box.Children)
                open.Push(new Step(child, mode, across, false));
        }

        private void Own(in Step step)
        {
            LayoutBox box = step.Box;
            if (box.IsOutOfFlow)
            {
                box.TurnStaticPosition(step.Mode, step.Across, isBack);
                if (!isPlaced)
                    return;
            }
            FrameTop frame = FrameOf(step.Mode, box, step.IsOutsideMarker);
            LayoutRect rect = Turned(new LayoutRect(box.X, box.Y, box.Width, box.Height), step.Mode, step.Across);
            (box.X, box.Y, box.Width, box.Height) = (rect.X, rect.Y, rect.Width, rect.Height);
            (box.Margin, box.Border, box.Padding) = isBack
                ? (FromPage(frame, box.Margin), FromPage(frame, box.Border), FromPage(frame, box.Padding))
                : (ToPage(frame, box.Margin), ToPage(frame, box.Border), ToPage(frame, box.Padding));
            if (box.CollapsedBorder is { } border)
                box.CollapsedBorder = isBack ? FromPage(frame, border) : ToPage(frame, border);
            box.Style = isBack ? box.Style.In(frame) : box.Style.Physical;
            if (box.Fragments is { } fragments)
                for (int i = 0; i < fragments.Count; i++)
                    fragments[i] = Turned(fragments[i], step.Mode, step.Across);
        }

        private void Turn(LineBox line, WritingMode mode, float across)
        {
            context.Step(1 + line.Fragments.Count);
            line.IsVertical = !isBack;
            if (mode == WritingMode.VerticalRl)
            {
                line.Top = across - line.Top - line.Height;
                line.Baseline = across - line.Baseline;
            }
            for (int i = 0; i < line.Fragments.Count; i++)
                line.Fragments[i] = line.Fragments[i] with { Rect = Turned(line.Fragments[i].Rect, mode, across) };
        }

        private LayoutRect Turned(LayoutRect rect, WritingMode mode, float across) =>
            mode != WritingMode.VerticalRl ? new LayoutRect(rect.Y, rect.X, rect.Height, rect.Width)
            : isBack ? new LayoutRect(rect.Y, across - rect.X - rect.Width, rect.Height, rect.Width)
            : new LayoutRect(across - rect.Y - rect.Height, rect.X, rect.Height, rect.Width);
    }
}
