namespace Darkraise.Layout;

/// <summary>
/// Lays flex and grid items out. An item is measured, then laid out at its used size, and so are the items inside it
/// each time: each box remembers its last measures and the sizes its content is laid out at, so that repeating either
/// costs nothing and the work does not double with each nested container.
/// </summary>
internal static class ItemLayout
{
    // What an item's layout depends on besides the box itself. ContainerHeight is null when nothing in the layout
    // resolves against it, so that a container's own definite height does not void its items' measures.
    internal readonly record struct Sizes(
        float ContainerWidth,
        float? ContainerHeight,
        float ContentWidth,
        float? ContentHeight = null,
        HeightUse Height = HeightUse.Definite
    );

    // What a layout leaves on the box itself, which the container overwrites when it places the item.
    private sealed class Result
    {
        internal int Pass = -1;
        internal Sizes Sizes;
        internal float? Baseline;
        private float _width;
        private float _height;
        private float _contentExtent;
        private float _legendSpace;
        private float _decorationShift;
        private int _remeasured;
        private float? _definiteHeight;
        private float? _containerBaseline;
        private BoxEdges _margin;
        private BoxEdges _border;
        private BoxEdges _padding;

        internal bool Is(in Sizes sizes, LayoutContext context) => Pass == context.Pass && Sizes == sizes;

        // Whether the content is still as this layout left it.
        internal bool IsCurrent(LayoutContext context) => _remeasured == context.Remeasured;

        internal void Save(LayoutBox box, in Sizes sizes, LayoutContext context)
        {
            (Pass, Sizes, _remeasured) = (context.Pass, sizes, context.Remeasured);
            (_width, _height, _contentExtent) = (box.Width, box.Height, box.ContentExtent);
            (_legendSpace, _decorationShift) = (box.LegendSpace, box.DecorationShift);
            (_definiteHeight, _containerBaseline) = (box.DefiniteHeight, box.ContainerBaseline);
            (_margin, _border, _padding) = (box.Margin, box.Border, box.Padding);
        }

        internal void Restore(LayoutBox box)
        {
            (box.Width, box.Height, box.ContentExtent) = (_width, _height, _contentExtent);
            (box.LegendSpace, box.DecorationShift) = (_legendSpace, _decorationShift);
            (box.DefiniteHeight, box.ContainerBaseline) = (_definiteHeight, _containerBaseline);
            (box.Margin, box.Border, box.Padding) = (_margin, _border, _padding);
        }
    }

    /// <summary>An item's remembered layouts.</summary>
    internal sealed class Memory
    {
        // An item in nested containers is measured at some sizes again and again, a few for each level around it.
        private const int MaxMeasures = 16;

        private readonly Result _content = new();
        private readonly List<Result> _measures = [];
        private int _next;
        private Result? _measure;

        // The box holds a remembered measure while its content is laid out at other sizes: it has to be laid out again
        // before it is placed.
        internal bool IsStale { get; private set; }

        internal bool IsCurrent(LayoutContext context) => _content.IsCurrent(context);

        internal float? MeasuredBaseline => _measure?.Baseline;

        internal bool Reuse(LayoutBox box, in Sizes sizes, bool measure, LayoutContext context)
        {
            bool held = _content.Is(sizes, context) && _content.IsCurrent(context);
            if (measure && Find(sizes, context) is { } known)
                _measure = known;
            else if (!held)
                return false;
            (held ? _content : _measure!).Restore(box);
            IsStale = !held;
            return true;
        }

        private Result? Find(in Sizes sizes, LayoutContext context)
        {
            foreach (Result measure in _measures)
            {
                if (measure.Is(sizes, context))
                    return measure;
            }
            return null;
        }

        internal void Remember(LayoutBox box, in Sizes sizes, bool measure, LayoutContext context)
        {
            IsStale = false;
            _content.Save(box, sizes, context);
            if (!measure)
                return;
            if (_measures.Count < MaxMeasures)
                _measures.Add(new Result());
            _measure = _measures[_next % _measures.Count];
            _next = (_next + 1) % MaxMeasures;
            _measure.Save(box, sizes, context);
            _measure.Baseline = BlockLayout.FirstBaseline(box, context);
        }
    }

    // Whether the item has to be laid out again before it is placed.
    internal static bool IsStale(LayoutBox item, LayoutContext context) =>
        item.Item is { } memory && (memory.IsStale || !memory.IsCurrent(context));

    // Lays an item out, unless it already is at these sizes or, for a measure, was measured at them before; false when
    // it is neither and the pass's budget is spent, which only a layout that can be skipped heeds.
    internal static bool Run(LayoutBox box, Sizes sizes, LayoutContext context, bool measure, bool canSkip)
    {
        bool followsHeight = box.Crossing is { IsOrthogonal: true };
        if (!box.IsAnonymous && !followsHeight && !box.Style.HasPercentHeight())
            sizes = sizes with { ContainerHeight = null };
        Memory memory = box.Item ??= new Memory();
        if (memory.Reuse(box, sizes, measure, context))
            return true;
        if (canSkip && context.OverBudget)
        {
            context.BudgetSpent = true;
            return false;
        }
        BlockLayout.Layout(
            box,
            sizes.ContainerWidth,
            sizes.ContainerHeight,
            context,
            formattingRoot: true,
            contentWidth: sizes.ContentWidth,
            contentHeight: sizes.ContentHeight,
            heightUse: sizes.Height
        );
        memory.Remember(box, sizes, measure, context);
        return true;
    }
}
