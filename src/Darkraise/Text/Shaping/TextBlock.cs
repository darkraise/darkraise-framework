using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping;

/// <summary>
/// A text of one or more bidi paragraphs, itemized and shaped once, that <see cref="BreakLines"/> lays out into lines.
/// The text is itemized by paragraph (UAX #9 rule P1), embedding level, script (UAX #24), style run and fallback font,
/// and each item is shaped with <see cref="TextShaper"/>, its paragraph being its context. An instance is immutable and
/// may be shared between threads.
/// </summary>
public sealed class TextBlock
{
    private const int MaxLanguageLength = 64;

    private readonly Paragraph[] _paragraphs;
    private readonly ShapingFont[] _fonts;

    private TextBlock(string text, Paragraph[] paragraphs, ShapingFont[] fonts)
    {
        Text = text;
        _paragraphs = paragraphs;
        _fonts = fonts;
    }

    /// <summary>The text.</summary>
    public string Text { get; }

    /// <summary>Itemizes and shapes a text.</summary>
    /// <param name="text">The text; it may hold several paragraphs.</param>
    /// <param name="runs">
    /// How the text is set: stretches in order that cover it exactly, each starting where the one before ends. A
    /// feature's range is in UTF-16 indices of <paramref name="text"/>.
    /// </param>
    /// <param name="direction">The base direction of every paragraph, or <see cref="BidiDirection.Auto"/> for each one's own.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The block.</returns>
    /// <exception cref="ArgumentException">
    /// An argument is out of range: the runs do not cover the text in order, a size is not a positive finite number, a
    /// language has more than 64 characters, or a feature is the default value.
    /// </exception>
    /// <exception cref="LimitExceededException">
    /// Shaping the whole text passes a cap of the fonts' <see cref="ShapingFont.Limits"/>, the smallest where they
    /// differ: the glyphs, operations and metric work of all the items count together.
    /// </exception>
    /// <exception cref="MalformedFileException">A glyph's metrics cannot be read from its font.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public static TextBlock Create(
        string text,
        IReadOnlyList<TextStyleRun> runs,
        BidiDirection direction,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(runs);
        if (!Enum.IsDefined(direction))
        {
            throw new ArgumentOutOfRangeException(nameof(direction), direction, "Not a bidi direction.");
        }

        TextStyleRun[] styles = [.. runs];
        ShapingFont[] fonts = CheckRuns(styles, 0, text.Length);
        cancellationToken.ThrowIfCancellationRequested();

        ShapingBudget budget = ShapingBudget.For(fonts, text, cancellationToken);
        var paragraphs = new List<Paragraph>();
        var features = new FeatureSelector();
        int style = 0;
        foreach (TextRange range in BidiParagraph.Split(text))
        {
            BidiParagraph bidi = BidiParagraph.Create(text.AsSpan(range.Start, range.Length), direction, cancellationToken);
            paragraphs.Add(Paragraph.Create(text, range, range, bidi, styles, ref style, features, budget, cancellationToken));
        }

        return new TextBlock(text, [.. paragraphs], fonts);
    }

    // A part of a paragraph at the level it has there, set by the runs, which cover that part alone: its letters join those around
    // it, its first characters take the script of those before it, and its breaks and lines are its own.
    internal static TextBlock CreateAtLevel(
        string text,
        TextRange part,
        IReadOnlyList<TextStyleRun> runs,
        byte level,
        CancellationToken cancellationToken
    )
    {
        TextStyleRun[] styles = [.. runs];
        ShapingFont[] fonts = CheckRuns(styles, part.Start, part.End);
        cancellationToken.ThrowIfCancellationRequested();
        int style = 0;
        var paragraph = Paragraph.Create(
            text,
            part,
            new TextRange(0, text.Length),
            BidiParagraph.AtLevel(part.Length, level),
            styles,
            ref style,
            new FeatureSelector(),
            ShapingBudget.For(fonts, text, cancellationToken),
            cancellationToken
        );
        return new TextBlock(text, [paragraph], fonts);
    }

    /// <summary>
    /// Lays the text out into lines no wider than <paramref name="width"/>, breaking at UAX #14's opportunities and at
    /// every paragraph's end, and reshaping only the items a line cuts at a glyph that is unsafe to break.
    /// </summary>
    /// <param name="width">The widest a line may be, in the units the style runs' sizes are in.</param>
    /// <param name="overflow">What to do with a segment between two opportunities that is wider than a line.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The lines, in the order of the text.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="width"/> is negative or not a number, or <paramref name="overflow"/> is not a defined value.
    /// </exception>
    /// <exception cref="LimitExceededException">
    /// Reshaping the cut items passes a cap of the fonts' <see cref="ShapingFont.Limits"/>, counted over the whole
    /// call as for <see cref="Create"/>.
    /// </exception>
    /// <exception cref="MalformedFileException">A glyph's metrics cannot be read from its font.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public IReadOnlyList<TextLine> BreakLines(
        float width,
        LineOverflow overflow = LineOverflow.BreakClusters,
        CancellationToken cancellationToken = default
    )
    {
        if (float.IsNaN(width) || width < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "A line width is a number of at least 0.");
        }

        if (!Enum.IsDefined(overflow))
        {
            throw new ArgumentOutOfRangeException(nameof(overflow), overflow, "Not a way to overflow.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var breaker = new LineBreaker(
            Text,
            width,
            overflow,
            ShapingBudget.For(_fonts, Text, cancellationToken),
            cancellationToken
        );
        foreach (Paragraph paragraph in _paragraphs)
        {
            breaker.Break(paragraph);
        }

        return breaker.Lines.AsReadOnly();
    }

    // The runs' own checks, made before any font is read; returns every font they name, each once.
    private static ShapingFont[] CheckRuns(TextStyleRun[] runs, int start, int end)
    {
        var fonts = new List<ShapingFont>();
        int expected = start;
        foreach (TextStyleRun? run in runs)
        {
            if (run is null)
            {
                throw new ArgumentException("A style run is null.", nameof(runs));
            }

            if (run.Start != expected || run.Length < 0 || run.Length > end - run.Start)
            {
                throw new ArgumentException(
                    $"The style run at {run.Start} of length {run.Length} does not start where the one before ends, at {expected}, or passes the text.",
                    nameof(runs)
                );
            }

            if (run.Fonts is null || run.Features is null)
            {
                throw new ArgumentException("A style run has no fonts or no feature list.", nameof(runs));
            }

            if (!float.IsFinite(run.Size) || run.Size <= 0)
            {
                throw new ArgumentException($"A style run's size, {run.Size}, is not a positive number.", nameof(runs));
            }

            if (run.Language is { Length: > MaxLanguageLength })
            {
                throw new ArgumentException($"A language tag has at most {MaxLanguageLength} characters.", nameof(runs));
            }

            foreach (FontFeature feature in run.Features)
            {
                if (feature.Tag is null)
                {
                    throw new ArgumentException("A feature has no tag: it is the default value.", nameof(runs));
                }
            }

            foreach (ShapingFont font in run.Fonts.Fonts)
            {
                if (!fonts.Contains(font))
                {
                    fonts.Add(font);
                }
            }

            expected = run.End;
        }

        if (expected != end)
        {
            throw new ArgumentException($"The style runs cover {expected} code units of a text of {end}.", nameof(runs));
        }

        return [.. fonts];
    }

    private static bool IsLineSeparator(char c) =>
        UnicodeProperties.GetLineBreakClass(c)
            is LineBreakClass.BK
                or LineBreakClass.CR
                or LineBreakClass.LF
                or LineBreakClass.NL;

    private static bool IsTrailingSpace(char c) =>
        IsLineSeparator(c) || UnicodeProperties.GetLineBreakClass(c) is LineBreakClass.SP or LineBreakClass.ZW;

    // One bidi paragraph: its levels, its break opportunities and its items in logical order, with the advance of the
    // text before each item, in line units.
    private sealed class Paragraph
    {
        private Paragraph(string text, TextRange range, BidiParagraph bidi, Item[] items, LineBreakOpportunity[] opportunities)
        {
            Range = range;
            Bidi = bidi;
            Items = items;
            Opportunities = opportunities;
            Before = new double[items.Length + 1];
            for (int i = 0; i < items.Length; i++)
            {
                Before[i + 1] = Before[i] + items[i].Advance[^1];
            }

            SpaceStart = new int[range.Length + 1];
            for (int k = 0; k <= range.Length; k++)
            {
                int x = range.Start + k;
                SpaceStart[k] = k > 0 && IsTrailingSpace(text[x - 1]) ? SpaceStart[k - 1] : x;
            }
        }

        public TextRange Range { get; }

        public BidiParagraph Bidi { get; }

        public Item[] Items { get; }

        public LineBreakOpportunity[] Opportunities { get; }

        public double[] Before { get; }

        // For each index of the paragraph, counted from its start, where the run of trailing white space ending there
        // starts, so that a line's content end is found in constant time.
        public int[] SpaceStart { get; }

        public static Paragraph Create(
            string text,
            TextRange range,
            TextRange context,
            BidiParagraph bidi,
            TextStyleRun[] styles,
            ref int style,
            FeatureSelector features,
            ShapingBudget budget,
            CancellationToken cancellationToken
        )
        {
            ReadOnlySpan<char> span = text.AsSpan(range.Start, range.Length);
            var scripts = new List<ScriptRun>();
            // What is behind the range changes no script in it.
            foreach (
                ScriptRun run in ScriptRuns.Enumerate(
                    text.AsSpan(context.Start, range.Start + range.Length - context.Start),
                    cancellationToken
                )
            )
            {
                scripts.Add(run with { Start = run.Start + context.Start - range.Start });
            }

            var opportunities = new List<LineBreakOpportunity>();
            foreach (LineBreakOpportunity opportunity in LineBreaks.Enumerate(span, cancellationToken))
            {
                opportunities.Add(opportunity with { Index = range.Start + opportunity.Index });
            }

            var items = new List<Item>();
            ReadOnlySpan<byte> levels = bidi.Levels;
            int script = 0;
            int levelEnd = 0;
            for (int at = 0; at < range.Length; )
            {
                while (styles[style].End <= range.Start + at)
                {
                    style++;
                }

                while (scripts[script].End <= at)
                {
                    script++;
                }

                if (levelEnd <= at)
                {
                    levelEnd = at + 1;
                    while (levelEnd < levels.Length && levels[levelEnd] == levels[at])
                    {
                        levelEnd++;
                    }
                }

                int end = Math.Min(Math.Min(levelEnd, scripts[script].End), styles[style].End - range.Start);
                AddItems(
                    text,
                    range,
                    context,
                    range.Start + at,
                    range.Start + end,
                    levels[at],
                    scripts[script].Script,
                    styles[style],
                    items,
                    features,
                    budget,
                    cancellationToken
                );
                at = end;
            }

            return new Paragraph(text, range, bidi, [.. items], [.. opportunities]);
        }

        // The items of one stretch of one level, script and style: grapheme clusters grouped by the font each takes, a
        // cluster of default ignorables keeping the font before it (the one after it at the stretch's start).
        private static void AddItems(
            string text,
            TextRange paragraph,
            TextRange context,
            int start,
            int end,
            byte level,
            UnicodeScript script,
            TextStyleRun style,
            List<Item> items,
            FeatureSelector features,
            ShapingBudget budget,
            CancellationToken cancellationToken
        )
        {
            int font = -1;
            int itemStart = start;
            foreach (TextRange cluster in Graphemes.Enumerate(text.AsSpan(start, end - start), cancellationToken))
            {
                int chosen = style.Fonts.SelectFont(text.AsSpan(start + cluster.Start, cluster.Length));
                if (chosen < 0 || chosen == font)
                {
                    continue;
                }

                if (font >= 0)
                {
                    items.Add(
                        Item.Create(
                            text,
                            paragraph,
                            context,
                            itemStart,
                            start + cluster.Start,
                            level,
                            script,
                            style,
                            font,
                            features,
                            budget,
                            cancellationToken
                        )
                    );
                    itemStart = start + cluster.Start;
                }

                font = chosen;
            }

            items.Add(
                Item.Create(
                    text,
                    paragraph,
                    context,
                    itemStart,
                    end,
                    level,
                    script,
                    style,
                    Math.Max(font, 0),
                    features,
                    budget,
                    cancellationToken
                )
            );
        }
    }

    // The features of a style run that touch an item, in the run's order. Items are asked for in the order of the text, so a
    // run with a feature for each of its many items is walked once and not again for every item.
    private sealed class FeatureSelector
    {
        // The indices of the features over part of the text, by their start, and the ones among them an item may touch.
        private readonly List<int> _ranged = [];
        private readonly List<int> _open = [];
        private TextStyleRun? _style;
        private int _next;

        public IReadOnlyList<FontFeature> Select(TextStyleRun style, int start, int end)
        {
            IReadOnlyList<FontFeature> all = style.Features;
            if (!ReferenceEquals(style, _style))
            {
                _style = style;
                _next = 0;
                _open.Clear();
                _ranged.Clear();
                _ranged.AddRange(Enumerable.Range(0, all.Count).Where(i => !all[i].IsGlobal).OrderBy(i => all[i].Start));
                if (_ranged.Count > 0)
                {
                    _open.AddRange(Enumerable.Range(0, all.Count).Where(i => all[i].IsGlobal));
                }
            }

            if (_ranged.Count == 0)
            {
                return all;
            }

            for (; _next < _ranged.Count && all[_ranged[_next]].Start < end; _next++)
            {
                _open.Add(_ranged[_next]);
            }

            _open.RemoveAll(i => all[i].End <= start);
            _open.Sort();
            return [.. _open.Select(i => all[i])];
        }
    }

    // One shaped item and what measuring and cutting it needs: for each code unit offset k of the item (its end
    // included), the logical index of the first glyph whose cluster is at or past it, and the advance of the glyphs
    // before each logical glyph, in line units.
    private sealed class Item
    {
        private Item(
            TextRange paragraph,
            TextRange context,
            TextStyleRun style,
            ShapingFont font,
            ShapingOptions options,
            GlyphRun run,
            byte level
        )
        {
            Paragraph = paragraph;
            Context = context;
            Style = style;
            Font = font;
            Options = options;
            Run = run;
            Level = level;
            Scale = style.Size / font.Face.UnitsPerEm;

            ReadOnlySpan<ShapedGlyph> glyphs = run.Glyphs.Span;
            int count = glyphs.Length;
            GlyphAt = new int[run.Length + 1];
            Advance = new double[count + 1];
            int g = 0;
            for (int k = 0; k <= run.Length; k++)
            {
                while (g < count && Logical(glyphs, g).Cluster < run.Start + k)
                {
                    g++;
                }

                GlyphAt[k] = g;
            }

            for (int i = 0; i < count; i++)
            {
                Advance[i + 1] = Advance[i] + (Logical(glyphs, i).XAdvance * (double)Scale);
            }
        }

        public TextRange Paragraph { get; }

        // What the item's letters may join beyond its ends: the paragraph, or more where that is a part of another one.
        public TextRange Context { get; }

        public TextStyleRun Style { get; }

        public ShapingFont Font { get; }

        public ShapingOptions Options { get; }

        public GlyphRun Run { get; }

        public byte Level { get; }

        public float Scale { get; }

        public int[] GlyphAt { get; }

        public double[] Advance { get; }

        public int Start => Run.Start;

        public int End => Run.Start + Run.Length;

        public bool IsRightToLeft => Run.Direction == ShapingDirection.RightToLeft;

        public static Item Create(
            string text,
            TextRange paragraph,
            TextRange context,
            int start,
            int end,
            byte level,
            UnicodeScript script,
            TextStyleRun style,
            int font,
            FeatureSelector features,
            ShapingBudget budget,
            CancellationToken cancellationToken
        )
        {
            var options = new ShapingOptions
            {
                Direction = (level & 1) != 0 ? ShapingDirection.RightToLeft : ShapingDirection.LeftToRight,
                Script = script,
                Language = style.Language,
                Features = features.Select(style, start, end),
            };
            ShapingFont shapingFont = style.Fonts.Fonts[font];
            GlyphRun run = ShapeRange(text, paragraph, context, shapingFont, options, start, end, budget, cancellationToken);
            return new Item(paragraph, context, style, shapingFont, options, run, level);
        }

        // Shapes part of an item, as the item was shaped: the start and end of its paragraph are those of the text.
        public static GlyphRun ShapeRange(
            string text,
            TextRange paragraph,
            TextRange context,
            ShapingFont font,
            ShapingOptions options,
            int start,
            int end,
            ShapingBudget budget,
            CancellationToken cancellationToken
        )
        {
            ShapingFlags flags = ShapingFlags.None;
            if (start == paragraph.Start)
            {
                flags |= ShapingFlags.BeginningOfText;
            }

            if (end == paragraph.End)
            {
                flags |= ShapingFlags.EndOfText;
            }

            return TextShaper.ShapeWithin(
                font,
                text,
                context,
                start,
                end - start,
                options with
                {
                    Flags = flags,
                },
                options.Features,
                budget,
                cancellationToken
            );
        }

        // The advance of the item's text before index x, cut where a cluster starts at or after it.
        public double AdvanceBefore(int x) => Advance[GlyphAt[x - Start]];

        // Whether the item may be cut at x without reshaping either side.
        public bool IsSafeCut(int x)
        {
            if (x <= Start || x >= End)
            {
                return true;
            }

            ReadOnlySpan<ShapedGlyph> glyphs = Run.Glyphs.Span;
            int g = GlyphAt[x - Start];
            if (g >= glyphs.Length)
            {
                return false;
            }

            ShapedGlyph glyph = Logical(glyphs, g);
            return glyph.Cluster == x && (glyph.Flags & ShapedGlyphFlags.UnsafeToBreak) == 0;
        }

        // The glyphs of [start, end) of the item: its own run, a slice of it between safe cuts, or the part reshaped.
        public GlyphRun Piece(string text, int start, int end, ShapingBudget budget, CancellationToken cancellationToken)
        {
            if (start == Start && end == End)
            {
                return Run;
            }

            if (!IsSafeCut(start) || !IsSafeCut(end))
            {
                return ShapeRange(text, Paragraph, Context, Font, Options, start, end, budget, cancellationToken);
            }

            ReadOnlyMemory<ShapedGlyph> glyphs = Run.Glyphs;
            int first = GlyphAt[start - Start];
            int last = GlyphAt[end - Start];
            int from = IsRightToLeft ? glyphs.Length - last : first;
            return new GlyphRun(Font, Run.Direction, Run.Script, start, end - start, glyphs.Slice(from, last - first).ToArray());
        }

        private ShapedGlyph Logical(ReadOnlySpan<ShapedGlyph> glyphs, int i) =>
            IsRightToLeft ? glyphs[glyphs.Length - 1 - i] : glyphs[i];
    }

    // Lays paragraphs out into lines, greedily: each line takes the last opportunity that fits by the items' advances,
    // and when the line, cut and reshaped, is still too wide, bisects the earlier opportunities for the last one whose
    // line fits, so that a line costs a logarithmic number of builds. A build's glyphs are charged to the budget.
    private sealed class LineBreaker(
        string text,
        float width,
        LineOverflow overflow,
        ShapingBudget budget,
        CancellationToken cancellationToken
    )
    {
        // Advances summed in a different order differ in the last bits; a line within this of the width fits.
        private const double Tolerance = 1e-4;

        private readonly double _limit = width + Tolerance + (width * 1e-6);
        private readonly List<LineRun> _runs = [];

        public List<TextLine> Lines { get; } = [];

        public void Break(Paragraph paragraph)
        {
            LineBreakOpportunity[] opportunities = paragraph.Opportunities;
            int start = paragraph.Range.Start;
            int next = 0;
            while (start < paragraph.Range.End)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int best = -1;
                for (int j = next; j < opportunities.Length; j++)
                {
                    if (((j - next) & 1023) == 1023)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }

                    if (!Fits(paragraph, start, opportunities[j].Index))
                    {
                        break;
                    }

                    best = j;
                    if (opportunities[j].Mandatory)
                    {
                        break;
                    }
                }

                TextLine line;
                if (best >= 0)
                {
                    line = Build(paragraph, start, opportunities[best].Index, emergency: false);
                    if (line.Width > _limit && best > next)
                    {
                        (best, line) = StepBack(paragraph, start, next, best - 1);
                    }

                    next = best + 1;
                    if (line.Width > _limit)
                    {
                        // Even the first opportunity's line is too wide once reshaped.
                        int end = opportunities[best].Index;
                        line =
                            overflow == LineOverflow.BreakClusters
                                ? FitClusters(paragraph, start, end)
                                : Build(paragraph, start, end, emergency: true);
                        if (line.Start + line.Length < end)
                        {
                            next = best;
                        }
                    }
                }
                else
                {
                    int end = opportunities[next].Index;
                    if (overflow == LineOverflow.BreakClusters)
                    {
                        end = LastFittingCluster(paragraph, start, end);
                    }

                    line = Build(paragraph, start, end, emergency: true);
                    if (line.Width > _limit && overflow == LineOverflow.BreakClusters)
                    {
                        // The clusters before the cut are wider without those after it.
                        line = FitClusters(paragraph, start, end);
                        end = line.Start + line.Length;
                    }

                    if (end == opportunities[next].Index)
                    {
                        next++;
                    }
                }

                Lines.Add(line);
                start = line.Start + line.Length;
            }
        }

        // The last of opportunities low to high whose line fits, assuming a line grows with its end; low when none does.
        private (int Best, TextLine Line) StepBack(Paragraph paragraph, int start, int low, int high)
        {
            LineBreakOpportunity[] opportunities = paragraph.Opportunities;
            TextLine? fitting = null;
            while (low < high)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int middle = low + ((high - low + 1) >>> 1);
                TextLine line = Build(paragraph, start, opportunities[middle].Index, emergency: false);
                if (line.Width <= _limit)
                {
                    (low, fitting) = (middle, line);
                }
                else
                {
                    high = middle - 1;
                }
            }

            return (low, fitting ?? Build(paragraph, start, opportunities[low].Index, emergency: false));
        }

        // The line of the most grapheme clusters of [start, end) that fits once reshaped, at least the first cluster.
        private TextLine FitClusters(Paragraph paragraph, int start, int end)
        {
            List<int> ends = [];
            foreach (TextRange cluster in Graphemes.Enumerate(text.AsSpan(start, end - start), cancellationToken))
            {
                ends.Add(start + cluster.End);
            }

            int low = 0;
            int high = ends.Count - 1;
            TextLine? fitting = null;
            while (low < high)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int middle = low + ((high - low + 1) >>> 1);
                TextLine line = Build(paragraph, start, ends[middle], emergency: true);
                if (line.Width <= _limit)
                {
                    (low, fitting) = (middle, line);
                }
                else
                {
                    high = middle - 1;
                }
            }

            return fitting ?? Build(paragraph, start, ends[low], emergency: true);
        }

        // The end of the last grapheme cluster of [start, end) that fits on the line, at least the first one's.
        private int LastFittingCluster(Paragraph paragraph, int start, int end)
        {
            int fitting = -1;
            foreach (TextRange cluster in Graphemes.Enumerate(text.AsSpan(start, end - start), cancellationToken))
            {
                int clusterEnd = start + cluster.End;
                if (fitting >= 0 && !Fits(paragraph, start, clusterEnd))
                {
                    break;
                }

                fitting = clusterEnd;
            }

            return fitting;
        }

        private bool Fits(Paragraph paragraph, int start, int end) =>
            Position(paragraph, ContentEnd(paragraph, start, end)) - Position(paragraph, start) <= _limit;

        // Where index x of the paragraph's text is on an unbroken line of it, by the items' own advances.
        private static double Position(Paragraph paragraph, int x)
        {
            Item[] items = paragraph.Items;
            if (x >= paragraph.Range.End)
            {
                return paragraph.Before[^1];
            }

            int i = FindItem(items, x);
            return paragraph.Before[i] + items[i].AdvanceBefore(x);
        }

        // The index of the item that holds x, or of the first item after it.
        private static int FindItem(Item[] items, int x)
        {
            int low = 0;
            int high = items.Length - 1;
            while (low < high)
            {
                int middle = (low + high) >>> 1;
                if (items[middle].End <= x)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            return low;
        }

        private static int ContentEnd(Paragraph paragraph, int start, int end) =>
            Math.Max(start, paragraph.SpaceStart[end - paragraph.Range.Start]);

        private int SeparatorStart(int start, int end)
        {
            while (end > start && IsLineSeparator(text[end - 1]))
            {
                end--;
            }

            return end;
        }

        private TextLine Build(Paragraph paragraph, int start, int end, bool emergency)
        {
            int runEnd = SeparatorStart(start, end);
            int contentEnd = ContentEnd(paragraph, start, end);
            Item[] items = paragraph.Items;
            _runs.Clear();
            double x = 0;
            double content = 0;
            if (runEnd > start)
            {
                int offset = paragraph.Range.Start;
                foreach (BidiRun visual in paragraph.Bidi.GetVisualRuns(start - offset, runEnd - start))
                {
                    int runStart = offset + visual.Start;
                    int runStop = runStart + visual.Length;
                    int first = FindItem(items, runStart);
                    int last = FindItem(items, runStop - 1);
                    for (int k = 0; k <= last - first; k++)
                    {
                        Item item = items[visual.IsRightToLeft ? last - k : first + k];
                        int pieceStart = Math.Max(runStart, item.Start);
                        int pieceEnd = Math.Min(runStop, item.End);
                        GlyphRun glyphs = item.Piece(text, pieceStart, pieceEnd, budget, cancellationToken);
                        budget.SpendOperations(glyphs.Glyphs.Length + 1);
                        double advance = 0;
                        foreach (ShapedGlyph glyph in glyphs.Glyphs.Span)
                        {
                            double scaled = glyph.XAdvance * (double)item.Scale;
                            advance += scaled;
                            if (glyph.Cluster < contentEnd)
                            {
                                content += scaled;
                            }
                        }

                        _runs.Add(new LineRun(glyphs, visual.Level, item.Style.Size, (float)x, (float)advance));
                        x += advance;
                    }
                }
            }

            float ascent = 0;
            float descent = 0;
            for (int i = FindItem(items, start); i < items.Length && items[i].Start < end; i++)
            {
                FontMetrics metrics = items[i].Font.Instance.Metrics;
                ascent = Math.Max(ascent, metrics.Ascender * items[i].Scale);
                descent = Math.Max(descent, -metrics.Descender * items[i].Scale);
            }

            return new TextLine(start, end - start, (float)content, ascent, descent, [.. _runs], emergency);
        }
    }
}
