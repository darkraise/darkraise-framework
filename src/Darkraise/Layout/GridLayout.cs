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
internal static class GridLayout
{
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
    ) => new Grid(box, width, definiteHeight, minHeight, maxHeight, context).Run();

    // A grid container's min-content and max-content content widths: its columns sized under each constraint.
    internal static (float Min, float Max) Intrinsic(LayoutBox box, LayoutContext context) =>
        new Grid(box, null, null, 0, float.PositiveInfinity, context).IntrinsicWidths();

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
        internal float Position;

        internal bool IsFlex => MaxKind == Sizing.Flex;

        internal bool IntrinsicMin => MinKind is Sizing.Auto or Sizing.MinContent or Sizing.MaxContent;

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

        internal UsedTracks Used() => new([.. Tracks.Select(track => track.Used)], Offset, Repetitions);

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

        // Contributions per axis, as margin boxes: min-content, max-content and minimum.
        internal readonly float[] MinContent = new float[2];
        internal readonly float[] MaxContent = new float[2];
        internal readonly float[] Minimum = new float[2];

        // The content width the item was last laid out at, and whether that layout happened.
        internal float LaidOutWidth;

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

    private sealed class Grid(
        LayoutBox box,
        float? width,
        float? definiteHeight,
        float minHeight,
        float maxHeight,
        LayoutContext context
    )
    {
        private const int Columns = 0;
        private const int Rows = 1;
        private const int BytesPerTrack = 160;
        private const int BytesPerLineName = 160;

        // The tracks a grid gets on an axis once the pass keeps no more lines: the items past them are held on the last.
        private const int TracksPastBudget = 64;

        private readonly ComputedStyle _style = box.Style;
        private readonly Axis[] _axes = [new(), new()];
        private readonly List<Item> _items = [];
        private long _nameBytes;

        // Each step that lays items out is a method of its own, so a level of nested grids holds little on the stack
        // (D6: 256 levels in 512 KiB in Debug).
        internal float Run()
        {
            Prepare(width, definiteHeight ?? Indefinite(maxHeight, minHeight));
            Axis columns = _axes[Columns];
            columns.Gap = _style.Gap(BoxStyles.ColumnGap, width);
            _axes[Rows].Gap = _style.Gap(BoxStyles.RowGap, definiteHeight);
            ColumnContributions(Mode.Definite);
            SizeTracks(columns, Columns, width, Mode.Definite);
            AlignTracks(columns, width!.Value, _style.Keyword(BoxStyles.JustifyContent));
            for (int i = 0; i < _items.Count; i++)
                Measure(_items[i]);
            AlignBaselines();
            float content = SizeRows();
            for (int i = 0; i < _items.Count; i++)
                FinalLayout(_items[i]);
            SetBaseline();
            ReleaseTracks();
            KeepTracks();
            return content;
        }

        // Sizes the rows in the height given, or in an indefinite one and again in the clamped content height when
        // the min or max height changes it (§12.7's redo; Chrome stretches auto rows into it too).
        private float SizeRows()
        {
            Axis rows = _axes[Rows];
            Mode mode = definiteHeight is null ? Mode.Indefinite : Mode.Definite;
            SizeTracks(rows, Rows, definiteHeight, mode);
            float content = Total(rows);
            float inner = definiteHeight ?? Math.Max(minHeight, Math.Min(content, maxHeight));
            if (definiteHeight is null && inner != content)
            {
                SizeTracks(rows, Rows, inner, Mode.Definite);
                content = Total(rows);
            }
            AlignTracks(rows, inner, _style.Keyword(BoxStyles.AlignContent));
            return content;
        }

        internal (float Min, float Max) IntrinsicWidths()
        {
            BoxEdges padding = _style.PaddingEdges(null);
            BoxEdges border = _style.BorderWidths();
            float bp = padding.Horizontal + border.Horizontal;
            bool borderBox = _style.IsBorderBox();
            float? maxWidth = ContentSize(_style.LengthOrNull(BoxStyles.MaxWidth, null), borderBox, bp);
            float? minWidth = ContentSize(_style.LengthOrNull(BoxStyles.MinWidth, null), borderBox, bp);
            Prepare(maxWidth ?? (minWidth > 0 ? minWidth : null), null);
            Axis columns = _axes[Columns];
            columns.Gap = _style.Gap(BoxStyles.ColumnGap, null);
            ColumnContributions(Mode.MinContent);
            SizeTracks(columns, Columns, null, Mode.MinContent);
            float min = Total(columns);
            ColumnContributions(Mode.MaxContent);
            SizeTracks(columns, Columns, null, Mode.MaxContent);
            ReleaseTracks();
            return (min, Total(columns));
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
            context.Budget.TakeLines(sizeof(float) * (long)tracks);
            box.Tracks = context.Budget.AreLinesCut ? null : (_axes[Columns].Used(), _axes[Rows].Used());
        }

        private static float? ContentSize(float? value, bool borderBox, float bp) =>
            value is { } v && borderBox ? Math.Max(0, v - bp) : value;

        // An indefinite size's limit for auto repetitions: the max size, else the min size.
        private static float? Indefinite(float max, float min) =>
            float.IsFinite(max) ? max
            : min > 0 ? min
            : null;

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
        private void Prepare(float? columnSpace, float? rowSpace)
        {
            ReadTemplate(Columns, BoxStyles.GridTemplateColumns, BoxStyles.GridAutoColumns, columnSpace, BoxStyles.ColumnGap);
            ReadTemplate(Rows, BoxStyles.GridTemplateRows, BoxStyles.GridAutoRows, rowSpace, BoxStyles.RowGap);
            ReadAreas();
            foreach (LayoutBox child in box.Children)
            {
                // An out-of-flow child's static position is the content box's start (Chrome aligns it by the
                // container's justify-items and align-items; noted in the plan's Log).
                if (child.IsOutOfFlow)
                {
                    child.StaticX = box.ContentLeft;
                    child.StaticY = box.ContentTop;
                    continue;
                }
                if (!ReferenceEquals(child, box.Legend))
                    _items.Add(new Item(child));
            }
            Place();
            BuildTracks(Columns);
            BuildTracks(Rows);
        }

        private void ReadTemplate(int index, CssProperty template, CssProperty auto, float? space, CssProperty gapProperty)
        {
            Axis axis = _axes[index];
            if (_style.Get(auto) is { } autoValue && TrackSizes(autoValue) is { Count: > 0 } autoSizes)
                axis.AutoTracks = [.. autoSizes];
            if (_style.Get(template) is not CssValueList list)
                return;
            float gap = _style.Gap(gapProperty, space);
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

        // The repetitions an auto repeat() makes (§7.2.3.2): as many as fit in the space, at least one.
        private int AutoRepetitions(CssValueList list, float? space, float gap)
        {
            if (
                list.Items.FirstOrDefault(item => item is CssFunctionValue { Name: "repeat", Arguments: [CssKeyword, _] })
                is not CssFunctionValue repeat
            )
                return 0;
            if (space is not { } available)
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
            double fits = Math.Floor((available - others - gap * (otherTracks - 1)) / step);
            return (int)Math.Clamp(fits, 1, most);
        }

        // A track's size for counting repetitions: its max function when definite, else its min, floored by the min.
        private float DefiniteSize(TrackSize size, float basis)
        {
            float? max = size.Max.Kind == Sizing.Fixed ? Resolve(size.Max.Length!, basis) : null;
            float? min = size.Min.Kind == Sizing.Fixed ? Resolve(size.Min.Length!, basis) : null;
            return max is { } m ? Math.Max(m, min ?? 0) : min ?? 0;
        }

        private float Resolve(CssNumeric length, float basis) =>
            Math.Max(0, BoxStyles.Snap(length.Resolve(_style.Lengths, basis)));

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
        private void ColumnContributions(Mode mode)
        {
            foreach (Item item in _items)
            {
                LayoutBox child = item.Box;
                (float min, float max) = BlockLayout.Intrinsic(child, context);
                item.MinContent[Columns] = min;
                item.MaxContent[Columns] = max;
                item.Minimum[Columns] =
                    mode == Mode.MinContent ? min
                    : mode == Mode.MaxContent ? max
                    : MinimumWidth(item, min);
            }
        }

        // §6.6: an auto or percentage width's minimum contribution is its min-width, else the content-based minimum where
        // the item spans an auto minimum (and no flexible track when it spans more than one), else zero; a set width's is
        // its min-content contribution.
        private float MinimumWidth(Item item, float minContent)
        {
            LayoutBox child = item.Box;
            if (child.IsAnonymous)
                return ContentBased(item, Columns) ? minContent : 0;
            ComputedStyle style = child.Style;
            if (
                style.Get(BoxStyles.Width) is CssNumeric { HasPercent: false }
                || style.IsSizingKeyword(BoxStyles.Width)
                || style.IsSizingKeyword(BoxStyles.MinWidth)
            )
                return minContent;
            BoxEdges border = TableLayout.BorderOf(child);
            BoxEdges padding = TableLayout.PaddingOf(child, width);
            float edges = border.Horizontal + padding.Horizontal + (style.Margin(1, width) ?? 0) + (style.Margin(3, width) ?? 0);
            if (style.Get(BoxStyles.MinWidth) is CssNumeric)
            {
                float bp = border.Horizontal + padding.Horizontal;
                float min = ContentSize(style.LengthOrNull(BoxStyles.MinWidth, width), style.IsBorderBox(), bp) ?? 0;
                return Math.Max(0, min) + edges;
            }
            return ContentBased(item, Columns) ? minContent : edges;
        }

        private bool ContentBased(Item item, int index)
        {
            if (item.Box.IsScrollContainer || ReplacedLayout.Scrolls(item.Box.Replaced))
                return false;
            Axis axis = _axes[index];
            context.Step(item.Span[index]);
            bool auto = false;
            bool flex = false;
            for (int t = item.Start[index]!.Value; t < item.End(index); t++)
            {
                TrackSize size = axis.Tracks[t].Size;
                auto |= size.Min.Kind == Sizing.Auto;
                flex |= size.Max.Kind == Sizing.Flex;
            }
            return auto && (item.Span[index] == 1 || !flex);
        }

        // Lays an item out at its area's width to find its row contributions: its margin-box height.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Measure(Item item)
        {
            LayoutBox child = item.Box;
            float area = AreaSize(_axes[Columns], item, Columns);
            float contentWidth = InlineSize(item, area, null);
            if (ItemLayout.Run(child, new(area, null, contentWidth), context, measure: true, canSkip: true))
                item.LaidOut = true;
            item.LaidOutWidth = contentWidth;
            float outer = child.Height + child.Margin.Vertical;
            item.MinContent[Rows] = outer;
            item.MaxContent[Rows] = outer;
            item.Minimum[Rows] = MinimumHeight(item, outer);
        }

        private float MinimumHeight(Item item, float outer)
        {
            LayoutBox child = item.Box;
            if (child.IsAnonymous || (child.Replaced != ReplacedKind.None && !ReplacedLayout.Scrolls(child.Replaced)))
                return outer;
            ComputedStyle style = child.Style;
            if (style.Get(BoxStyles.Height) is CssNumeric { HasPercent: false })
                return outer;
            float edges = child.Border.Vertical + child.Padding.Vertical + child.Margin.Vertical;
            if (style.Get(BoxStyles.MinHeight) is CssNumeric { HasPercent: false })
            {
                float bp = child.Border.Vertical + child.Padding.Vertical - child.LegendSpace;
                float min = ContentSize(style.LengthOrNull(BoxStyles.MinHeight, null), style.IsBorderBox(), bp) ?? 0;
                return Math.Max(0, min - child.LegendSpace) + edges;
            }
            return ContentBased(item, Rows) ? outer : edges;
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
                ascents[row] = Math.Max(ascents.GetValueOrDefault(row), Ascent(item.Box));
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
                item.Minimum[Rows] += shift;
            }
        }

        private bool IsBaseline(Item item) =>
            SelfAlignment(item.Box, inline: false) is "baseline" or "first baseline" or "last baseline";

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
            if (Specified(BoxStyles.Width) is { } given)
                return Math.Max(min, Math.Min(given, max));
            if (
                child.Replaced == ReplacedKind.None
                && SelfAlignment(child, inline: true) != "stretch"
                && style.Ratio() is { } ratio
                && BlockSize(item, area, areaHeight) is { } height
            )
            {
                float ratioWidth = BlockLayout.AtLeastContent(
                    child,
                    style.Transfer(height, ratio, bp, border.Vertical + padding.Vertical),
                    context
                );
                return Math.Max(min, Math.Min(ratioWidth, max));
            }
            bool stretch = StretchesInline(child, area);
            if (child.Replaced != ReplacedKind.None && !stretch)
                return BlockLayout.ReplacedSize(child, area, areaHeight, available, context).Width;
            if (stretch)
                return Math.Max(min, Math.Min(Math.Max(0, available), max));
            (float least, float most) = BlockLayout.ContentIntrinsic(child, context);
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
        private float? BlockSize(Item item, float areaWidth, float? areaHeight)
        {
            ComputedStyle style = item.Box.Style;
            if (style.LengthOrNull(BoxStyles.Height, areaHeight) is null)
                return areaHeight is { } height ? StretchedHeight(item, areaWidth, height) : null;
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
            ResolveIntrinsic(axis, index, mode);
            Maximize(axis, available, mode);
            ExpandFlexible(axis, index, available, mode);
            if (mode == Mode.Definite)
                StretchAuto(axis, available!.Value, index == Columns ? BoxStyles.JustifyContent : BoxStyles.AlignContent);
            foreach (Track track in tracks)
                track.Base = BoxStyles.Snap(track.Base);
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
        private void ResolveIntrinsic(Axis axis, int index, Mode mode)
        {
            List<Track> tracks = axis.Tracks;
            List<Item> spanning = [];
            List<Item> crossing = [];
            foreach (Item item in _items)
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
                    Sizing.MaxContent => Math.Max(track.Base, mode == Mode.MinContent ? minContent : maxContent),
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
                        t => t.MinKind is Sizing.MinContent or Sizing.MaxContent,
                        t => t.IntrinsicMax,
                        false
                    );
                    DistributeBases(
                        axis,
                        index,
                        group,
                        item => item.MaxContent[index],
                        t => t.MinKind == Sizing.MaxContent || (t.MinKind == Sizing.Auto && mode == Mode.MaxContent),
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
                crossing.Sort((a, b) => a.Span[index].CompareTo(b.Span[index]));
                DistributeBases(
                    axis,
                    index,
                    crossing,
                    item => item.Minimum[index],
                    t => t.IsFlex && t.IntrinsicMin,
                    _ => false,
                    true
                );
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

        // §12.5.1 for growth limits: an infinite limit counts as the base size; fit-content() tracks grow up to their
        // limit, others without one.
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
                    space -= track.Collapsed ? 0 : Current(track);
                    if (affects(track) && !track.Collapsed)
                        affected.Add(track);
                }
                if (affected.Count == 0 || !(space > 0))
                    continue;
                if (increase.Length < affected.Count)
                    increase = new float[affected.Count];
                Array.Clear(increase, 0, affected.Count);
                space = Fill(
                    affected,
                    increase,
                    space,
                    t => t.MaxKind == Sizing.FitContent ? Math.Max(0, t.MaxValue - Current(t)) : float.PositiveInfinity
                );
                if (space > 0)
                    Fill(affected, increase, space, _ => float.PositiveInfinity);
                for (int i = 0; i < affected.Count; i++)
                    affected[i].Planned = Math.Max(affected[i].Planned, increase[i]);
            }
            foreach (Track track in tracks)
                if (track.Planned > 0)
                    track.Limit = Current(track) + track.Planned;
        }

        private static float Current(Track track) => float.IsPositiveInfinity(track.Limit) ? track.Base : track.Limit;

        // Shares `space` equally between the tracks, each up to its room past what it already takes; returns what
        // is left. The rooms are sorted once, so the cost is n log n in the tracks an item spans.
        private static float Fill(List<Track> tracks, float[] increase, float space, Func<Track, float> room)
        {
            if (!(space > 0))
                return space;
            var open = new List<(float Left, int Index)>(tracks.Count);
            for (int i = 0; i < tracks.Count; i++)
            {
                float left = room(tracks[i]) - increase[i];
                if (left > 0.0001f)
                    open.Add((left, i));
            }
            if (open.Count == 0)
                return space;
            open.Sort((a, b) => a.Left.CompareTo(b.Left));
            float level = 0;
            for (int k = 0; k < open.Count; k++)
            {
                int count = open.Count - k;
                float step = open[k].Left - level;
                if (float.IsPositiveInfinity(open[k].Left) || step * count >= space)
                {
                    level += space / count;
                    space = 0;
                    break;
                }
                space -= step * count;
                level = open[k].Left;
            }
            foreach ((float left, int index) in open)
                increase[index] += Math.Min(left, level);
            return space;
        }

        private static void ShareByFlex(List<Track> tracks, float[] increase, float space)
        {
            float factors = 0;
            foreach (Track track in tracks)
                factors += track.FlexFactor;
            for (int i = 0; i < tracks.Count; i++)
                increase[i] =
                    factors > 0 && float.IsFinite(factors) ? space * tracks[i].FlexFactor / factors : space / tracks.Count;
        }

        // §12.6: positive free space grows the base sizes equally up to the growth limits; with indefinite space or
        // under a max-content constraint every track takes its growth limit.
        private static void Maximize(Axis axis, float? available, Mode mode)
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
                foreach (Item item in _items)
                    if (SpansFlex(axis, item, index))
                        fraction = Math.Max(
                            fraction,
                            FindFraction(axis, item.Start[index]!.Value, item.End(index), item.MaxContent[index])
                        );
            }
            if (!float.IsFinite(fraction))
                return;
            foreach (Track track in tracks)
                if (track.IsFlex && !track.Collapsed)
                    track.Base = Math.Max(track.Base, fraction * track.FlexFactor);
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
            foreach (Track track in auto)
                track.Base += free / auto.Count;
        }

        private static (string Value, bool Safe) Split(string keyword) =>
            keyword.StartsWith("safe ", StringComparison.Ordinal) ? (keyword[5..], true)
            : keyword.StartsWith("unsafe ", StringComparison.Ordinal) ? (keyword[7..], false)
            : (keyword, false);

        // Content alignment (Box Alignment 3 §5): where the tracks start and the space put between them.
        private static void AlignTracks(Axis axis, float available, string alignment)
        {
            List<Track> tracks = axis.Tracks;
            int open = 0;
            foreach (Track track in tracks)
                open += track.Collapsed ? 0 : 1;
            float free = available - Total(axis);
            (string value, bool safe) = Split(alignment);
            if (safe && free < 0)
                value = "start";
            (float offset, float between) = value switch
            {
                "end" or "flex-end" or "right" => (free, 0f),
                "center" => (free / 2, 0f),
                "space-between" => free > 0 && open > 1 ? (0f, free / (open - 1)) : (0f, 0f),
                "space-around" => free > 0 && open > 0 ? (free / open / 2, free / open) : (free / 2, 0f),
                "space-evenly" => free > 0 ? (free / (open + 1), free / (open + 1)) : (free / 2, 0f),
                _ => (0f, 0f),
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
            Axis columns = _axes[Columns];
            Axis rows = _axes[Rows];
            float areaWidth = AreaSize(columns, item, Columns);
            float areaHeight = AreaSize(rows, item, Rows);
            float contentWidth = InlineSize(item, areaWidth, areaHeight);
            float? stretched = StretchedHeight(item, areaWidth, areaHeight);
            bool same =
                item.LaidOut
                && !child.IsStale
                && item.LaidOutWidth == contentWidth
                && (
                    child.LessLegend(stretched) is not { } content
                    || child.Height == content + child.Border.Vertical + child.Padding.Vertical
                )
                && !DependsOnHeight(child);
            var sizes = new ItemLayout.Sizes(areaWidth, areaHeight, contentWidth, stretched);
            if ((same || !ItemLayout.Run(child, sizes, context, measure: false, canSkip: true)) && stretched is not null)
                child.DefiniteHeight = child.LessLegend(stretched);
            ComputedStyle style = child.Style;
            bool anonymous = child.IsAnonymous;
            float? left = anonymous ? 0 : style.Margin(3, areaWidth);
            float? right = anonymous ? 0 : style.Margin(1, areaWidth);
            float? top = anonymous ? 0 : style.Margin(0, areaWidth);
            float? bottom = anonymous ? 0 : style.Margin(2, areaWidth);
            (float x, float marginLeft, float marginRight) = Align(
                areaWidth,
                child.Width,
                left,
                right,
                SelfAlignment(child, inline: true)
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
            child.Margin = new BoxEdges(marginTop, marginRight, marginBottom, marginLeft);
            child.X = box.ContentLeft + columns.Tracks[item.Start[Columns]!.Value].Position + x;
            child.Y = box.ContentTop + rows.Tracks[item.Start[Rows]!.Value].Position + y;
        }

        // The content height an item stretched in the block axis takes; null when it keeps its own.
        private float? StretchedHeight(Item item, float areaWidth, float areaHeight)
        {
            LayoutBox child = item.Box;
            if (child.IsAnonymous)
                return SelfAlignment(child, inline: false) is "normal" or "stretch" ? Math.Max(0, areaHeight) : null;
            ComputedStyle style = child.Style;
            string align = SelfAlignment(child, inline: false);
            if (!(align == "stretch" || (align == "normal" && ReplacedLayout.StretchesAsBox(child.Replaced))))
                return null;
            if (
                !ReplacedLayout.StretchesAsBox(child.Replaced)
                || style.LengthOrNull(BoxStyles.Height, areaHeight) is not null
                || style.IsSizingKeyword(BoxStyles.Height)
            )
                return null;
            // Under normal a ratio gives the height once the width is set or stretched (Chrome).
            if (
                align == "normal"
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
        private static (float Offset, float Start, float End) Align(
            float area,
            float size,
            float? start,
            float? end,
            string alignment
        )
        {
            float free = area - size - (start ?? 0) - (end ?? 0);
            if (start is null || end is null)
            {
                float room = Math.Max(0, free);
                float first = start ?? (end is null ? room / 2 : room);
                float last = end ?? (start is null ? room / 2 : room);
                return (first, first, last);
            }
            (string value, bool safe) = Split(alignment);
            if (safe && free < 0)
                value = "start";
            float offset = value switch
            {
                "end" or "self-end" or "flex-end" or "right" => free,
                "center" => free / 2,
                _ => 0,
            };
            return (offset + start.Value, start.Value, end.Value);
        }

        // Whether a definite area height changes the item's layout: its own height, min-height or max-height, or one of
        // its content's, is a percentage.
        private static bool DependsOnHeight(LayoutBox box) =>
            !box.IsAnonymous && box.Style.HasPercentHeight() || BlockLayout.HoldsPercentHeight(box);

        // The container's first baseline: that of the first item in grid order (row, then column) of the first row
        // that holds one, synthesized from its border-box bottom when it has none.
        private void SetBaseline()
        {
            box.ContainerBaseline = null;
            Item? first = null;
            foreach (Item item in _items)
                if (
                    first is null
                    || item.Start[Rows] < first.Start[Rows]
                    || (item.Start[Rows] == first.Start[Rows] && item.Start[Columns] < first.Start[Columns])
                )
                    first = item;
            if (first is null)
                return;
            LayoutBox child = first.Box;
            box.ContainerBaseline = child.Y + (BlockLayout.FirstBaseline(child, context) ?? child.Height);
        }
    }
}
