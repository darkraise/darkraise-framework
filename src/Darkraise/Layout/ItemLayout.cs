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
        HeightUse Height = HeightUse.Definite,
        SubgridTracks? Columns = null,
        SubgridTracks? Rows = null
    );

    private sealed class Result
    {
        internal int Pass = -1;
        internal Sizes Sizes;
        internal float? Baseline;
        private int _overwrites;
        private LayoutResult _result;
        private (int Depth, int Cuts) _columns;

        internal void Save(LayoutBox box, in Sizes sizes, LayoutContext context) =>
            (Pass, _overwrites, Sizes, _result, _columns) = (
                context.Pass,
                context.Overwrites,
                sizes,
                LayoutResult.Of(box),
                (context.ColumnDepth, context.Cuts)
            );

        internal void Renew(LayoutContext context) => (Pass, _overwrites) = (context.Pass, context.Overwrites);

        // Whether this pass laid the content out so and a measure changed it since.
        internal bool IsOverwritten(LayoutContext context) => Pass == context.Pass && _overwrites != context.Overwrites;

        // Whether the content of the box is still as this layout left it: a flow of columns that is cut moves it.
        internal bool Holds(LayoutBox box, LayoutContext context) =>
            _columns.Depth == 0 && context.ColumnDepth == 0
                ? context.Holds(box, Pass, _overwrites)
                : Pass == context.Pass && _overwrites == context.Overwrites && _columns == (context.ColumnDepth, context.Cuts);

        // Whether the height it found is that of a layout now: columns in columns are given fewer tries at theirs.
        internal bool IsTrue(LayoutContext context) => Pass >= context.Since && _columns.Depth == context.ColumnDepth;

        internal void Restore(LayoutBox box) => _result.Restore(box);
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
        internal bool IsStale { get; set; }

        internal float? MeasuredBaseline => _measure?.Baseline;

        internal bool Reuse(LayoutBox box, in Sizes sizes, bool measure, LayoutContext context)
        {
            bool held = _content.Sizes == sizes && _content.Holds(box, context);
            if (measure && Find(sizes, context) is { } known)
                _measure = known;
            else if (!held)
                return false;
            Result kept = held ? _content : _measure!;
            kept.Restore(box);
            kept.Renew(context);
            IsStale = !held;
            return true;
        }

        internal bool IsOverwritten(LayoutContext context) => _content.IsOverwritten(context);

        // What this pass laid the content out for last.
        internal Sizes? LaidOutSizes(LayoutContext context) => _content.Pass == context.Pass ? _content.Sizes : null;

        // What is in the box was laid out without it.
        internal void Forget() => _content.Pass = -1;

        // Null where the content was laid out for other sizes since the measure.
        internal Sizes? SizesToMeasureAgain(LayoutContext context) => _content.Pass == context.Pass ? null : _measure?.Sizes;

        private Result? Find(in Sizes sizes, LayoutContext context)
        {
            foreach (Result measure in _measures)
                if (measure.Sizes == sizes && measure.IsTrue(context))
                    return measure;
            return null;
        }

        internal void Remember(LayoutBox box, in Sizes sizes, bool measure, LayoutContext context)
        {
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

    // Whether the item has to be laid out again before it is placed. A measure leaves the content of an item that keeps its size
    // otherwise only where lines lie across each other.
    internal static bool IsStale(LayoutBox box, LayoutContext context) =>
        box.Item is { } item && (item.IsStale || context.IsVertical && item.IsOverwritten(context));

    // Whether an item's content is laid out as it was measured last. Where an earlier pass measured it, and this one asked for no
    // other layout of it yet, it is laid out so now, as it would be had this one measured it.
    internal static bool IsAsMeasured(LayoutBox box, LayoutContext context)
    {
        if (box.Item is { } item && item.IsOverwritten(context))
            return false;
        if (!box.IsStale)
            return true;
        if (box.Item!.SizesToMeasureAgain(context) is not { } sizes)
            return false;
        Lay(box, sizes, context, measure: true);
        return true;
    }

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
        Lay(box, sizes, context, measure);
        return true;
    }

    private static void Lay(LayoutBox box, in Sizes sizes, LayoutContext context, bool measure)
    {
        // An outside marker is placed by the baseline of this layout.
        box.Item!.IsStale = false;
        (LayoutBox? Box, SubgridTracks?, SubgridTracks?) around = context.Subgrid;
        context.Subgrid = (box, sizes.Columns, sizes.Rows);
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
        context.Subgrid = around;
        box.Item!.Remember(box, sizes, measure, context);
    }
}
