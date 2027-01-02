using System.Runtime.CompilerServices;
using Darkraise.Css.Values;

namespace Darkraise.Layout;

// Subgrids (CSS Grid 2 §9): an item that takes the tracks it spans for its own. What stands in it sizes the tracks as the
// grid's own items do, and it is laid out in what they came to.
internal static partial class GridLayout
{
    private static readonly TrackSize SetSize = new(new(Sizing.Fixed, CssNumeric.Px(0)), new(Sizing.Fixed, CssNumeric.Px(0)));

    private sealed partial class Grid
    {
        // The tracks this grid takes from the one around it, per axis.
        private readonly SubgridTracks? _outerColumns = given.Columns;
        private readonly SubgridTracks? _outerRows = given.Rows;

        // What sizes the tracks of an axis: the grid's items, and for a subgrid those in it.
        private readonly List<Item>?[] _sizers = new List<Item>?[2];

        private SubgridTracks? Outer(int index) => index == Columns ? _outerColumns : _outerRows;

        private List<Item> Sizers(int index) => _sizers[index] ?? _items;

        private float GapOf(int index, float? basis)
        {
            CssProperty property = index == Columns ? BoxStyles.ColumnGap : BoxStyles.RowGap;
            return Outer(index) is { } outer && _style.Get(property) is not CssNumeric ? outer.Gap : _style.Gap(property, basis);
        }

        private static bool IsSubgrid(LayoutBox child, int index) =>
            child.IsGridContainer
            && child.Crossing is null
            && child.Style.IsSubgrid(index == Columns ? BoxStyles.GridTemplateColumns : BoxStyles.GridTemplateRows)
            && !child.ContainsLayoutOrPaint()
            && !child.ContainsWidth()
            && !child.ContainsHeight();

        // The names of the lines: those of the grid around it, and its own from the first line on.
        private void TakeOuterTracks(Axis axis, SubgridTracks outer, CssValueList own)
        {
            axis.ExplicitCount = outer.Count;
            foreach ((string name, int at) in outer.Names)
                Name(name, at);
            context.Step(own.Items.Count);
            long written = 0;
            foreach (CssValue item in own.Items)
                written += item switch
                {
                    CssLineNames => 1,
                    CssFunctionValue { Arguments: [CssNumericLiteral times, CssValueList names] } => (long)times.Value
                        * names.Items.Count,
                    _ => 0,
                };
            int line = 0;
            foreach (CssValue item in own.Items)
            {
                if (item is CssLineNames names)
                    NameNext(names);
                else if (item is CssFunctionValue { Arguments: [var count, CssValueList repeated] })
                {
                    context.Step(repeated.Items.Count);
                    long times = count is CssNumericLiteral number
                        ? (long)number.Value
                        : Math.Max(0, outer.Count + 1 - written) / repeated.Items.Count;
                    for (int i = 0; i < times && line <= outer.Count; i++)
                        foreach (CssValue part in repeated.Items)
                            NameNext((CssLineNames)part);
                }
            }

            void NameNext(CssLineNames names)
            {
                if (line <= outer.Count)
                    foreach (string name in names.Names)
                        Name(name, line);
                line++;
            }

            void Name(string name, int at)
            {
                context.Step(1);
                context.Budget.TakeLines(BytesPerLineName);
                _nameBytes += BytesPerLineName;
                if (!context.Budget.AreLinesCut)
                    axis.AddName(name, at);
            }
        }

        // There is no track past those of the grid around it: what is placed there stands on the nearest one.
        private void HoldInOuterTracks()
        {
            for (int index = Columns; index <= Rows; index++)
            {
                if (Outer(index) is not { Count: var count })
                    continue;
                foreach (Item item in _items)
                {
                    item.Span[index] = Math.Min(item.Span[index], count);
                    if (item.Start[index] is not { } start)
                        continue;
                    int first = Math.Clamp(start, 0, count - 1);
                    (item.Start[index], item.Span[index]) = (
                        first,
                        Math.Clamp(start + item.Span[index], first + 1, count) - first
                    );
                }
            }
        }

        private void BuildOuterTracks(Axis axis, SubgridTracks outer)
        {
            context.Budget.TakeLines((long)BytesPerTrack * outer.Count);
            context.Step(outer.Count);
            for (int i = 0; i < outer.Count; i++)
                axis.Tracks.Add(
                    new Track
                    {
                        Size = SetSize,
                        MinKind = Sizing.Fixed,
                        MaxKind = Sizing.Fixed,
                        Base = outer.Sizes[i],
                        Limit = outer.Sizes[i],
                        Position = outer.Starts[i],
                    }
                );
        }

        private static float EndOf(Axis axis) => axis.Tracks is [.., var last] ? last.Position + last.Base : 0;

        // What a box's edges, or those of a subgrid, take from its area.
        private static (float Start, float End) EdgesOf(LayoutBox child, int index, float? area)
        {
            BoxEdges border = TableLayout.BorderOf(child);
            BoxEdges padding = TableLayout.PaddingOf(child, area);
            if (index == Rows)
                return (
                    border.Top + padding.Top + (child.Style.Margin(0, area) ?? 0),
                    border.Bottom + padding.Bottom + (child.Style.Margin(2, area) ?? 0)
                );
            float left = border.Left + padding.Left + (child.Style.Margin(3, area) ?? 0);
            float right = border.Right + padding.Right + (child.Style.Margin(1, area) ?? 0);
            return child.OuterFlow.IsRightToLeft ? (right, left) : (left, right);
        }

        // Whether the columns of a subgrid follow each other the other way than those around it.
        private static bool IsTurned(LayoutBox child, int index) =>
            index == Columns && child.Flow.IsRightToLeft != child.OuterFlow.IsRightToLeft;

        private static void Turn(float[] starts, float[] sizes, (string Name, int Line)[] names)
        {
            float whole = starts[^1] + sizes[^1];
            for (int i = 0; i < starts.Length; i++)
                starts[i] = whole - starts[i] - sizes[i];
            Array.Reverse(starts);
            Array.Reverse(sizes);
            for (int i = 0; i < names.Length; i++)
                names[i].Line = starts.Length - names[i].Line;
            Array.Reverse(names);
        }

        private static float Within(LayoutBox child, int index, float size, float areaWidth)
        {
            (float start, float end) = EdgesOf(child, index, areaWidth);
            return Math.Max(0, size - start - end);
        }

        // The tracks a subgrid spans as it has them; without sizes while it is asked for what they have to hold.
        private SubgridTracks TracksFor(Item item, int index, float? areaWidth, bool isSized)
        {
            Axis axis = _axes[index];
            int first = item.Start[index]!.Value;
            int count = item.Span[index];
            context.Step(2 * count);
            float[] starts = new float[count];
            float[] sizes = new float[count];
            if (isSized)
            {
                (float before, float after) = EdgesOf(item.Box, index, areaWidth);
                float origin = axis.Tracks[first].Position + before;
                Track last = axis.Tracks[first + count - 1];
                float half = HalfGap(item.Box, index, axis.Gap, Math.Max(0, last.Position + last.Used - after - origin));
                for (int i = 0; i < count; i++)
                {
                    Track track = axis.Tracks[first + i];
                    float start = track.Position + (i == 0 ? before : half);
                    float end = track.Position + track.Used - (i == count - 1 ? after : half);
                    (starts[i], sizes[i]) = (start - origin, Math.Max(0, end - start));
                }
            }
            (string, int)[] names = axis.NamesIn(first - axis.Offset, count);
            context.Step(names.Length);
            if (IsTurned(item.Box, index))
                Turn(starts, sizes, names);
            return new SubgridTracks(starts, sizes, names, axis.Gap);
        }

        // What a subgrid's own gap takes from each side of a track, where the gap around it is another one.
        private static float HalfGap(LayoutBox child, int index, float around, float? size) =>
            child.Style.Get(index == Columns ? BoxStyles.ColumnGap : BoxStyles.RowGap) is CssNumeric
                ? (child.Style.Gap(index == Columns ? BoxStyles.ColumnGap : BoxStyles.RowGap, size) - around) / 2
                : 0;

        private SubgridTracks? GivenTo(Item item, int index, float areaWidth)
        {
            if (!item.IsSubgrid[index])
                return null;
            // The item's box remembers them. Past the budget it is a grid of its own.
            (int first, int count) = (item.Start[index]!.Value - _axes[index].Offset, item.Span[index]);
            context.Budget.TakeLines(SubgridTracks.BytesOf(count, _axes[index].NameCount(first, count)));
            return context.Budget.AreLinesCut ? null : TracksFor(item, index, areaWidth, isSized: true);
        }

        // What stands in a subgrid, as it sizes the columns of this grid.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private List<Item> ColumnsIn(Item item)
        {
            var inner = new Grid(
                item.Box,
                null,
                null,
                0,
                float.PositiveInfinity,
                context,
                given: new(
                    TracksFor(item, Columns, null, isSized: false),
                    item.IsSubgrid[Rows] ? TracksFor(item, Rows, null, isSized: false) : null
                )
            );
            inner.Prepare(default, default);
            inner._axes[Columns].Gap = inner.GapOf(Columns, null);
            inner.ColumnContributions();
            inner.ReleaseTracks();
            return inner.Sizers(Columns);
        }

        // The same for the rows, for which its items are laid out as wide as they will be.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private List<Item> RowsIn(Item item, float areaWidth)
        {
            var inner = new Grid(
                item.Box,
                InlineSize(item, areaWidth, null),
                null,
                0,
                float.PositiveInfinity,
                context,
                given: new(
                    item.IsSubgrid[Columns] ? TracksFor(item, Columns, areaWidth, isSized: true) : null,
                    TracksFor(item, Rows, areaWidth, isSized: false)
                )
            );
            inner.Prepare(new(inner.Width), default);
            inner._axes[Columns].Gap = inner.GapOf(Columns, inner.Width);
            inner._axes[Rows].Gap = inner.GapOf(Rows, null);
            inner.SizeColumns();
            inner.MeasureAll();
            inner.GatherSizing(Rows);
            item.Box.Item?.Forget();
            inner.ReleaseTracks();
            return inner.Sizers(Rows);
        }

        // Puts what stands in a subgrid beside the grid's own items, at the edges of the subgrid with these. The edges alone are
        // items too, so that an empty subgrid has room for them.
        private void GatherSizing(int index)
        {
            _sizers[index] = null;
            if (!_items.Exists(item => item.IsSubgrid[index]))
                return;
            var all = new List<Item>();
            foreach (Item item in _items)
            {
                if (!item.IsSubgrid[index])
                {
                    all.Add(item);
                    continue;
                }
                float? area = index == Columns ? null : AreaSize(_axes[Columns], item, Columns);
                (float before, float after) = EdgesOf(item.Box, index, area);
                float half = HalfGap(item.Box, index, _axes[index].Gap, null);
                int start = item.Start[index]!.Value;
                int count = item.Span[index];
                if (count == 1)
                    all.Add(Edge(start, before + after));
                else
                {
                    all.Add(Edge(start, before));
                    all.Add(Edge(start + count - 1, after));
                }
                foreach (Item inner in index == Columns ? ColumnsIn(item) : RowsIn(item, area!.Value))
                {
                    context.Step(1);
                    int at = inner.Start[index]!.Value;
                    if (IsTurned(item.Box, index))
                        at = count - at - inner.Span[index];
                    float more = (at == 0 ? before : half) + (at + inner.Span[index] == count ? after : half);
                    var outer = new Item(inner.Box) { IsHollow = inner.IsHollow, BaselineShift = inner.BaselineShift };
                    (outer.Start[index], outer.Span[index]) = (start + at, inner.Span[index]);
                    outer.MinContent[index] = Math.Max(0, inner.MinContent[index] + more);
                    outer.MaxContent[index] = Math.Max(0, inner.MaxContent[index] + more);
                    outer.Edges[index] = Math.Max(0, inner.Edges[index] + more);
                    outer.OwnMinimum[index] = inner.OwnMinimum[index];
                    all.Add(outer);
                }

                Item Edge(int track, float size)
                {
                    var edge = new Item(item.Box) { IsHollow = true };
                    edge.Start[index] = track;
                    edge.MinContent[index] = edge.MaxContent[index] = edge.Edges[index] = Math.Max(0, size);
                    return edge;
                }
            }
            _sizers[index] = all;
        }
    }
}
