using System.Numerics;
using System.Runtime.CompilerServices;
using Darkraise.Css;
using Darkraise.Css.Values;

namespace Darkraise.Layout;

/// <summary>
/// Grid layout (CSS Grid 2): the explicit grid from the templates, line placement and auto-placement, the track
/// sizing algorithm (§12) on columns then rows, content alignment of the tracks and self alignment of the items in
/// their areas. Items are laid out as block formatting context roots in their grid areas; their X and Y are relative
/// to the container's border box, as a block container's children are.
/// </summary>
internal static partial class GridLayout
{
    // The grids around one that still lays its items out to find its own widths, and around one that sizes its columns again for
    // the heights of its rows.
    private const int MostAroundMeasured = 4;
    private const int MostAroundFollowing = 8;

    // Lays out a grid container's items in a content box `width` wide and `definiteHeight` high when definite; returns
    // the content height an auto height takes (the box's own min and max heights are applied by its caller too).
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static float Layout(
        LayoutBox box,
        float width,
        float? definiteHeight,
        float minHeight,
        float maxHeight,
        LayoutContext context
    ) => new Grid(box, width, definiteHeight, minHeight, maxHeight, context, given: Given(box, context)).Run();

    // A grid container's min-content and max-content content widths: its columns sized under each constraint.
    internal static (float Min, float Max) Intrinsic(LayoutBox box, LayoutContext context) =>
        new Grid(box, null, null, 0, float.PositiveInfinity, context, box.ContainsWidth()).IntrinsicWidths();

    // The height of the rows of a grid without its items.
    internal static float EmptyHeight(LayoutBox box, float width, LayoutContext context) =>
        new Grid(box, width, null, 0, float.PositiveInfinity, context, isEmpty: true, given: Given(box, context)).RowsHeight();

    // The tracks a subgrid has from the grid around it, null where it has its own.
    private readonly record struct Outside(SubgridTracks? Columns, SubgridTracks? Rows);

    private static Outside Given(LayoutBox box, LayoutContext context) =>
        ReferenceEquals(context.Subgrid.Box, box) ? new(context.Subgrid.Columns, context.Subgrid.Rows) : default;

    private enum Sizing : byte
    {
        Fixed,
        Auto,
        MinContent,
        MaxContent,
        Flex,
        FitContent,
    }

    // How free space is treated: definite, indefinite while laying out (rows of an auto height), or a min-content or
    // max-content constraint while finding the container's intrinsic widths.
    private enum Mode : byte
    {
        Definite,
        Indefinite,
        MinContent,
        MaxContent,
    }

    // A track sizing function as written: a length or percentage, a flex factor, a keyword, or fit-content()'s limit.
    private readonly record struct TrackFunction(Sizing Kind, CssNumeric? Length = null, float Flex = 0)
    {
        internal static readonly TrackFunction AutoTrack = new(Sizing.Auto);
    }

    private readonly record struct TrackSize(TrackFunction Min, TrackFunction Max);

    // The size an auto repetition is counted against, or the least of it.
    private readonly record struct Room(float? Size, bool IsLeast = false);

    private sealed class Track
    {
        internal TrackSize Size;
        internal bool Collapsed;

        // Resolved for one run of the algorithm: a fixed min or max's value, fit-content()'s limit.
        internal Sizing MinKind;
        internal Sizing MaxKind;
        internal float MinValue;
        internal float MaxValue;
        internal float FlexFactor;

        internal float Base;
        internal float Limit;
        internal float Planned;

        // An infinite growth limit just became the track's size: the step after may still grow it.
        internal bool GrowsOn;
        internal float Position;

        internal bool IsFlex => MaxKind == Sizing.Flex;

        internal bool IntrinsicMin => MinKind is Sizing.Auto or Sizing.MinContent or Sizing.MaxContent;

        internal bool ContentMin => MinKind is Sizing.MinContent or Sizing.MaxContent;

        internal bool IntrinsicMax => MaxKind is Sizing.Auto or Sizing.MinContent or Sizing.MaxContent or Sizing.FitContent;

        internal bool MaxContentMax => MaxKind is Sizing.Auto or Sizing.MaxContent or Sizing.FitContent;

        internal float Used => Collapsed ? 0 : Base;
    }

    // One axis of the grid: its explicit template, then its tracks once the items are placed.
    private sealed class Axis
    {
        internal readonly List<TrackSize> Explicit = [];
        internal readonly Dictionary<string, List<int>> Names = new(StringComparer.Ordinal);
        internal TrackSize[] AutoTracks = [new(TrackFunction.AutoTrack, TrackFunction.AutoTrack)];

        // The explicit tracks a repeat(auto-fit) made: collapsed when no item is placed in them.
        internal int AutoFitStart = -1;
        internal int AutoFitEnd = -1;

        // How often an auto repetition repeats.
        internal int Repetitions;

        // The explicit grid's size: the template's tracks, or more when grid-template-areas has more.
        internal int ExplicitCount;

        // The final grid: tracks from the start-most implicit line; Offset is where explicit line 0 is.
        internal readonly List<Track> Tracks = [];
        internal int Offset;
        internal float Gap;

        internal void AddName(string name, int line)
        {
            if (!Names.TryGetValue(name, out List<int>? lines))
                Names[name] = lines = [];
            int at = lines.Count == 0 || lines[^1] < line ? ~lines.Count : lines.BinarySearch(line);
            if (at < 0)
                lines.Insert(~at, line);
        }

        internal UsedTracks Used(bool isSubgrid) =>
            new([.. Tracks.Select(track => track.Used)], Offset, Repetitions) { IsSubgrid = isSubgrid };

        // The names of the lines around tracks of the explicit grid, each with its line from the first of these.
        internal (string Name, int Line)[] NamesIn(int first, int count) =>
            Names.Count == 0
                ? []
                : [.. Sorted[Before(first)..Before(first + count + 1)].Select(name => (name.Name, name.Line - first))];

        internal int NameCount(int first, int count) => Names.Count == 0 ? 0 : Before(first + count + 1) - Before(first);

        // How many stand before a line.
        private int Before(int line)
        {
            (int low, int high) = (0, Sorted.Length);
            while (low < high)
            {
                int middle = (low + high) / 2;
                (low, high) = Sorted[middle].Line < line ? (middle + 1, high) : (low, middle);
            }
            return low;
        }

        private (string Name, int Line)[] Sorted =>
            _sorted ??= [
                .. Names
                    .SelectMany(lines => lines.Value.Select(line => (Name: lines.Key, Line: line)))
                    .OrderBy(name => name.Line)
                    .ThenBy(name => name.Name, StringComparer.Ordinal),
            ];

        private (string Name, int Line)[]? _sorted;

        internal TrackSize SizeOf(int line)
        {
            if (line >= 0 && line < Explicit.Count)
                return Explicit[line];
            int n = AutoTracks.Length;
            if (line >= 0)
                return AutoTracks[(line - Explicit.Count) % n];
            return AutoTracks[n - 1 - ((-line - 1) % n)];
        }
    }

    private sealed class Item(LayoutBox box)
    {
        internal LayoutBox Box { get; } = box;

        // Per axis (0 columns, 1 rows): the first track and the span; Start is null until the item is placed.
        internal readonly int?[] Start = new int?[2];
        internal readonly int[] Span = [1, 1];
        internal readonly bool[] IsSubgrid = new bool[2];

        // The edge of a subgrid, with nothing in it.
        internal bool IsHollow { get; init; }

        // Contributions per axis, as margin boxes: min-content, max-content and, while the axis is sized, the minimum.
        internal readonly float[] MinContent = new float[2];
        internal readonly float[] MaxContent = new float[2];
        internal readonly float[] Minimum = new float[2];

        // The margins, borders and padding per axis, and the content size of the box's own min-width and min-height.
        internal readonly float[] Edges = new float[2];
        internal readonly float[] OwnMinimum = new float[2];

        // The height of the item's rows once its width follows it.
        internal float? RowsHeight;

        // The content width the item was last laid out at, and whether that layout happened.
        internal float LaidOutWidth;
        internal SubgridTracks? LaidOutColumns;

        // A baseline-aligned item's offset in its row from its margin box's top: the group's largest ascent less its own.
        internal float? BaselineShift;
        internal bool LaidOut;

        internal int End(int axis) => Start[axis]!.Value + Span[axis];
    }

    // A line placement value: auto, a number, a name, or a span of either.
    private readonly record struct LineValue(bool Auto, bool IsSpan, int Number, string? Name)
    {
        internal static LineValue Of(CssValue value) =>
            value switch
            {
                CssCustomIdent ident => new(false, false, 1, ident.Name),
                CssValueList list => FromList(list),
                _ => new(true, false, 0, null),
            };

        private static LineValue FromList(CssValueList list)
        {
            bool span = false;
            int number = 1;
            string? name = null;
            foreach (CssValue item in list.Items)
            {
                if (item is CssKeyword { Name: "span" })
                    span = true;
                else if (item is CssNumericLiteral literal)
                    number = (int)Math.Clamp(literal.Value, -LayoutLimits.MaxGridTracks, LayoutLimits.MaxGridTracks);
                else if (item is CssCustomIdent ident)
                    name = ident.Name;
            }
            return new(false, span, number, name);
        }
    }

    private sealed partial class Grid(
        LayoutBox box,
        float? width,
        float? definiteHeight,
        float minHeight,
        float maxHeight,
        LayoutContext context,
        bool isEmpty = false,
        Outside given = default
    )
    {
        private const int Columns = 0;
        private const int Rows = 1;
        private const int BytesPerTrack = 160;
        private const int BytesPerLineName = 160;

        // The tracks a grid gets on an axis once the pass keeps no more lines: the items past them are held on the last.
        private const int TracksPastBudget = 64;

        private readonly ComputedStyle _style = box.Style;
        private readonly LayoutUnits _units = new(box.Style);
        private readonly Axis[] _axes = [new(), new()];
        private readonly List<Item> _items = [];
        private long _nameBytes;
        private float _height;

        private float? Width => width;

        // Each step that lays items out is a method of its own, so a level of nested grids holds little on the stack
        // (D6: 256 levels in 512 KiB in Debug).
        internal float Run()
        {
            Begin();
            MeasureAll();
            float content = SizeRows();
            bool follow = FollowRows();
            if (follow)
            {
                SizeColumns();
                MeasureAll();
            }
            FinishRows(follow);
            (_sizers[Columns], _sizers[Rows]) = (null, null);
            for (int i = 0; i < _items.Count; i++)
                FinalLayout(_items[i]);
            SetBaseline();
            ReleaseTracks();
            KeepTracks();
            return content;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Begin()
        {
            Prepare(new(width), definiteHeight is null ? Indefinite(maxHeight, minHeight) : new(definiteHeight));
            _axes[Columns].Gap = GapOf(Columns, width);
            _axes[Rows].Gap = GapOf(Rows, definiteHeight);
            SizeColumns();
        }

        private void MeasureAll()
        {
            for (int i = 0; i < _items.Count; i++)
                Measure(_items[i]);
            AlignBaselines();
            if (_outerRows is null)
                GatherSizing(Rows);
        }

        private void SizeColumns()
        {
            if (_outerColumns is not null)
                return;
            Axis columns = _axes[Columns];
            ColumnContributions();
            SizeTracks(columns, Columns, width, Mode.Definite);
            AlignTracks(columns, width!.Value, StaticEdges.ToLogical(_style.Keyword(BoxStyles.JustifyContent), box.Flow));
        }

        // Sizes the rows in the height given or in an indefinite one, whose height they then give the grid.
        private float SizeRows()
        {
            Axis rows = _axes[Rows];
            if (_outerRows is not null)
                return _height = definiteHeight ?? EndOf(rows);
            SizeTracks(rows, Rows, definiteHeight, definiteHeight is null ? Mode.Indefinite : Mode.Definite);
            float content = Total(rows);
            _height = definiteHeight ?? Math.Max(minHeight, Math.Min(content, maxHeight));
            AlignTracks(rows, _height, _style.Keyword(BoxStyles.AlignContent));
            return content;
        }

        // As in Chrome the rows are sized again in the height they gave the grid only where a row or the gap is a share of it, or
        // the columns have changed: auto rows stay as high as their content past a max-height. A height fixed from outside but
        // indefinite for the content comes as an equal min and max height.
        private void FinishRows(bool again)
        {
            Axis rows = _axes[Rows];
            again |=
                definiteHeight is null
                && (
                    minHeight == maxHeight
                    || _style.HasPercentRow()
                    || _style.HasPercent(BoxStyles.RowGap)
                    || rows.Tracks.Exists(track => track.IsFlex)
                );
            if (again && _outerRows is null)
            {
                rows.Gap = GapOf(Rows, _height);
                SizeTracks(rows, Rows, _height, Mode.Definite);
                AlignTracks(rows, _height, _style.Keyword(BoxStyles.AlignContent));
            }
            PlaceOutOfFlow(_height);
        }

        // The columns have to be sized again where the width of an item follows the height of its rows through a ratio, now that
        // these have one: a tile beside a higher card grows with it, as in Chrome.
        private bool FollowRows()
        {
            bool follow = false;
            if (context.OverBudget || box.GridsAround >= MostAroundFollowing)
                return follow;
            foreach (Item item in _items)
            {
                float area = AreaSize(_axes[Rows], item, Rows);
                if (!FollowsRows(item, area))
                    continue;
                item.RowsHeight = area;
                follow = true;
            }
            return follow;
        }

        private bool FollowsRows(Item item, float area)
        {
            LayoutBox child = item.Box;
            if (!child.HoldsFollowingWidth || child.Part is not (TablePart.None or TablePart.Table))
                return false;
            if (!child.IsAnonymous && child.Style.Get(BoxStyles.Width) is CssNumeric { HasPercent: false })
                return false;
            bool percent = !child.IsAnonymous && child.Style.HasPercentHeight();
            if (!percent && StretchedHeight(item, 0, area, forWidth: true) is null)
                return false;
            // Tracks of a fixed size, or of a share alone, ask no item for its width.
            for (int t = item.Start[Columns]!.Value; t < item.End(Columns); t++)
                if (_axes[Columns].Tracks[t] is { IntrinsicMin: true } or { IntrinsicMax: true })
                    return true;
            return false;
        }

        internal float RowsHeight()
        {
            Prepare(new(width), Indefinite(maxHeight, minHeight));
            Axis rows = _axes[Rows];
            if (_outerRows is not null)
            {
                ReleaseTracks();
                return EndOf(rows);
            }
            rows.Gap = GapOf(Rows, null);
            SizeTracks(rows, Rows, null, Mode.Indefinite);
            ReleaseTracks();
            return Total(rows);
        }

        internal (float Min, float Max) IntrinsicWidths()
        {
            BeginIntrinsic();
            float min = IntrinsicWidth(Mode.MinContent);
            float max = IntrinsicWidth(Mode.MaxContent);
            ReleaseTracks();
            return (min, max);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void BeginIntrinsic()
        {
            BoxEdges padding = _style.PaddingEdges(null);
            BoxEdges border = _style.BorderWidths();
            float bp = padding.Horizontal + border.Horizontal;
            bool borderBox = _style.IsBorderBox();
            float? maxWidth = ContentSize(_style.LengthOrNull(BoxStyles.MaxWidth, null), borderBox, bp);
            float? minWidth = ContentSize(_style.LengthOrNull(BoxStyles.MinWidth, null), borderBox, bp);
            Prepare(Indefinite(maxWidth ?? float.PositiveInfinity, minWidth ?? 0), default);
            _axes[Columns].Gap = GapOf(Columns, null);
        }

        // Laying items out for their widths multiplies what is done in them with each grid, so only the outer ones do it.
        private bool IsDeep => box.GridsAround >= MostAroundMeasured;

        // Where an item's width follows its rows they are sized for it, which lays the items out.
        private float IntrinsicWidth(Mode mode)
        {
            (Axis columns, Axis rows) = (_axes[Columns], _axes[Rows]);
            foreach (Item item in _items)
                item.RowsHeight = null;
            ColumnContributions();
            SizeTracks(columns, Columns, null, mode);
            if (
                _outerRows is not null
                || IsDeep
                || !_items.Exists(item => item.Box is { HoldsFollowingWidth: true, Part: TablePart.None or TablePart.Table })
            )
                return Total(columns);
            AlignTracks(columns, Total(columns), "start");
            List<LaidOutItem>? before = box.LaidOutPass == context.Pass ? LaidOutItems() : null;
            MeasureAll();
            float? height = box.StyledHeight;
            rows.Gap = GapOf(Rows, height);
            SizeTracks(rows, Rows, height, height is null ? Mode.Indefinite : Mode.Definite);
            if (FollowRows())
            {
                ColumnContributions();
                SizeTracks(columns, Columns, null, mode);
            }
            if (before is not null)
                LayOutAgain(before);
            return Total(columns);
        }

        private readonly record struct LaidOutItem(
            LayoutBox Box,
            ItemLayout.Sizes Sizes,
            LayoutResult Result,
            float? HeightBasis,
            float? StyledHeight
        );

        private List<LaidOutItem> LaidOutItems()
        {
            var items = new List<LaidOutItem>(_items.Count);
            foreach (Item item in _items)
                if (item.Box is var child && child.Item?.LaidOutSizes(context) is { } sizes)
                    items.Add(new(child, sizes, LayoutResult.Of(child), child.HeightBasis, child.StyledHeight));
            return items;
        }

        // Measuring the items leaves them other than this pass had laid them out, which the boxes around may have remembered.
        private void LayOutAgain(List<LaidOutItem> items)
        {
            foreach (LaidOutItem item in items)
            {
                StyledHeights.Give(item.Box, item.HeightBasis, item.StyledHeight, context);
                ItemLayout.Run(item.Box, item.Sizes, context, measure: false, canSkip: false);
                item.Result.Restore(item.Box);
            }
        }

        // Grids inside one another all hold their tracks and line names while the innermost is laid out.
        private void ReleaseTracks()
        {
            context.Budget.TakeLines(-(long)BytesPerTrack * (_axes[Columns].Tracks.Count + _axes[Rows].Tracks.Count));
            context.Budget.TakeLines(-_nameBytes);
            _nameBytes = 0;
        }

        // A repeat() multiplies its names, so each is paid for before it is kept.
        private void NameLine(Axis axis, CssLineNames names)
        {
            long bytes = (long)BytesPerLineName * names.Names.Count;
            context.Step(names.Names.Count);
            context.Budget.TakeLines(bytes);
            _nameBytes += bytes;
            if (context.Budget.AreLinesCut)
                return;
            foreach (string name in names.Names)
                axis.AddName(name, axis.Explicit.Count);
        }

        // The used tracks a script reads back; without them it reads the template as computed.
        private void KeepTracks()
        {
            int tracks = _axes[Columns].Tracks.Count + _axes[Rows].Tracks.Count;
            long bytes = sizeof(float) * (long)tracks;
            context.Budget.TakeLines(bytes - box.LineBytes);
            box.LineBytes = bytes;
            box.Tracks = context.Budget.AreLinesCut
                ? null
                : (_axes[Columns].Used(_outerColumns is not null), _axes[Rows].Used(_outerRows is not null));
        }

        private static float? ContentSize(float? value, bool borderBox, float bp) =>
            value is { } v ? Math.Max(0, borderBox ? v - bp : v) : null;

        // An indefinite size's limit for auto repetitions: the max size, else the min size, which they have to reach.
        private static Room Indefinite(float max, float min) =>
            float.IsFinite(max) ? new(max)
            : min > 0 ? new(min, IsLeast: true)
            : default;

        private static float Total(Axis axis)
        {
            float total = 0;
            int open = 0;
            foreach (Track track in axis.Tracks)
            {
                total += track.Used;
                open += track.Collapsed ? 0 : 1;
            }
            return total + axis.Gap * Math.Max(0, open - 1);
        }

        // The templates, the items and their placement.
        private void Prepare(Room columnSpace, Room rowSpace)
        {
            ReadTemplate(Columns, BoxStyles.GridTemplateColumns, BoxStyles.GridAutoColumns, columnSpace, BoxStyles.ColumnGap);
            ReadTemplate(Rows, BoxStyles.GridTemplateRows, BoxStyles.GridAutoRows, rowSpace, BoxStyles.RowGap);
            ReadAreas();
            foreach (LayoutBox child in box.Children)
            {
                if (isEmpty || child.IsOutOfFlow || ReferenceEquals(child, box.Legend))
                    continue;
                var item = new Item(child);
                if (!context.Budget.AreLinesCut)
                    (item.IsSubgrid[Columns], item.IsSubgrid[Rows]) = (IsSubgrid(child, Columns), IsSubgrid(child, Rows));
                _items.Add(item);
            }
            Place();
            BuildTracks(Columns);
            BuildTracks(Rows);
        }

        private void ReadTemplate(int index, CssProperty template, CssProperty auto, Room space, CssProperty gapProperty)
        {
            Axis axis = _axes[index];
            if (_style.Get(auto) is { } autoValue && TrackSizes(autoValue) is { Count: > 0 } autoSizes)
                axis.AutoTracks = [.. autoSizes];
            if (_style.Get(template) is not CssValueList list)
                return;
            if (_style.IsSubgrid(template))
            {
                if (Outer(index) is { } outer)
                    TakeOuterTracks(axis, outer, list);
                return;
            }
            float gap = _style.Gap(gapProperty, space.Size);
            int repetitions = axis.Repetitions = AutoRepetitions(list, space, gap);
            foreach (CssValue item in list.Items)
            {
                if (axis.Explicit.Count >= LayoutLimits.MaxGridTracks)
                    break;
                if (item is CssLineNames names)
                    NameLine(axis, names);
                else if (item is CssFunctionValue { Name: "repeat" } repeat)
                {
                    bool autoRepeat = repeat.Arguments[0] is CssKeyword;
                    int count = autoRepeat ? repetitions : (int)((CssNumericLiteral)repeat.Arguments[0]).Value;
                    if (repeat.Arguments[0] is CssKeyword { Name: "auto-fit" })
                        axis.AutoFitStart = axis.Explicit.Count;
                    var inner = (CssValueList)repeat.Arguments[1];
                    for (int r = 0; r < count && axis.Explicit.Count < LayoutLimits.MaxGridTracks; r++)
                    {
                        foreach (CssValue part in inner.Items)
                        {
                            if (part is CssLineNames repeatedNames)
                                NameLine(axis, repeatedNames);
                            else if (axis.Explicit.Count < LayoutLimits.MaxGridTracks)
                                axis.Explicit.Add(SizeOf(part));
                        }
                    }
                    if (axis.AutoFitStart >= 0 && axis.AutoFitEnd < 0)
                        axis.AutoFitEnd = axis.Explicit.Count;
                }
                else
                    axis.Explicit.Add(SizeOf(item));
            }
            axis.ExplicitCount = axis.Explicit.Count;
            context.Step(list.Items.Count + axis.ExplicitCount);
        }

        private static List<TrackSize>? TrackSizes(CssValue value)
        {
            if (value is CssValueList { Separator: CssSeparator.Space } list)
                return [.. list.Items.Where(item => item is not CssLineNames).Select(SizeOf)];
            return [SizeOf(value)];
        }

        private static TrackSize SizeOf(CssValue value)
        {
            if (value is CssFunctionValue { Name: "minmax" } minmax)
            {
                TrackFunction min = FunctionOf(minmax.Arguments[0]);
                return new(min.Kind == Sizing.Flex ? TrackFunction.AutoTrack : min, FunctionOf(minmax.Arguments[1]));
            }
            if (value is CssFunctionValue { Name: "fit-content" } fit)
                return new(TrackFunction.AutoTrack, new TrackFunction(Sizing.FitContent, fit.Arguments[0] as CssNumeric));
            TrackFunction function = FunctionOf(value);
            // A flex size alone is minmax(auto, <flex>).
            return new(function.Kind == Sizing.Flex ? TrackFunction.AutoTrack : function, function);
        }

        private static TrackFunction FunctionOf(CssValue value) =>
            value switch
            {
                CssNumericLiteral { Kind: CssNumericKind.Flex } flex => new(Sizing.Flex, Flex: (float)Math.Min(flex.Value, 1e30)),
                CssNumeric numeric => new(Sizing.Fixed, numeric),
                CssKeyword { Name: "min-content" } => new(Sizing.MinContent),
                CssKeyword { Name: "max-content" } => new(Sizing.MaxContent),
                _ => TrackFunction.AutoTrack,
            };

        // The repetitions an auto repeat() makes (§7.2.3.2): as many as fit in the space, or as few as fill the least there is,
        // at least one.
        private int AutoRepetitions(CssValueList list, Room space, float gap)
        {
            if (
                list.Items.FirstOrDefault(item => item is CssFunctionValue { Name: "repeat", Arguments: [CssKeyword, _] })
                is not CssFunctionValue repeat
            )
                return 0;
            if (space.Size is not { } available)
                return 1;
            float others = 0;
            int otherTracks = 0;
            foreach (CssValue item in list.Items)
            {
                if (item is CssLineNames || ReferenceEquals(item, repeat))
                    continue;
                if (item is CssFunctionValue { Name: "repeat" } fixedRepeat)
                {
                    int count = (int)((CssNumericLiteral)fixedRepeat.Arguments[0]).Value;
                    foreach (CssValue part in ((CssValueList)fixedRepeat.Arguments[1]).Items)
                        if (part is not CssLineNames)
                        {
                            others += count * DefiniteSize(SizeOf(part), available);
                            otherTracks += count;
                        }
                    continue;
                }
                others += DefiniteSize(SizeOf(item), available);
                otherTracks++;
            }
            float repeated = 0;
            int perRepetition = 0;
            foreach (CssValue part in ((CssValueList)repeat.Arguments[1]).Items)
                if (part is not CssLineNames)
                {
                    repeated += DefiniteSize(SizeOf(part), available);
                    perRepetition++;
                }
            float step = repeated + gap * perRepetition;
            int most = Math.Max(1, (LayoutLimits.MaxGridTracks - otherTracks) / Math.Max(1, perRepetition));
            if (!(step > 0))
                return 1;
            double fits = (available - others - gap * (otherTracks - 1)) / step;
            return (int)Math.Clamp(space.IsLeast ? Math.Ceiling(fits) : Math.Floor(fits), 1, most);
        }

        // A track's size for counting repetitions: its max function when definite, else its min, floored by the min.
        private float DefiniteSize(TrackSize size, float basis)
        {
            float? max = size.Max.Kind == Sizing.Fixed ? Resolve(size.Max.Length!, basis) : null;
            float? min = size.Min.Kind == Sizing.Fixed ? Resolve(size.Min.Length!, basis) : null;
            return max is { } m ? Math.Max(m, min ?? 0) : min ?? 0;
        }

        private float Resolve(CssNumeric length, float basis) => Math.Max(0, _style.Snap(length.Resolve(_style.Lengths, basis)));

        // grid-template-areas: each area's rows and columns name its start and end lines, and widen the explicit grid.
        private void ReadAreas()
        {
            if (_style.Get(BoxStyles.GridTemplateAreas) is not CssGridAreas areas)
                return;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            IReadOnlyList<IReadOnlyList<string?>> rows = areas.Rows;
            context.Step(rows.Count * areas.ColumnCount);
            for (int r = 0; r < rows.Count; r++)
            {
                for (int c = 0; c < rows[r].Count; c++)
                {
                    if (rows[r][c] is not { } name || !seen.Add(name))
                        continue;
                    int right = c;
                    while (right + 1 < rows[r].Count && rows[r][right + 1] == name)
                        right++;
                    int bottom = r;
                    while (bottom + 1 < rows.Count && rows[bottom + 1][c] == name)
                        bottom++;
                    _axes[Columns].AddName(name + "-start", c);
                    _axes[Columns].AddName(name + "-end", right + 1);
                    _axes[Rows].AddName(name + "-start", r);
                    _axes[Rows].AddName(name + "-end", bottom + 1);
                }
            }
            _axes[Columns].ExplicitCount = Math.Max(
                _axes[Columns].ExplicitCount,
                Math.Min(areas.ColumnCount, LayoutLimits.MaxGridTracks)
            );
            _axes[Rows].ExplicitCount = Math.Max(_axes[Rows].ExplicitCount, Math.Min(rows.Count, LayoutLimits.MaxGridTracks));
        }

        // §8.5: definite placements, then items locked to a line on the major axis, then the rest with the cursor.
        private void Place()
        {
            string flow = _style.Keyword(BoxStyles.GridAutoFlow);
            int minor = flow.StartsWith("column", StringComparison.Ordinal) ? Rows : Columns;
            int major = 1 - minor;
            bool dense = flow.EndsWith("dense", StringComparison.Ordinal);
            foreach (Item item in _items)
            {
                ComputedStyle style = item.Box.Style;
                bool anonymous = item.Box.IsAnonymous;
                ResolveLines(item, Columns, anonymous, style, BoxStyles.GridColumnStart, BoxStyles.GridColumnEnd);
                ResolveLines(item, Rows, anonymous, style, BoxStyles.GridRowStart, BoxStyles.GridRowEnd);
            }
            HoldInOuterTracks();
            int minorStart = 0;
            int majorStart = 0;
            foreach (Item item in _items)
            {
                minorStart = Math.Min(minorStart, item.Start[minor] ?? 0);
                majorStart = Math.Min(majorStart, item.Start[major] ?? 0);
            }
            var occupied = new Occupancy(minor, majorStart, minorStart, context);
            foreach (Item item in _items)
                if (item.Start[minor] is not null && item.Start[major] is not null)
                    occupied.Add(item);

            // Dense packing looks from the start for every item, but cells are only ever taken: an item as large as an
            // earlier one, held to the same lines, fits nowhere before that one.
            var found = new Dictionary<(int? Major, int? Minor, int MajorSpan, int MinorSpan), (int Major, int Minor)>();

            // Items locked to a major line: the first minor position that fits, past earlier ones in that line unless dense.
            var cursors = new Dictionary<int, int>();
            foreach (Item item in _items)
            {
                if (item.Start[major] is not { } line || item.Start[minor] is not null)
                    continue;
                (int?, int?, int, int) kind = (line, null, item.Span[major], item.Span[minor]);
                int position = dense ? found.GetValueOrDefault(kind).Minor : cursors.GetValueOrDefault(line);
                position = occupied.FindMinor(item, line, position, int.MaxValue);
                item.Start[minor] = position;
                if (dense)
                    found[kind] = (line, position);
                else
                    cursors[line] = position + item.Span[minor];
                occupied.Add(item);
            }

            int minorEnd = _axes[minor].ExplicitCount;
            foreach (Item item in _items)
                minorEnd = Math.Max(minorEnd, (item.Start[minor] ?? 0) + item.Span[minor]);
            minorEnd = Math.Min(minorEnd, LayoutLimits.MaxGridTracks);

            int cursorMajor = majorStart;
            int cursorMinor = minorStart;
            foreach (Item item in _items)
            {
                if (item.Start[major] is not null)
                    continue;
                (int?, int?, int, int) kind = (null, item.Start[minor], item.Span[major], item.Span[minor]);
                if (dense)
                    (cursorMajor, cursorMinor) = found.TryGetValue(kind, out (int, int) last) ? last : (majorStart, minorStart);
                if (item.Start[minor] is { } fixedMinor)
                {
                    if (!dense && fixedMinor < cursorMinor)
                        cursorMajor++;
                    cursorMinor = fixedMinor;
                    cursorMajor = occupied.FindMajor(item, cursorMajor, cursorMinor);
                }
                else
                {
                    int span = item.Span[minor];
                    while (cursorMajor < LayoutLimits.MaxGridTracks)
                    {
                        cursorMinor = occupied.FindMinor(item, cursorMajor, cursorMinor, minorEnd);
                        if (cursorMinor + span <= minorEnd)
                            break;
                        cursorMajor++;
                        cursorMinor = minorStart;
                    }
                    item.Start[minor] = cursorMinor;
                }
                item.Start[major] = cursorMajor;
                if (dense)
                    found[kind] = (cursorMajor, cursorMinor);
                occupied.Add(item);
            }
            HoldInOuterTracks();
        }

        // The cells placed items take: a bit per minor position for each major line, so placing an item costs the words its
        // area covers, and a search the words it passes.
        private sealed class Occupancy(int minor, int majorStart, int minorStart, LayoutContext context)
        {
            // BuildTracks makes no track from this line on, so nothing is told apart there.
            private const int End = 2 * LayoutLimits.MaxGridTracks;

            private readonly List<ulong[]> _lines = [];

            internal void Add(Item item)
            {
                int major = 1 - minor;
                int from = item.Start[minor]!.Value - minorStart;
                int to = Math.Min(item.End(minor), End) - minorStart;
                int first = item.Start[major]!.Value - majorStart;
                int last = Math.Min(item.End(major), End) - majorStart;
                if (from >= to)
                    return;
                for (int line = first; line < last; line++)
                {
                    while (_lines.Count <= line)
                        _lines.Add([]);
                    ulong[] words = _lines[line];
                    int length = (to + 63) >> 6;
                    if (words.Length < length)
                    {
                        Array.Resize(ref words, Math.Max(length, words.Length * 2));
                        _lines[line] = words;
                    }
                    context.Step(length - (from >> 6));
                    for (int cell = from; cell < to; cell = (cell | 63) + 1)
                        words[cell >> 6] |= Mask(cell, to);
                }
            }

            // The first minor position from `from` on where the item fits at a major line; one it does not fit at when
            // there is none before `end`.
            internal int FindMinor(Item item, int majorLine, int from, int end)
            {
                int span = item.Span[minor];
                int lines = item.Span[1 - minor];
                int clear = 0;
                for (int line = 0; clear < lines && from + span <= end && from < End; line = (line + 1) % lines)
                {
                    int past = Past(majorLine + line, from, from + span);
                    clear = past == from ? clear + 1 : 0;
                    from = past;
                }
                return Math.Min(from, End);
            }

            // The first major line from `from` on where the item fits at a minor position.
            internal int FindMajor(Item item, int from, int minorLine)
            {
                int minorEnd = minorLine + item.Span[minor];
                int lines = item.Span[1 - minor];
                for (int line = from; line < from + lines && line - majorStart < _lines.Count; line++)
                    if (Past(line, minorLine, minorEnd) != minorLine)
                        from = line + 1;
                return Math.Min(from, End);
            }

            // `from` when the cells from it up to `to` are free, else the first free cell past the last one taken among them.
            private int Past(int majorLine, int from, int to)
            {
                int line = majorLine - majorStart;
                if (line >= _lines.Count)
                    return from;
                ulong[] words = _lines[line];
                int start = from - minorStart;
                int end = Math.Min(to - minorStart, words.Length << 6);
                context.Step(1 + Math.Max(0, end - start) / 64);
                for (int cell = end; cell > start; cell = (cell - 1) & ~63)
                {
                    int word = (cell - 1) >> 6;
                    ulong taken = words[word] & Mask(Math.Max(start, word << 6), cell);
                    if (taken != 0)
                        return NextFree(words, (word << 6) + 64 - BitOperations.LeadingZeroCount(taken)) + minorStart;
                }
                return from;
            }

            private int NextFree(ulong[] words, int cell)
            {
                for (; cell >> 6 < words.Length; cell = (cell | 63) + 1)
                {
                    context.Step(1);
                    ulong free = ~words[cell >> 6] & (ulong.MaxValue << cell);
                    if (free != 0)
                        return (cell & ~63) + BitOperations.TrailingZeroCount(free);
                }
                return cell;
            }

            // The bits of cell's word from the cell on, up to `to` when it is in that word.
            private static ulong Mask(int cell, int to)
            {
                ulong mask = ulong.MaxValue << cell;
                return to - (cell & ~63) < 64 ? mask & ~(ulong.MaxValue << to) : mask;
            }
        }

        // Resolves an item's start and end lines on one axis (§8.3): a definite start and span, or an auto start.
        private void ResolveLines(
            Item item,
            int index,
            bool anonymous,
            ComputedStyle style,
            CssProperty startProperty,
            CssProperty endProperty
        )
        {
            LineValue start = anonymous ? default(LineValue) with { Auto = true } : LineValue.Of(style.Get(startProperty));
            LineValue end = anonymous ? default(LineValue) with { Auto = true } : LineValue.Of(style.Get(endProperty));
            if (start.IsSpan && end.IsSpan)
                end = end with { Auto = true, IsSpan = false };
            Axis axis = _axes[index];
            int? from = null;
            int? to = null;
            if (!start.Auto && !start.IsSpan)
                from = Definite(axis, start, "-start");
            if (!end.Auto && !end.IsSpan)
                to = Definite(axis, end, "-end");
            if (from is { } f && to is { } t)
            {
                if (t == f)
                    t = f + 1;
                (f, t) = (Math.Min(f, t), Math.Max(f, t));
                Set(item, index, f, t - f);
            }
            else if (from is { } s)
                Set(item, index, s, end.IsSpan ? SpanFrom(axis, s, end, forward: true) - s : 1);
            else if (to is { } e)
            {
                int first = start.IsSpan ? SpanFrom(axis, e, start, forward: false) : e - 1;
                Set(item, index, first, e - first);
            }
            else
            {
                LineValue span = start.IsSpan ? start : end;
                // A named span with an auto position spans one track.
                item.Span[index] = span.IsSpan && span.Name is null ? Math.Max(1, span.Number) : 1;
            }
        }

        private static void Set(Item item, int index, int start, int span)
        {
            int limit = LayoutLimits.MaxGridTracks;
            start = Math.Clamp(start, -limit, limit - 1);
            item.Start[index] = start;
            item.Span[index] = Math.Clamp(span, 1, limit - start);
        }

        // A definite line: a name's <name>-start or <name>-end line, else its nth line; a number from either end.
        private static int Definite(Axis axis, LineValue value, string suffix)
        {
            if (value.Name is { } name)
            {
                if (value.Number == 1 && axis.Names.TryGetValue(name + suffix, out List<int>? edge) && edge.Count > 0)
                    return edge[0];
                return Nth(axis, name, value.Number);
            }
            return value.Number > 0 ? value.Number - 1 : axis.ExplicitCount + 1 + value.Number;
        }

        // The nth line with a name, counting from the end when negative; past the named lines, every implicit line
        // has the name.
        private static int Nth(Axis axis, string name, int n)
        {
            List<int> lines = axis.Names.GetValueOrDefault(name) ?? [];
            // No line is the zeroth, which a sheet cannot say.
            n = n == 0 ? 1 : n;
            if (n > 0)
                return n <= lines.Count ? lines[n - 1] : axis.ExplicitCount + (n - lines.Count);
            int back = -n;
            return back <= lines.Count ? lines[^back] : -(back - lines.Count);
        }

        // The line a span reaches from a definite line, forward for an end and backward for a start.
        private int SpanFrom(Axis axis, int line, LineValue span, bool forward)
        {
            int count = Math.Max(1, span.Number);
            if (span.Name is null)
                return forward ? line + count : line - count;
            List<int> lines = axis.Names.GetValueOrDefault(span.Name) ?? [];
            context.Step(lines.Count);
            int found = 0;
            if (forward)
            {
                foreach (int candidate in lines)
                    if (candidate > line && ++found == count)
                        return candidate;
                return Math.Max(axis.ExplicitCount, line) + (count - found);
            }
            for (int i = lines.Count - 1; i >= 0; i--)
                if (lines[i] < line && ++found == count)
                    return lines[i];
            return Math.Min(0, line) - (count - found);
        }

        // The final tracks: implicit ones before and after the explicit grid, items' starts made track indexes.
        private void BuildTracks(int index)
        {
            Axis axis = _axes[index];
            if (Outer(index) is { } outer)
            {
                BuildOuterTracks(axis, outer);
                return;
            }
            int start = 0;
            int end = axis.ExplicitCount;
            foreach (Item item in _items)
            {
                start = Math.Min(start, item.Start[index]!.Value);
                end = Math.Max(end, item.End(index));
            }
            context.Budget.TakeLines((long)BytesPerTrack * Math.Min(end - start, 2 * LayoutLimits.MaxGridTracks));
            context.Step(end - start);
            int most = context.Budget.AreLinesCut ? TracksPastBudget : 2 * LayoutLimits.MaxGridTracks;
            end = Math.Min(end, start + most);
            axis.Offset = -start;
            axis.Tracks.Clear();
            for (int line = start; line < end; line++)
                axis.Tracks.Add(new Track { Size = axis.SizeOf(line) });
            // Auto-placement can run past the limit the tracks stop at: such an item is held on the last track.
            foreach (Item item in _items)
            {
                int first = Math.Min(item.Start[index]!.Value, end - 1);
                item.Start[index] = first + axis.Offset;
                item.Span[index] = Math.Min(item.Span[index], end - first);
            }
            if (axis.AutoFitStart < 0)
                return;
            // repeat(auto-fit) tracks with no item collapse: no size, and their gaps go too.
            for (int line = axis.AutoFitStart; line < Math.Min(axis.AutoFitEnd, end); line++)
                axis.Tracks[line + axis.Offset].Collapsed = true;
            foreach (Item item in _items)
                for (int t = item.Start[index]!.Value; t < item.End(index); t++)
                    axis.Tracks[t].Collapsed = false;
        }

        // The column contributions of every item, from its min-content and max-content widths.
        private void ColumnContributions()
        {
            foreach (Item item in _items)
            {
                if (item.IsSubgrid[Columns])
                    continue;
                GiveHeight(item, 0, item.RowsHeight);
                if (item.Box.Crossing is { IsOrthogonal: true } crossing)
                    crossing.AreaHeight = item.RowsHeight ?? FixedHeight(item);
                BlockLayout.Intrinsic(item.Box, context);
                ContributeColumns(item);
            }
            GatherSizing(Columns);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ContributeColumns(Item item)
        {
            LayoutBox child = item.Box;
            (item.MinContent[Columns], item.MaxContent[Columns]) = child.Intrinsic;
            if (child.IsAnonymous)
                return;
            float bp = TableLayout.BorderOf(child).Horizontal + TableLayout.PaddingOf(child, null).Horizontal;
            item.Edges[Columns] = bp + (child.Style.Margin(1, null) ?? 0) + (child.Style.Margin(3, null) ?? 0);
            item.OwnMinimum[Columns] = OwnMinimum(child, BoxStyles.MinWidth, bp);
        }

        // How high the rows of an item are where all have a fixed size, before any is sized.
        private float? FixedHeight(Item item)
        {
            Axis rows = _axes[Rows];
            // Those of the grid around a subgrid, which have no height while they are asked what they have to hold.
            if (_outerRows is not null)
                return AreaSize(rows, item, Rows) is > 0 and var known ? known : null;
            context.Step(item.Span[Rows]);
            float height = GapsIn(rows, item.Start[Rows]!.Value, item.End(Rows));
            for (int t = item.Start[Rows]!.Value; t < item.End(Rows); t++)
            {
                TrackSize size = rows.Tracks[t].Size;
                (Sizing kind, float least) = Function(size.Min, definiteHeight);
                (Sizing limit, float most) = Function(size.Max, definiteHeight);
                if (kind != Sizing.Fixed || limit != Sizing.Fixed)
                    return null;
                height += Math.Max(least, most);
            }
            return height;
        }

        // The height an item has in an area `areaHeight` high, for the widths that are asked of it.
        private void GiveHeight(Item item, float areaWidth, float? areaHeight)
        {
            if (item.Box.HoldsFollowingWidth)
                StyledHeights.Give(
                    item.Box,
                    areaHeight,
                    areaHeight is { } height ? StretchedHeight(item, areaWidth, height, forWidth: true) : null,
                    context
                );
        }

        private static float OwnMinimum(LayoutBox child, CssProperty property, float bp) =>
            Math.Max(0, ContentSize(child.Style.LengthOrNull(property, null), child.Style.IsBorderBox(), bp) ?? 0);

        // §6.6: the minimum contribution. A set size's is its min-content contribution, and so is an automatic minimum's where the
        // item spans an auto minimum (and no flexible track when it spans more than one), held to the largest size of its tracks
        // where that is fixed; a min-width's or min-height's is its own size, and any other is empty.
        private float Minimum(Axis axis, Item item, int index)
        {
            LayoutBox child = item.Box;
            float content = item.MinContent[index];
            if (item.IsHollow)
                return content;
            if (!child.IsAnonymous)
            {
                ComputedStyle style = child.Style;
                CssProperty size = index == Columns ? BoxStyles.Width : BoxStyles.Height;
                CssProperty min = index == Columns ? BoxStyles.MinWidth : BoxStyles.MinHeight;
                if (
                    style.Get(size) is CssNumeric { HasPercent: false }
                    || style.Keyword(size) is "min-content" or "max-content"
                    || style.IsSizingKeyword(min)
                )
                    return content;
                if (style.Get(min) is CssNumeric)
                    return item.OwnMinimum[index] + item.Edges[index];
            }
            // Chrome holds no row open for an svg that is a share of it, as it does for an image.
            if (
                !ContentBased(axis, item, index)
                || index == Rows
                    && child.Replaced == ReplacedKind.Svg
                    && (child.Style.HasPercent(BoxStyles.Height) || child.Style.HasPercent(BoxStyles.MaxHeight))
            )
                return item.Edges[index];
            float most = 0;
            for (int t = item.Start[index]!.Value; t < item.End(index); t++)
            {
                if (axis.Tracks[t].MaxKind != Sizing.Fixed)
                    return content;
                most += axis.Tracks[t].Limit;
            }
            most += GapsIn(axis, item.Start[index]!.Value, item.End(index));
            return Math.Min(content, Math.Max(most, item.Edges[index] + (index == Rows ? item.BaselineShift ?? 0 : 0)));
        }

        private bool ContentBased(Axis axis, Item item, int index)
        {
            context.Step(item.Span[index]);
            if (item.Box.IsScrollContainer || ReplacedLayout.Scrolls(item.Box.Replaced))
                return false;
            bool auto = false;
            bool flex = false;
            for (int t = item.Start[index]!.Value; t < item.End(index); t++)
            {
                auto |= axis.Tracks[t].MinKind == Sizing.Auto;
                flex |= axis.Tracks[t].IsFlex;
            }
            return auto && (item.Span[index] == 1 || !flex);
        }

        // Lays an item out at its area's width to find its row contributions: its margin-box height.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Measure(Item item)
        {
            if (item.IsSubgrid[Rows])
                return;
            if (ItemLayout.Run(item.Box, MeasuredSizes(item), context, measure: true, canSkip: true))
                item.LaidOut = true;
            Contribute(item);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private ItemLayout.Sizes MeasuredSizes(Item item)
        {
            float area = AreaSize(_axes[Columns], item, Columns);
            item.LaidOutWidth = InlineSize(item, area, null);
            item.LaidOutColumns = GivenTo(item, Columns, area);
            return new(area, null, item.LaidOutWidth) { Columns = item.LaidOutColumns };
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Contribute(Item item)
        {
            LayoutBox child = item.Box;
            item.MinContent[Rows] = item.MaxContent[Rows] = child.Height + child.Margin.Vertical;
            if (child.IsAnonymous)
                return;
            float bp = child.Border.Vertical + child.Padding.Vertical;
            item.Edges[Rows] = bp + child.Margin.Vertical;
            float least = OwnMinimum(child, BoxStyles.MinHeight, bp - child.LegendSpace);
            item.OwnMinimum[Rows] = Math.Max(0, least - child.LegendSpace);
        }

        // Row baseline alignment: the items of a row whose align-self is a baseline share the row's largest ascent
        // (each one's first baseline, or its border-box bottom without one), and their row contributions take the
        // shift. `last baseline` aligns first baselines too (noted in the plan's Log).
        private void AlignBaselines()
        {
            Dictionary<int, float>? ascents = null;
            foreach (Item item in _items)
            {
                if (!IsBaseline(item))
                    continue;
                ascents ??= [];
                int row = item.Start[Rows]!.Value;
                float ascent = Ascent(item.Box);
                ascents[row] = ascents.TryGetValue(row, out float largest) ? Math.Max(largest, ascent) : ascent;
            }
            if (ascents is null)
                return;
            foreach (Item item in _items)
            {
                if (!IsBaseline(item))
                    continue;
                float shift = ascents[item.Start[Rows]!.Value] - Ascent(item.Box);
                item.BaselineShift = shift;
                item.MinContent[Rows] += shift;
                item.MaxContent[Rows] += shift;
            }
        }

        // An auto margin aligns its item itself, and an item without a baseline whose height is a share of rows that its content
        // sizes has none to align.
        private bool IsBaseline(Item item)
        {
            LayoutBox child = item.Box;
            if (
                item.IsSubgrid[Rows]
                || SelfAlignment(child, inline: false) is not ("baseline" or "first baseline" or "last baseline")
            )
                return false;
            if (child.IsAnonymous)
                return true;
            ComputedStyle style = child.Style;
            return style.Margin(0, 0) is not null
                && style.Margin(2, 0) is not null
                && !(style.HasPercentHeight() && !HasFixedRows(item) && BlockLayout.FirstBaseline(child, context) is null);
        }

        private bool HasFixedRows(Item item)
        {
            context.Step(item.Span[Rows]);
            for (int t = item.Start[Rows]!.Value; t < item.End(Rows); t++)
            {
                TrackSize size = _axes[Rows].Tracks[t].Size;
                if (
                    Function(size.Min, definiteHeight).Kind != Sizing.Fixed
                    || Function(size.Max, definiteHeight).Kind != Sizing.Fixed
                )
                    return false;
            }
            return true;
        }

        private float Ascent(LayoutBox child) => child.Margin.Top + (BlockLayout.FirstBaseline(child, context) ?? child.Height);

        // The size of an item's grid area: its tracks, the gaps and the space content alignment put between them.
        private static float AreaSize(Axis axis, Item item, int index)
        {
            Track first = axis.Tracks[item.Start[index]!.Value];
            Track last = axis.Tracks[item.End(index) - 1];
            return Math.Max(0, last.Position + last.Used - first.Position);
        }

        // An item's content width in an area `area` wide: its specified width, the area less its margins when it
        // stretches, a replaced item's natural width, else fit-content.
        private float InlineSize(Item item, float area, float? areaHeight)
        {
            LayoutBox child = item.Box;
            if (item.IsSubgrid[Columns])
                return Within(child, Columns, area, area);
            GiveHeight(item, area, areaHeight);
            if (child.IsAnonymous)
            {
                if (SelfAlignment(child, inline: true) is "normal" or "stretch")
                    return area;
                (float narrow, float wide) = BlockLayout.ContentIntrinsic(child, context);
                return Math.Min(Math.Max(narrow, area), wide);
            }
            ComputedStyle style = child.Style;
            BoxEdges border = TableLayout.BorderOf(child);
            BoxEdges padding = TableLayout.PaddingOf(child, area);
            float bp = border.Horizontal + padding.Horizontal;
            bool borderBox = style.IsBorderBox();
            float? left = style.Margin(3, area);
            float? right = style.Margin(1, area);
            float available = area - (left ?? 0) - (right ?? 0) - bp;
            float? Specified(CssProperty property) =>
                BlockLayout.ContentWidth(child, property, area, available, bp, borderBox, context);
            float min = Math.Max(0, Specified(BoxStyles.MinWidth) ?? 0);
            float max = Specified(BoxStyles.MaxWidth) ?? float.PositiveInfinity;
            bool keyword = style.IsSizingKeyword(BoxStyles.Width);
            if (!keyword && Specified(BoxStyles.Width) is { } given)
                return Math.Max(min, Math.Min(given, max));
            if (child.Replaced == ReplacedKind.None && style.Ratio() is not null)
            {
                float bpHeight = border.Vertical + padding.Vertical;
                if (
                    (keyword || SelfAlignment(child, inline: true) != "stretch")
                    && BlockSize(item, area, areaHeight, forWidth: keyword) is { } height
                    && BlockLayout.RatioWidth(child, height, areaHeight, bp, bpHeight, context, area) is { } ratioWidth
                )
                    return Math.Max(min, Math.Min(ratioWidth, max));
                if (keyword || SelfAlignment(child, inline: true) != "stretch")
                {
                    (float narrowest, float widest) = BlockLayout.RatioLimits(child, areaHeight, bp, bpHeight);
                    min = Math.Max(min, Math.Min(narrowest, max));
                    max = Math.Min(max, widest);
                }
            }
            if (Specified(BoxStyles.Width) is { } contentWidth)
                return Math.Max(min, Math.Min(contentWidth, max));
            bool stretch = StretchesInline(child, area);
            if (child.Replaced != ReplacedKind.None && !stretch)
            {
                float? stretched = areaHeight is { } height ? StretchedHeight(item, area, height) : null;
                return BlockLayout.ReplacedSize(child, area, areaHeight, available, context, height: stretched).Width;
            }
            if (stretch)
                return Math.Max(min, Math.Min(Math.Max(0, available), max));
            (float least, float most) = BlockLayout.OwnIntrinsic(child, context);
            return Math.Max(min, Math.Min(Math.Min(Math.Max(least, available), most), max));
        }

        private bool StretchesInline(LayoutBox child, float area) =>
            child.Style.Margin(3, area) is not null
            && child.Style.Margin(1, area) is not null
            && (
                SelfAlignment(child, inline: true) == "stretch"
                || (SelfAlignment(child, inline: true) == "normal" && ReplacedLayout.StretchesAsBox(child.Replaced))
            );

        // The content height an item's ratio makes its width from: its own when definite, or the stretched one.
        private float? BlockSize(Item item, float areaWidth, float? areaHeight, bool forWidth)
        {
            ComputedStyle style = item.Box.Style;
            if (style.LengthOrNull(BoxStyles.Height, areaHeight) is null)
                return areaHeight is { } height ? StretchedHeight(item, areaWidth, height, forWidth) : null;
            BoxEdges border = TableLayout.BorderOf(item.Box);
            BoxEdges padding = TableLayout.PaddingOf(item.Box, areaWidth);
            return ContentSize(
                style.LengthOrNull(BoxStyles.Height, areaHeight),
                style.IsBorderBox(),
                border.Vertical + padding.Vertical
            );
        }

        // justify-self or align-self, auto (an anonymous item's always) taken from the container's justify-items or
        // align-items, legacy dropped.
        private string SelfAlignment(LayoutBox child, bool inline)
        {
            string value = child.IsAnonymous ? "auto" : child.Style.Keyword(inline ? BoxStyles.JustifySelf : BoxStyles.AlignSelf);
            if (value is "auto" or "")
                value = _style.Keyword(inline ? BoxStyles.JustifyItems : BoxStyles.AlignItems);
            if (value.StartsWith("legacy", StringComparison.Ordinal))
                value = value.Length > 7 ? value[7..] : "normal";
            return value;
        }

        // §12: initializes the tracks, sizes them to their items' contributions, grows them into free space, expands
        // flexible tracks and stretches auto tracks.
        private void SizeTracks(Axis axis, int index, float? available, Mode mode)
        {
            List<Track> tracks = axis.Tracks;
            context.Step(4 * tracks.Count);
            foreach (Track track in tracks)
                Initialize(track, available);
            foreach (Item item in Sizers(index))
                item.Minimum[index] = Minimum(axis, item, index);
            ResolveIntrinsic(axis, index);
            Maximize(axis, available, mode);
            ExpandFlexible(axis, index, available, mode);
            // An indefinite height is a min-height at least, which auto rows stretch into.
            if (mode is Mode.Definite or Mode.Indefinite)
                StretchAuto(axis, available ?? minHeight, index == Columns ? BoxStyles.JustifyContent : BoxStyles.AlignContent);
        }

        private void Initialize(Track track, float? basis)
        {
            (track.MinKind, track.MinValue) = Function(track.Size.Min, basis);
            (track.MaxKind, track.MaxValue) = Function(track.Size.Max, basis);
            track.FlexFactor = track.Size.Max.Flex;
            if (track.MaxKind == Sizing.FitContent)
                track.MaxValue =
                    track.Size.Max.Length is { } limit && (basis is not null || !limit.HasPercent)
                        ? Resolve(limit, basis ?? 0)
                        : float.PositiveInfinity;
            track.Base = track.MinKind == Sizing.Fixed ? track.MinValue : 0;
            track.Limit = track.MaxKind == Sizing.Fixed ? track.MaxValue : float.PositiveInfinity;
            if (track.Limit < track.Base)
                track.Limit = track.Base;
            if (track.Collapsed)
                track.Base = track.Limit = 0;
        }

        // A fixed function's value; a percentage without a basis behaves as auto.
        private (Sizing Kind, float Value) Function(TrackFunction function, float? basis)
        {
            if (function.Kind != Sizing.Fixed)
                return (function.Kind, 0);
            if (function.Length!.HasPercent && basis is null)
                return (Sizing.Auto, 0);
            return (Sizing.Fixed, Resolve(function.Length, basis ?? 0));
        }

        private static float GapsIn(Axis axis, int start, int end)
        {
            int open = 0;
            for (int t = start; t < end; t++)
                open += axis.Tracks[t].Collapsed ? 0 : 1;
            return axis.Gap * Math.Max(0, open - 1);
        }

        private bool SpansFlex(Axis axis, Item item, int index)
        {
            context.Step(item.Span[index]);
            for (int t = item.Start[index]!.Value; t < item.End(index); t++)
                if (axis.Tracks[t].IsFlex)
                    return true;
            return false;
        }

        // §12.5: items spanning one track, then larger spans in order, then items crossing flexible tracks.
        private void ResolveIntrinsic(Axis axis, int index)
        {
            List<Track> tracks = axis.Tracks;
            List<Item> spanning = [];
            List<Item> crossing = [];
            foreach (Item item in Sizers(index))
            {
                if (item.Span[index] != 1)
                {
                    (SpansFlex(axis, item, index) ? crossing : spanning).Add(item);
                    continue;
                }
                Track track = tracks[item.Start[index]!.Value];
                if (track.IsFlex)
                    crossing.Add(item);
                if (track.IsFlex || track.Collapsed)
                    continue;
                float minContent = item.MinContent[index];
                float maxContent = item.MaxContent[index];
                track.Base = track.MinKind switch
                {
                    Sizing.MinContent => Math.Max(track.Base, minContent),
                    Sizing.MaxContent => Math.Max(track.Base, maxContent),
                    Sizing.Auto => Math.Max(track.Base, item.Minimum[index]),
                    _ => track.Base,
                };
                track.Limit = track.MaxKind switch
                {
                    Sizing.MinContent => Grow(track.Limit, minContent),
                    Sizing.MaxContent or Sizing.Auto => Grow(track.Limit, maxContent),
                    Sizing.FitContent => Grow(track.Limit, Math.Min(maxContent, track.MaxValue)),
                    _ => track.Limit,
                };
            }
            RaiseLimits(tracks);
            if (spanning.Count > 0)
            {
                foreach (IGrouping<int, Item> spans in spanning.GroupBy(item => item.Span[index]).OrderBy(spans => spans.Key))
                {
                    List<Item> group = [.. spans];
                    DistributeBases(
                        axis,
                        index,
                        group,
                        item => item.Minimum[index],
                        t => t.IntrinsicMin,
                        t => t.IntrinsicMax,
                        false
                    );
                    DistributeBases(
                        axis,
                        index,
                        group,
                        item => item.MinContent[index],
                        t => t.ContentMin,
                        t => t.IntrinsicMax,
                        false
                    );
                    DistributeBases(
                        axis,
                        index,
                        group,
                        item => item.MaxContent[index],
                        t => t.MinKind == Sizing.MaxContent,
                        t => t.MaxContentMax,
                        false
                    );
                    RaiseLimits(tracks);
                    DistributeLimits(axis, index, group, item => item.MinContent[index], t => t.IntrinsicMax);
                    DistributeLimits(axis, index, group, item => item.MaxContent[index], t => t.MaxContentMax);
                }
            }
            if (crossing.Count > 0)
            {
                void Distribute(Func<Item, float> contribution, Func<Track, bool> affects) =>
                    DistributeBases(axis, index, crossing, contribution, t => t.IsFlex && affects(t), _ => false, true);
                Distribute(item => item.Minimum[index], t => t.IntrinsicMin);
                Distribute(item => item.MinContent[index], t => t.ContentMin);
                Distribute(item => item.MaxContent[index], t => t.MinKind == Sizing.MaxContent);
            }
            foreach (Track track in tracks)
                if (float.IsPositiveInfinity(track.Limit))
                    track.Limit = track.Base;
        }

        private static float Grow(float limit, float value) => float.IsPositiveInfinity(limit) ? value : Math.Max(limit, value);

        private static void RaiseLimits(List<Track> tracks)
        {
            foreach (Track track in tracks)
                if (track.Limit < track.Base)
                    track.Limit = track.Base;
        }

        // §12.5.1 for base sizes: each item's space past its tracks' sizes goes to the affected tracks equally up to
        // their growth limits, then past them to the tracks `beyond` picks (all affected ones when none); each track
        // takes the largest increase an item of the group asks of it.
        private void DistributeBases(
            Axis axis,
            int index,
            List<Item> group,
            Func<Item, float> contribution,
            Func<Track, bool> affects,
            Func<Track, bool> beyond,
            bool byFlex
        )
        {
            List<Track> tracks = axis.Tracks;
            context.Step(tracks.Count);
            foreach (Track track in tracks)
                track.Planned = 0;
            List<Track> affected = [];
            float[] increase = [];
            foreach (Item item in group)
            {
                int start = item.Start[index]!.Value;
                int end = item.End(index);
                context.Step(4 * (end - start));
                affected.Clear();
                float space = contribution(item) - GapsIn(axis, start, end);
                for (int t = start; t < end; t++)
                {
                    Track track = tracks[t];
                    space -= track.Used;
                    if (affects(track) && !track.Collapsed)
                        affected.Add(track);
                }
                if (affected.Count == 0 || !(space > 0))
                    continue;
                if (increase.Length < affected.Count)
                    increase = new float[affected.Count];
                Array.Clear(increase, 0, affected.Count);
                if (byFlex)
                    ShareByFlex(affected, increase, space);
                else
                {
                    space = Fill(affected, increase, space, t => t.Limit - t.Base);
                    if (space > 0)
                    {
                        bool any = affected.Exists(t => beyond(t));
                        Fill(affected, increase, space, t => !any || beyond(t) ? float.PositiveInfinity : 0);
                    }
                }
                for (int i = 0; i < affected.Count; i++)
                    affected[i].Planned = Math.Max(affected[i].Planned, increase[i]);
            }
            foreach (Track track in tracks)
                track.Base += track.Planned;
        }

        // §12.5.1 for growth limits: an infinite limit counts as the base size, and becomes finite once an item crosses its
        // track. Tracks whose limit is infinite, or was before this step, take the space first; a fit-content() track none past
        // its own limit.
        private void DistributeLimits(
            Axis axis,
            int index,
            List<Item> group,
            Func<Item, float> contribution,
            Func<Track, bool> affects
        )
        {
            List<Track> tracks = axis.Tracks;
            context.Step(tracks.Count);
            foreach (Track track in tracks)
                track.Planned = -1;
            List<Track> affected = [];
            float[] increase = [];
            foreach (Item item in group)
            {
                int start = item.Start[index]!.Value;
                int end = item.End(index);
                context.Step(4 * (end - start));
                affected.Clear();
                float space = contribution(item) - GapsIn(axis, start, end);
                for (int t = start; t < end; t++)
                {
                    Track track = tracks[t];
                    space -= track.Collapsed ? 0 : Current(track);
                    if (!affects(track) || track.Collapsed)
                        continue;
                    affected.Add(track);
                    track.Planned = Math.Max(track.Planned, 0);
                }
                if (affected.Count == 0 || !(space > 0))
                    continue;
                if (increase.Length < affected.Count)
                    increase = new float[affected.Count];
                Array.Clear(increase, 0, affected.Count);
                space = Fill(affected, increase, space, t => t.GrowsOn || float.IsPositiveInfinity(t.Limit) ? Room(t) : 0);
                Fill(affected, increase, space, Room);
                for (int i = 0; i < affected.Count; i++)
                    affected[i].Planned = Math.Max(affected[i].Planned, increase[i]);
            }
            foreach (Track track in tracks)
            {
                bool grows = track.Planned >= 0;
                track.GrowsOn = grows && float.IsPositiveInfinity(track.Limit);
                if (grows)
                    track.Limit = Current(track) + track.Planned;
            }

            static float Room(Track track) =>
                track.MaxKind == Sizing.FitContent ? Math.Max(0, track.MaxValue - Current(track)) : float.PositiveInfinity;
        }

        private static float Current(Track track) => float.IsPositiveInfinity(track.Limit) ? track.Base : track.Limit;

        // Shares `space` equally between the tracks, each up to its room past what it already takes; returns what
        // is left. As in Chrome each track takes its share of what the tracks before it left, in whole layout units. The rooms
        // are sorted once, so the cost is n log n in the tracks an item spans.
        private float Fill(List<Track> tracks, float[] increase, float space, Func<Track, float> room)
        {
            var open = new List<(float Left, int Index)>(tracks.Count);
            for (int i = 0; i < tracks.Count; i++)
            {
                float left = room(tracks[i]) - increase[i];
                if (left > 0.0001f)
                    open.Add((left, i));
            }
            open.Sort();
            long rest = Math.Max(0, _units.Count(space));
            for (int k = 0; k < open.Count; k++)
            {
                (float left, int index) = open[k];
                long share = Math.Min(rest / (open.Count - k), _units.Count(left));
                increase[index] += _units.Pixels(share);
                rest -= share;
            }
            return _units.Pixels(rest);
        }

        private void ShareByFlex(List<Track> tracks, float[] increase, float space)
        {
            float factors = 0;
            foreach (Track track in tracks)
                factors += track.FlexFactor;
            if (!(factors > 0 && float.IsFinite(factors)))
            {
                Fill(tracks, increase, space, _ => float.PositiveInfinity);
                return;
            }
            long rest = _units.Count(space);
            for (int i = 0; i < tracks.Count; i++)
            {
                float factor = tracks[i].FlexFactor;
                long share = factor < factors ? (long)(rest * factor / factors) : rest;
                increase[i] = _units.Pixels(share);
                rest -= share;
                factors -= factor;
            }
        }

        // §12.6: positive free space grows the base sizes equally up to the growth limits; with indefinite space or
        // under a max-content constraint every track takes its growth limit.
        private void Maximize(Axis axis, float? available, Mode mode)
        {
            List<Track> tracks = axis.Tracks;
            if (mode == Mode.MinContent)
                return;
            if (mode is Mode.Indefinite or Mode.MaxContent)
            {
                foreach (Track track in tracks)
                    if (!track.Collapsed)
                        track.Base = Math.Max(track.Base, track.Limit);
                return;
            }
            float free = available!.Value - Total(axis);
            if (!(free > 0))
                return;
            List<Track> open = [.. tracks.Where(t => !t.Collapsed)];
            float[] increase = new float[open.Count];
            Fill(open, increase, free, t => t.Limit - t.Base);
            for (int i = 0; i < open.Count; i++)
                open[i].Base += increase[i];
        }

        // §12.7: the flex fraction from the free space, or from the tracks' and items' sizes when it is indefinite.
        private void ExpandFlexible(Axis axis, int index, float? available, Mode mode)
        {
            List<Track> tracks = axis.Tracks;
            if (!tracks.Exists(t => t.IsFlex && !t.Collapsed) || mode == Mode.MinContent)
                return;
            float fraction;
            if (mode == Mode.Definite)
                fraction = FindFraction(axis, 0, tracks.Count, available!.Value);
            else
            {
                fraction = 0;
                foreach (Track track in tracks)
                    if (track.IsFlex && !track.Collapsed)
                        fraction = Math.Max(fraction, track.FlexFactor > 1 ? track.Base / track.FlexFactor : track.Base);
                foreach (Item item in Sizers(index))
                    if (SpansFlex(axis, item, index))
                        fraction = Math.Max(
                            fraction,
                            FindFraction(axis, item.Start[index]!.Value, item.End(index), item.MaxContent[index])
                        );
            }
            if (!float.IsFinite(fraction))
                return;
            // A track is cut to whole layout units, and what it loses goes to the next one, in the precision Chrome has.
            fraction *= _units.PerPixel;
            float rest = 0;
            foreach (Track track in tracks)
            {
                if (!track.IsFlex || track.Collapsed)
                    continue;
                float share = fraction * track.FlexFactor + rest;
                float whole = MathF.Truncate(share);
                if (_units.Pixels((long)whole) is var size && size >= track.Base)
                {
                    track.Base = size;
                    rest = share - whole;
                }
            }
        }

        // §12.7.1: the size of one fr filling `space` over tracks start to end; a flexible track whose base size is
        // larger than its share becomes inflexible, and the fraction is found again. The share only falls as tracks
        // leave, so they leave in order of base size per flex factor, largest first.
        private static float FindFraction(Axis axis, int start, int end, float space)
        {
            List<Track> tracks = axis.Tracks;
            float leftover = space - GapsIn(axis, start, end);
            float factors = 0;
            var flexible = new List<(float Ratio, Track Track)>();
            for (int t = start; t < end; t++)
            {
                Track track = tracks[t];
                if (track.Collapsed)
                    continue;
                if (!track.IsFlex)
                {
                    leftover -= track.Base;
                    continue;
                }
                factors += track.FlexFactor;
                float ratio =
                    track.FlexFactor > 0 ? track.Base / track.FlexFactor
                    : track.Base > 0 ? float.PositiveInfinity
                    : float.NegativeInfinity;
                flexible.Add((ratio, track));
            }
            flexible.Sort((a, b) => b.Ratio.CompareTo(a.Ratio));
            float fraction = leftover / Math.Max(1, factors);
            foreach ((float ratio, Track track) in flexible)
            {
                if (!(ratio > fraction))
                    break;
                leftover -= track.Base;
                factors -= track.FlexFactor;
                fraction = leftover / Math.Max(1, factors);
            }
            return fraction;
        }

        // §12.8: with normal or stretch content alignment, definite free space goes equally to the auto tracks.
        private void StretchAuto(Axis axis, float available, CssProperty alignment)
        {
            (string value, _) = Split(_style.Keyword(alignment));
            if (value is not ("normal" or "stretch"))
                return;
            List<Track> auto = [.. axis.Tracks.Where(t => t.MaxKind == Sizing.Auto && !t.Collapsed)];
            float free = available - Total(axis);
            if (auto.Count == 0 || !(free > 0))
                return;
            float[] increase = new float[auto.Count];
            Fill(auto, increase, free, _ => float.PositiveInfinity);
            for (int i = 0; i < auto.Count; i++)
                auto[i].Base += increase[i];
        }

        private static (string Value, bool Safe) Split(string keyword) =>
            keyword.StartsWith("safe ", StringComparison.Ordinal) ? (keyword[5..], true)
            : keyword.StartsWith("unsafe ", StringComparison.Ordinal) ? (keyword[7..], false)
            : (keyword, false);

        // Content alignment (Box Alignment 3 §5): where the tracks start and the space put between them. Tracks that do not fit
        // start at the start where the space around them would centre them.
        private void AlignTracks(Axis axis, float available, string alignment)
        {
            List<Track> tracks = axis.Tracks;
            int open = 0;
            foreach (Track track in tracks)
                open += track.Collapsed ? 0 : 1;
            float free = available - Total(axis);
            (string value, bool safe) = Split(alignment);
            if (safe && free < 0)
                value = "start";
            float between = value switch
            {
                "space-between" when free > 0 && open > 1 => _units.Part(free, open - 1),
                "space-around" when free > 0 && open > 0 => _units.Part(free, open),
                "space-evenly" when free > 0 => _units.Part(free, open + 1),
                _ => 0,
            };
            float offset = value switch
            {
                "end" or "flex-end" or "right" => free,
                "center" => _units.Part(free, 2),
                "space-around" => _units.Part(between, 2),
                "space-evenly" => between,
                _ => 0,
            };
            float position = offset;
            bool first = true;
            foreach (Track track in tracks)
            {
                if (track.Collapsed)
                {
                    track.Position = position;
                    continue;
                }
                if (!first)
                    position += axis.Gap + between;
                track.Position = position;
                position += track.Base;
                first = false;
            }
        }

        // Lays an item out in its area and aligns it there: stretched to the area unless its size or an auto margin
        // says otherwise, laid out again only when its size changed or its content depends on the area's height.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void FinalLayout(Item item)
        {
            LayoutBox child = item.Box;
            ItemLayout.Sizes sizes = FinalSizes(item);
            if (
                (IsLaidOutAt(item, in sizes) || !ItemLayout.Run(child, sizes, context, measure: false, canSkip: true))
                && sizes.ContentHeight is not null
            )
                child.DefiniteHeight = child.LessLegend(sizes.ContentHeight);
            Seat(item);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private ItemLayout.Sizes FinalSizes(Item item)
        {
            float areaWidth = AreaSize(_axes[Columns], item, Columns);
            float areaHeight = AreaSize(_axes[Rows], item, Rows);
            (SubgridTracks? ownColumns, SubgridTracks? ownRows) =
                item.IsSubgrid[Columns] || item.IsSubgrid[Rows]
                    ? (GivenTo(item, Columns, areaWidth), GivenTo(item, Rows, areaWidth))
                    : default;
            return new(
                areaWidth,
                areaHeight,
                InlineSize(item, areaWidth, areaHeight),
                StretchedHeight(item, areaWidth, areaHeight)
            )
            {
                Columns = ownColumns,
                Rows = ownRows,
            };
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool IsLaidOutAt(Item item, in ItemLayout.Sizes sizes)
        {
            LayoutBox child = item.Box;
            return item.LaidOut
                && sizes.Rows is null
                && Equals(sizes.Columns, item.LaidOutColumns)
                && item.LaidOutWidth == sizes.ContentWidth
                && (
                    child.LessLegend(sizes.ContentHeight) is not { } content
                    || child.Height == content + child.Border.Vertical + child.Padding.Vertical
                )
                && !DependsOnHeight(child)
                && (!child.HoldsFollowingWidth || IsDeep)
                && ItemLayout.IsAsMeasured(child, context);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Seat(Item item)
        {
            LayoutBox child = item.Box;
            Axis columns = _axes[Columns];
            Axis rows = _axes[Rows];
            float areaWidth = AreaSize(columns, item, Columns);
            float areaHeight = AreaSize(rows, item, Rows);
            ComputedStyle style = child.Style;
            bool anonymous = child.IsAnonymous;
            float? left = anonymous ? 0 : style.Margin(3, areaWidth);
            float? right = anonymous ? 0 : style.Margin(1, areaWidth);
            float? top = anonymous ? 0 : style.Margin(0, areaWidth);
            float? bottom = anonymous ? 0 : style.Margin(2, areaWidth);
            bool isRightToLeft = box.Flow.IsRightToLeft;
            (float x, float marginStart, float marginEnd) = Align(
                areaWidth,
                child.Width,
                isRightToLeft ? right : left,
                isRightToLeft ? left : right,
                Across(child)
            );
            (float y, float marginTop, float marginBottom) = Align(
                areaHeight,
                child.Height,
                top,
                bottom,
                SelfAlignment(child, inline: false)
            );
            if (item.BaselineShift is { } shift && top is not null && bottom is not null)
                y = shift + marginTop;
            child.ItemArea = (areaWidth, areaHeight);
            float column = columns.Tracks[item.Start[Columns]!.Value].Position;
            if (isRightToLeft)
            {
                child.Margin = new BoxEdges(marginTop, marginStart, marginBottom, marginEnd);
                child.X = box.ContentLeft + (width!.Value - (column + x) - child.Width);
            }
            else
            {
                child.Margin = new BoxEdges(marginTop, marginEnd, marginBottom, marginStart);
                child.X = box.ContentLeft + column + x;
            }
            child.Y = box.ContentTop + rows.Tracks[item.Start[Rows]!.Value].Position + y;
        }

        // The content height an item stretched in the block axis takes, or its width follows; null when it keeps its own.
        private float? StretchedHeight(Item item, float areaWidth, float areaHeight, bool forWidth = false)
        {
            LayoutBox child = item.Box;
            if (item.IsSubgrid[Rows])
                return Within(child, Rows, areaHeight, areaWidth);
            if (child.IsAnonymous)
                return SelfAlignment(child, inline: false) is "normal" or "stretch" ? Math.Max(0, areaHeight) : null;
            ComputedStyle style = child.Style;
            string align = SelfAlignment(child, inline: false);
            if (!(align == "stretch" || (align == "normal" && ReplacedLayout.StretchesAsBox(child.Replaced))))
                return null;
            if (style.LengthOrNull(BoxStyles.Height, areaHeight) is not null || style.IsSizingKeyword(BoxStyles.Height))
                return null;
            // Under normal a ratio gives the height once the width is set or stretched (Chrome).
            if (
                !forWidth
                && align == "normal"
                && style.Ratio() is not null
                && (!style.IsAuto(BoxStyles.Width) || StretchesInline(child, areaWidth))
            )
                return null;
            float? top = style.Margin(0, areaWidth);
            float? bottom = style.Margin(2, areaWidth);
            if (top is null || bottom is null)
                return null;
            BoxEdges border = TableLayout.BorderOf(child);
            BoxEdges padding = TableLayout.PaddingOf(child, areaWidth);
            float bp = border.Vertical + padding.Vertical;
            bool borderBox = style.IsBorderBox();
            float min = Math.Max(0, ContentSize(style.LengthOrNull(BoxStyles.MinHeight, areaHeight), borderBox, bp) ?? 0);
            float max = ContentSize(style.LengthOrNull(BoxStyles.MaxHeight, areaHeight), borderBox, bp) ?? float.PositiveInfinity;
            return Math.Max(min, Math.Min(Math.Max(0, areaHeight - top.Value - bottom.Value - bp), max));
        }

        // An item's offset in its area from its margin box's start, with auto margins resolved: auto margins take the
        // free space first, else self alignment places the margin box.
        private (float Offset, float Start, float End) Align(float area, float size, float? start, float? end, string alignment)
        {
            float free = area - size - (start ?? 0) - (end ?? 0);
            if (start is null || end is null)
            {
                float room = Math.Max(0, free);
                float first = start ?? (end is null ? _units.Part(room, 2) : room);
                float last = end ?? (start is null ? _units.Part(room, 2) : room);
                return (first, first, last);
            }
            (string value, bool safe) = Split(alignment);
            if (safe && free < 0)
                value = "start";
            float offset = Edge(value) switch
            {
                StaticEdge.End => free,
                StaticEdge.Center => _units.Part(free, 2),
                _ => 0,
            };
            return (offset + start.Value, start.Value, end.Value);
        }

        // An item's alignment along the lines, with every edge given as one of the grid's: left and right as they lie in it, and
        // the item's own start and end.
        private string Across(LayoutBox child)
        {
            string alignment = StaticEdges.ToLogical(SelfAlignment(child, inline: true), box.Flow);
            if (child.Flow == box.Flow)
                return alignment;
            if (alignment.EndsWith("self-start", StringComparison.Ordinal))
                return alignment[..^10] + "end";
            return alignment.EndsWith("self-end", StringComparison.Ordinal) ? alignment[..^8] + "start" : alignment;
        }

        private static StaticEdge Edge(string alignment) =>
            alignment switch
            {
                "end" or "self-end" or "flex-end" or "right" => StaticEdge.End,
                "center" => StaticEdge.Center,
                _ => StaticEdge.Start,
            };

        // An out-of-flow child without insets is aligned in the content box, or in the padding box when it is placed in this one.
        private void PlaceOutOfFlow(float height)
        {
            BoxEdges padding = box.Padding;
            var content = new LayoutRect(box.ContentLeft, box.ContentTop, width!.Value, height);
            var whole = new LayoutRect(
                box.Border.Left,
                box.Border.Top,
                content.Width + padding.Horizontal,
                height + padding.Vertical
            );
            foreach (LayoutBox child in box.Children)
            {
                if (!child.IsOutOfFlow)
                    continue;
                bool isContained = Positioning.Contains(box, child);
                LayoutRect area = isContained ? AreaOf(child, whole) : content;
                child.SetStaticPosition(
                    area,
                    OutOfFlowEdge(Across(child)),
                    OutOfFlowEdge(SelfAlignment(child, inline: false)),
                    box.Flow.IsRightToLeft
                );
                child.AreaInContainer = isContained && area != whole ? area.Offset(-whole.X, -whole.Y) : null;
            }
        }

        // §9: what an out-of-flow box is placed in, up to the padding edge where a line is auto or none of the grid's.
        private LayoutRect AreaOf(LayoutBox child, LayoutRect whole)
        {
            ComputedStyle style = child.Style;
            // The columns from right to left count from the right edge of the content box.
            bool isRightToLeft = box.Flow.IsRightToLeft;
            float contentRight = box.ContentLeft + width!.Value;
            (float left, float right) = EdgesOf(
                Columns,
                style.Get(BoxStyles.GridColumnStart),
                style.Get(BoxStyles.GridColumnEnd),
                isRightToLeft ? 0 : box.ContentLeft,
                isRightToLeft ? contentRight - whole.Right : whole.X,
                isRightToLeft ? contentRight - whole.X : whole.Right
            );
            if (isRightToLeft)
                (left, right) = (contentRight - right, contentRight - left);
            (float top, float bottom) = EdgesOf(
                Rows,
                style.Get(BoxStyles.GridRowStart),
                style.Get(BoxStyles.GridRowEnd),
                box.ContentTop,
                whole.Y,
                whole.Y + whole.Height
            );
            return new(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        }

        private (float Start, float End) EdgesOf(
            int index,
            CssValue startValue,
            CssValue endValue,
            float origin,
            float least,
            float most
        )
        {
            (LineValue start, LineValue end) = (LineValue.Of(startValue), LineValue.Of(endValue));
            Axis axis = _axes[index];
            int? from = start.Auto || start.IsSpan ? null : Definite(axis, start, "-start");
            int? to = end.Auto || end.IsSpan ? null : Definite(axis, end, "-end");
            if (from is { } f && to is { } t)
                (from, to) = (Math.Min(f, t), f == t ? f + 1 : Math.Max(f, t));
            else if (from is { } s && end.IsSpan)
                to = SpanFrom(axis, s, end, forward: true);
            else if (to is { } e && start.IsSpan)
                from = SpanFrom(axis, e, start, forward: false);
            List<Track> tracks = axis.Tracks;
            return (Edge(from, isEnd: false) ?? least, Edge(to, isEnd: true) ?? most);

            float? Edge(int? line, bool isEnd)
            {
                if (line is not { } given || (long)given + axis.Offset is var at && (at < 0 || at > tracks.Count))
                    return null;
                if (tracks.Count == 0)
                    return origin;
                bool isBehind = at == tracks.Count || isEnd && at > 0;
                Track track = tracks[(int)(isBehind ? at - 1 : at)];
                return origin + track.Position + (isBehind ? track.Used : 0);
            }
        }

        private static StaticEdge OutOfFlowEdge(string alignment) =>
            Split(alignment).Value is var value && value == "last baseline" ? StaticEdge.End : Edge(value);

        // Whether a definite area height changes the item's layout: its own height, min-height or max-height, or one of
        // its content's, is a percentage.
        private static bool DependsOnHeight(LayoutBox box) =>
            !box.IsAnonymous && box.Style.HasPercentHeight() || BlockLayout.HoldsPercentHeight(box);

        // The container's first baseline: that of the first item in grid order (row, then column) of the first row that holds
        // one, one aligned by its baseline before the others, synthesized from its border-box bottom when it has none.
        private void SetBaseline()
        {
            box.ContainerBaseline = null;
            Item? first = null;
            foreach (Item item in _items)
                if (
                    first is null
                    || item.Start[Rows] < first.Start[Rows]
                    || item.Start[Rows] == first.Start[Rows]
                        && (item.BaselineShift is null, item.Start[Columns]).CompareTo(
                            (first.BaselineShift is null, first.Start[Columns])
                        ) < 0
                )
                    first = item;
            if (first is null)
                return;
            LayoutBox child = first.Box;
            box.ContainerBaseline = child.Y + (BlockLayout.FirstBaseline(child, context) ?? child.Height);
        }
    }
}
