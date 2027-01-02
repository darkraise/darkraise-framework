using System.Buffers.Binary;
using Darkraise.Graphics;
using Darkraise.Graphics.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Darkraise.Layout.Text;
using Darkraise.Text.FontCollections;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;

namespace Darkraise.Documents.Rendering;

/// <summary>
/// Measures the text of a page with the fonts of a <see cref="FontCollection"/>, on any system: with kerning, ligatures and the
/// letter forms of every script the shaper knows, and with other fonts for the characters a font lacks.
/// </summary>
/// <remarks>
/// A run without a <see cref="TextRunContext"/> is a paragraph from left to right of its own, in which words from right to left
/// have their order; one with a context has one direction from end to end. Not thread-safe.
/// </remarks>
public sealed class ShapedTextMeasurer : ITextMeasurer
{
    // What a font without a bold or an italic face is changed by, in ems, as for the text of SVG files.
    private const double MadeBold = 1 / 24.0;
    private const double MadeSlant = 0.2;
    private const string LastFamily = "serif";

    private readonly FontCollection _fonts;
    private readonly string? _language;
    private readonly CancellationToken _cancellationToken;
    private readonly Dictionary<FontQuery, int> _handles = [];
    private readonly List<Entry> _entries = [];
    private readonly Dictionary<FontMatch, PageFont?> _loaded = [];
    private readonly Dictionary<(string Family, int Weight, bool IsItalic), IReadOnlyList<PageFont>> _own = [];
    private readonly Dictionary<string, List<OwnFont>> _ownFamilies = new(StringComparer.OrdinalIgnoreCase);

    bool ITextMeasurer.ShapesVertically => true;

    /// <summary>Creates a measurer.</summary>
    /// <param name="fonts">The fonts; null for the system's.</param>
    /// <param name="language">The text's language as a BCP 47 tag, which picks letter forms and Chinese, Japanese or Korean fonts.</param>
    /// <param name="cancellationToken">Stops the reading of fonts and the shaping.</param>
    public ShapedTextMeasurer(
        FontCollection? fonts = null,
        string? language = null,
        CancellationToken cancellationToken = default
    )
    {
        _fonts = fonts ?? FontCollection.System;
        _language = language is { Length: > 0 and <= 64 } ? language : null;
        _cancellationToken = cancellationToken;
    }

    // One font query: its fonts in order, and those found for the characters none of them has.
    private sealed record Entry(FontQuery Query, FontRequest Request, float Size, IReadOnlyList<PageFont> Fonts)
    {
        internal Dictionary<int, PageFont> Others { get; } = [];
    }

    private sealed record OwnFont(int Lightest, int Heaviest, bool IsItalic, FontFace Face);

    /// <summary>Adds a font of the document's own, which goes before the collection's fonts of that family.</summary>
    internal void AddFont(string family, int lightest, int heaviest, bool isItalic, FontFace face)
    {
        if (!_ownFamilies.TryGetValue(family, out List<OwnFont>? fonts))
            _ownFamilies[family] = fonts = [];
        fonts.Add(new OwnFont(lightest, heaviest, isItalic, face));
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">No font of the collection can be read.</exception>
    public FontHandle ResolveFont(FontQuery query)
    {
        if (_handles.TryGetValue(query, out int handle))
            return new FontHandle(handle);
        float weight = float.IsFinite(query.Weight) ? Math.Clamp(query.Weight, 1, 1000) : 400;
        var request = new FontRequest((int)MathF.Round(weight), IsItalic: query.Slant != FontSlant.Normal);
        var fonts = new List<PageFont>();
        foreach (string family in query.Families ?? [])
        {
            IReadOnlyList<PageFont> own = OwnFontsOf(family, request);
            foreach (PageFont one in own)
                Add(one);
            if (own.Count == 0 && IsKnown(family) && _fonts.Match(family, request) is { } match)
                Add(Load(match));
        }

        if (fonts.Count == 0 && _fonts.Match(LastFamily, request) is { } last)
            Add(Load(last));
        if (fonts.Count == 0)
            Add(
                _fonts
                    .Fonts.Select(font => _fonts.Match(font.Family, request))
                    .OfType<FontMatch>()
                    .Select(Load)
                    .FirstOrDefault(font => font is not null)
            );
        if (fonts.Count == 0)
            throw new InvalidOperationException("There is no font to set the text in.");
        handle = _entries.Count;
        _entries.Add(new Entry(query, request, float.IsFinite(query.Size) ? Math.Max(0, query.Size) : 0, fonts));
        _handles[query] = handle;
        return new FontHandle(handle);

        void Add(PageFont? font)
        {
            if (font is not null && !fonts.Contains(font))
                fonts.Add(font);
        }
    }

    /// <inheritdoc/>
    public FontLineMetrics GetMetrics(FontHandle font)
    {
        Entry entry = EntryOf(font);
        return entry.Fonts[0].GetMetrics(entry.Size);
    }

    /// <inheritdoc/>
    public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics) =>
        MeasureRun(font, text, null, caretOffsets, out metrics);

    /// <inheritdoc/>
    public void MeasureRun(
        FontHandle font,
        ReadOnlySpan<char> text,
        TextRunContext? context,
        Span<float> caretOffsets,
        out FontLineMetrics metrics
    )
    {
        if (caretOffsets.Length < text.Length + 1)
            throw new ArgumentException("The span is shorter than the text plus one.", nameof(caretOffsets));
        Entry entry = EntryOf(font);
        metrics = entry.Fonts[0].GetMetrics(entry.Size);
        Span<float> carets = caretOffsets[..(text.Length + 1)];
        carets.Clear();
        if (text.IsEmpty || entry.Size == 0)
            return;
        // First how far each cluster advances, at its first unit; then where each unit starts. A unit inside a cluster has the
        // cluster's start.
        carets.Fill(float.NaN);
        foreach (GlyphRun run in Shape(entry, text.ToString(), context).Select(piece => piece.Run))
        {
            bool isDown = run.Direction == ShapingDirection.TopToBottom;
            // As in Chrome, in whole hundredths of a pixel: a column of 28em holds 28 letters at a size of 14pt too.
            float size = isDown && run.Font.Face.HasVerticalMetrics ? MathF.Floor(entry.Size * 100) / 100 : entry.Size;
            float scale = size / run.Font.Face.UnitsPerEm;
            foreach (ShapedGlyph glyph in run.Glyphs.Span)
                carets[glyph.Cluster] =
                    (float.IsNaN(carets[glyph.Cluster]) ? 0 : carets[glyph.Cluster])
                    + (isDown ? -glyph.YAdvance : glyph.XAdvance) * scale;
        }

        double x = 0,
            start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            float advance = carets[i];
            if (!float.IsNaN(advance))
            {
                start = x;
                x += advance;
            }
            else if (text[i] < ' ')
            {
                // Without a glyph of its own it is in the cluster of what is before it, whose room is not its own.
                start = x;
            }

            carets[i] = (float)start;
        }

        carets[text.Length] = (float)x;
    }

    /// <inheritdoc/>
    public bool TryWriteOutline(FontHandle font, string text, IReadOnlyList<float> advances, IGlyphOutlineSink sink) =>
        TryWriteOutline(font, text, null, advances, sink);

    /// <inheritdoc/>
    public bool TryWriteOutline(
        FontHandle font,
        string text,
        TextRunContext? context,
        IReadOnlyList<float> advances,
        IGlyphOutlineSink sink
    )
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(advances);
        ArgumentNullException.ThrowIfNull(sink);
        foreach (PlacedRun placed in Place(font, text, context, advances))
        {
            double scale = placed.Size / placed.Font.UnitsPerEm,
                x = placed.X;
            bool isDown = placed.Run.Direction == ShapingDirection.TopToBottom;
            foreach (ShapedGlyph glyph in placed.Run.Glyphs.Span)
            {
                WriteOutline(
                    placed.Font.Painter.GetOutline(glyph.GlyphId, _cancellationToken),
                    isDown
                        ? new Matrix3x2D(
                            0,
                            placed.Size,
                            -placed.Size,
                            0,
                            x - glyph.YOffset * scale,
                            placed.Across - glyph.XOffset * scale
                        )
                        : new Matrix3x2D(placed.Size, 0, 0, placed.Size, x + glyph.XOffset * scale, -glyph.YOffset * scale),
                    sink
                );
                x += (isDown ? -glyph.YAdvance : glyph.XAdvance) * scale;
            }
        }

        return true;
    }

    /// <summary>
    /// The glyphs of a run from left to right, each cluster as wide as the layout made its characters. What that adds is to
    /// the right of the cluster, as in Chrome, in a run from right to left too. Upright letters follow each other downwards, and
    /// what the layout adds is below them.
    /// </summary>
    internal IReadOnlyList<PlacedRun> Place(FontHandle font, string text, TextRunContext? context, IReadOnlyList<float> advances)
    {
        Entry entry = EntryOf(font);
        if (text.Length == 0 || entry.Size == 0)
            return [];
        var placed = new List<PlacedRun>();
        double across = context is { IsUpright: true } ? entry.Fonts[0].GetMiddle(entry.Size) : 0;
        double x = 0;
        foreach ((GlyphRun run, PageFont used) in Shape(entry, text, context))
        {
            double scale = entry.Size / used.UnitsPerEm;
            ShapedGlyph[] glyphs = run.Glyphs.ToArray();
            bool isDown = run.Direction == ShapingDirection.TopToBottom;
            double left = x;
            // The ends of the clusters, in the order of the text.
            int[] starts = [.. glyphs.Select(glyph => glyph.Cluster).Distinct().Order(), run.Start + run.Length];
            for (int i = 0; i < glyphs.Length; )
            {
                int cluster = glyphs[i].Cluster,
                    next = i;
                double shaped = 0;
                for (; next < glyphs.Length && glyphs[next].Cluster == cluster; next++)
                    shaped += isDown ? -glyphs[next].YAdvance : glyphs[next].XAdvance;
                double wanted = 0;
                for (int unit = cluster; unit < starts[Array.BinarySearch(starts, cluster) + 1]; unit++)
                    wanted += advances[unit];
                x += wanted;
                ShapedGlyph last = glyphs[next - 1];
                glyphs[next - 1] = isDown
                    ? last with
                    {
                        YAdvance = (float)(last.YAdvance - wanted / scale + shaped),
                    }
                    : last with
                    {
                        XAdvance = (float)(last.XAdvance + wanted / scale - shaped),
                    };
                i = next;
            }

            placed.Add(
                new PlacedRun(
                    new GlyphRun(run.Font, run.Direction, run.Script, run.Start, run.Length, glyphs),
                    used,
                    left,
                    entry.Size,
                    across
                )
            );
        }

        return placed;
    }

    private Entry EntryOf(FontHandle font) =>
        font.Value >= 0 && font.Value < _entries.Count
            ? _entries[font.Value]
            : throw new ArgumentException("The handle is not one this measurer returned.", nameof(font));

    // The runs of a text as they lie from left to right, with the places of its clusters in it.
    private IEnumerable<(GlyphRun Run, PageFont Font)> Shape(Entry entry, string text, TextRunContext? context)
    {
        string shown = WithoutControls(text);
        var styles = new List<TextStyleRun>();
        var fonts = new Dictionary<ShapingFont, PageFont>();
        PageFont? current = null;
        int start = 0;
        foreach (TextRange cluster in Graphemes.Enumerate(shown))
        {
            PageFont font = FontOf(entry, shown.AsSpan(cluster.Start, cluster.Length), current);
            if (font != current && current is not null)
                Close(cluster.Start);
            current = font;
        }

        Close(shown.Length);
        if (context is { IsUpright: true })
            return ShapeUpright(entry, shown, styles, fonts);
        if (context is not null)
            return ShapeWithin(shown, styles, context).Select(run => (run, fonts[run.Font]));
        TextBlock block = TextBlock.Create(shown, styles, BidiDirection.LeftToRight, _cancellationToken);
        return block
            .BreakLines(float.MaxValue, LineOverflow.Overflow, _cancellationToken)
            .SelectMany(line => line.Runs)
            .Select(run => (run.Run, fonts[run.Run.Font]));

        void Close(int end)
        {
            fonts[current!.Shaping] = current;
            styles.Add(new TextStyleRun(start, end - start, current.Fallback, entry.Size, [], _language));
            start = end;
        }
    }

    // The runs of letters that stand one below the other, each letter in its form for vertical text. As in Chrome, one of a font
    // that does not say how high its letters are takes the height of a line, in whole pixels.
    private IEnumerable<(GlyphRun Run, PageFont Font)> ShapeUpright(
        Entry entry,
        string text,
        List<TextStyleRun> styles,
        Dictionary<ShapingFont, PageFont> fonts
    )
    {
        var scripts = new List<ScriptRun>();
        foreach (ScriptRun script in ScriptRuns.Enumerate(text, _cancellationToken))
            scripts.Add(script);
        ShapingBudget budget = ShapingBudget.For(fonts.Keys, text, _cancellationToken);
        int next = 0;
        foreach (TextStyleRun style in styles)
        {
            PageFont font = fonts[style.Fonts.Fonts[0]];
            budget.MetricsFor(font.Shaping).UprightLine = font.GetLine(entry.Size);
            int end = style.Start + style.Length;
            var runs = new List<GlyphRun>();
            for (int start = style.Start; start < end; )
            {
                while (scripts[next].End <= start)
                    next++;
                int stop = Math.Min(end, scripts[next].End);
                runs.Add(
                    TextShaper.ShapeWithin(
                        font.Shaping,
                        text,
                        new TextRange(0, text.Length),
                        start,
                        stop - start,
                        new ShapingOptions
                        {
                            Direction = ShapingDirection.TopToBottom,
                            Script = scripts[next].Script,
                            Language = _language,
                        },
                        [],
                        budget,
                        _cancellationToken
                    )
                );
                start = stop;
            }

            // In one run again: who reads a PDF file does not see from single letters, as Japanese text with its scripts has
            // them, that they run down the page.
            yield return (
                runs is [var only]
                    ? only
                    : new GlyphRun(
                        font.Shaping,
                        ShapingDirection.TopToBottom,
                        runs[0].Script,
                        style.Start,
                        style.Length,
                        [.. runs.SelectMany(run => run.Glyphs.ToArray())]
                    ),
                font
            );
        }
    }

    // The runs of a text of one direction among the characters around it. A character that ends a line for the shaper ends none
    // here: what is behind it stands on the side the text goes on to.
    private IEnumerable<GlyphRun> ShapeWithin(string text, List<TextStyleRun> styles, TextRunContext context)
    {
        int first = context.Before.Length;
        TextBlock block = TextBlock.CreateAtLevel(
            context.Before + text + context.After,
            new TextRange(first, text.Length),
            [.. styles.Select(style => style with { Start = first + style.Start })],
            context.IsRightToLeft ? (byte)1 : (byte)0,
            _cancellationToken
        );
        IEnumerable<TextLine> lines = block.BreakLines(float.MaxValue, LineOverflow.Overflow, _cancellationToken);
        return (context.IsRightToLeft ? lines.Reverse() : lines)
            .SelectMany(line => line.Runs)
            .Select(line =>
            {
                GlyphRun run = line.Run;
                ShapedGlyph[] glyphs = run.Glyphs.ToArray();
                foreach (ref ShapedGlyph glyph in glyphs.AsSpan())
                    glyph = glyph with { Cluster = glyph.Cluster - first };
                return new GlyphRun(run.Font, run.Direction, run.Script, run.Start - first, run.Length, glyphs);
            });
    }

    // A tab or a line's end in the text takes no room of its own: the layout gives it what it has.
    private static string WithoutControls(string text) =>
        text.AsSpan().IndexOfAnyInRange('\0', '\u001F') < 0
            ? text
            : string.Create(
                text.Length,
                text,
                static (span, from) =>
                {
                    for (int i = 0; i < span.Length; i++)
                        span[i] = from[i] < ' ' ? '\u200B' : from[i];
                }
            );

    // The font of a character with its marks: the first of the query's that has it, else one the collection has for it. What
    // needs no glyph stays with what is before it.
    private PageFont FontOf(Entry entry, ReadOnlySpan<char> cluster, PageFont? before)
    {
        int codePoint = -1;
        bool isEmoji = false;
        for (int i = 0; i < cluster.Length; )
        {
            int found = Utf16.Read(cluster, i, out int width);
            i += width;
            isEmoji |= found == 0xFE0F;
            if (codePoint < 0 && !UnicodeFunctions.IsDefaultIgnorable(found))
                codePoint = found;
        }

        if (codePoint < 0)
            return before ?? entry.Fonts[0];
        if (!isEmoji)
            foreach (PageFont font in entry.Fonts)
                if (font.Shaping.HasGlyph(codePoint))
                    return font;
        int key = isEmoji ? ~codePoint : codePoint;
        if (entry.Others.TryGetValue(key, out PageFont? other))
            return other;
        string family = entry.Query.Families?.FirstOrDefault(IsKnown) ?? LastFamily,
            text = char.ConvertFromUtf32(codePoint is >= 0xD800 and <= 0xDFFF ? 0xFFFD : codePoint) + (isEmoji ? "\uFE0F" : "");
        other =
            _fonts
                .MatchText(text, family, entry.Request, _language, _cancellationToken)
                .Reverse()
                .Select(Load)
                .FirstOrDefault(font => font?.Shaping.HasGlyph(codePoint) == true)
            ?? entry.Fonts[0];
        return entry.Others[key] = other;
    }

    private bool IsKnown(string family) => _fonts.Contains(family) || FamilyNames.HasStandIns(family);

    private PageFont? Load(FontMatch match)
    {
        if (_loaded.TryGetValue(match, out PageFont? font))
            return font;
        try
        {
            font = new PageFont(match.Load(_cancellationToken), StyleOf(match.NeedsBold, match.NeedsSlant), _cancellationToken);
        }
        catch (Exception e) when (e is FileFormatException or IOException or UnauthorizedAccessException)
        {
            font = null;
        }

        return _loaded[match] = font;
    }

    // The faces nearest to a request, the last first. A document may give one in parts, each with some of the letters.
    private IReadOnlyList<PageFont> OwnFontsOf(string family, FontRequest request)
    {
        if (!_ownFamilies.TryGetValue(family, out List<OwnFont>? fonts))
            return [];
        (string, int, bool) key = (family, request.Weight, request.IsItalic);
        if (_own.TryGetValue(key, out IReadOnlyList<PageFont>? known))
            return known;
        (int, int) best = fonts.Min(DistanceTo);
        return _own[key] = [.. fonts.Where(font => DistanceTo(font) == best).Reverse().Select(Create).OfType<PageFont>()];

        (int, int) DistanceTo(OwnFont font) =>
            (
                font.IsItalic == request.IsItalic ? 0 : 1,
                Math.Abs(request.Weight - Math.Clamp(request.Weight, font.Lightest, font.Heaviest))
            );

        PageFont? Create(OwnFont font) => CreateOwn(font, request);
    }

    private PageFont? CreateOwn(OwnFont nearest, FontRequest request)
    {
        int weight = Math.Clamp(request.Weight, nearest.Lightest, nearest.Heaviest);
        try
        {
            FontInstance instance = nearest.Face.Axes.Any(axis => axis.Tag == "wght")
                ? nearest.Face.CreateInstance(new FontVariation("wght", weight))
                : nearest.Face.DefaultInstance;
            return new PageFont(
                instance,
                StyleOf(request.Weight >= 600 && weight < 600, request.IsItalic && !nearest.IsItalic),
                _cancellationToken
            );
        }
        catch (FileFormatException)
        {
            return null;
        }
    }

    private static GlyphStyle StyleOf(bool isMadeBold, bool isMadeSlanted) =>
        new() { Embolden = isMadeBold ? MadeBold : 0, Slant = isMadeSlanted ? MadeSlant : 0 };

    private static void WriteOutline(GraphicsPath path, Matrix3x2D place, IGlyphOutlineSink sink)
    {
        ReadOnlySpan<PointD> points = path.Points;
        int at = 0;
        foreach (PathVerb verb in path.Verbs)
        {
            switch (verb)
            {
                case PathVerb.Move:
                    (float mx, float my) = Next(points);
                    sink.MoveTo(mx, my);
                    break;
                case PathVerb.Line:
                    (float lx, float ly) = Next(points);
                    sink.LineTo(lx, ly);
                    break;
                case PathVerb.Quadratic:
                    (float qx, float qy) = Next(points);
                    (float qex, float qey) = Next(points);
                    sink.QuadraticTo(qx, qy, qex, qey);
                    break;
                case PathVerb.Cubic:
                    (float ax, float ay) = Next(points);
                    (float bx, float by) = Next(points);
                    (float ex, float ey) = Next(points);
                    sink.CubicTo(ax, ay, bx, by, ex, ey);
                    break;
                case PathVerb.Close:
                    sink.Close();
                    break;
            }
        }

        (float X, float Y) Next(ReadOnlySpan<PointD> all)
        {
            PointD point = place.Transform(all[at++]);
            return ((float)point.X, (float)point.Y);
        }
    }

    /// <summary>A font ready to measure and draw with.</summary>
    internal sealed class PageFont
    {
        private readonly float _average;
        private readonly float _xHeight;
        private readonly float _zero;

        internal PageFont(FontInstance instance, GlyphStyle style, CancellationToken cancellationToken)
        {
            Shaping = ShapingFont.Create(instance, cancellationToken: cancellationToken);
            Fallback = new FontFallback([Shaping]);
            Style = style;
            Painter = new GlyphPainter(instance, style);
            Plain = style == GlyphStyle.Regular ? Painter : new GlyphPainter(instance);
            UnitsPerEm = instance.Face.UnitsPerEm;
            FontMetrics metrics = instance.Metrics;
            _xHeight = metrics.XHeight is { } height and > 0 ? height : metrics.Ascender / 2f;
            _zero = AdvanceOf('0');
            short average =
                instance.Face.TryGetTable("OS/2", out ReadOnlyMemory<byte> table) && table.Length >= 4
                    ? BinaryPrimitives.ReadInt16BigEndian(table.Span[2..])
                    : (short)0;
            _average = average != 0 ? average : AdvanceOf('x');
        }

        internal ShapingFont Shaping { get; }

        internal FontFallback Fallback { get; }

        internal GlyphStyle Style { get; }

        internal GlyphPainter Painter { get; }

        /// <summary>The glyphs as the font has them, without the style.</summary>
        internal GlyphPainter Plain { get; }

        internal double UnitsPerEm { get; }

        internal FontLineMetrics GetMetrics(float size)
        {
            float scale = (float)(size / UnitsPerEm);
            FontMetrics metrics = Shaping.Instance.Metrics;
            float em = (float)UnitsPerEm;
            return new FontLineMetrics
            {
                Ascent = metrics.Ascender * scale,
                Descent = -metrics.Descender * scale,
                LineGap = metrics.LineGap * scale,
                XHeight = _xHeight * scale,
                ZeroAdvance = _zero * scale,
                AverageAdvance = _average * scale,
                MaxAdvance = (Shaping.Face.Bounds.XMax - Shaping.Face.Bounds.XMin) * scale,
                UnderlineOffset = -(metrics.UnderlinePosition ?? -em / 10) * scale,
                UnderlineThickness = (metrics.UnderlineThickness ?? em / 20) * scale,
                StrikeoutOffset = (metrics.StrikeoutPosition ?? _xHeight / 2) * scale,
                StrikeoutThickness = (metrics.StrikeoutThickness ?? em / 20) * scale,
            };
        }

        /// <summary>How far letters reach over and, below zero, under the baseline: whole pixels at a size, in font units.</summary>
        internal (float Ascender, float Descender) GetLine(float size)
        {
            (float ascent, float descent) = WholeOf(size);
            float units = (float)UnitsPerEm / size;
            return (ascent * units, -descent * units);
        }

        /// <summary>How far below the baseline the middle of the letters is, on which upright ones stand: mostly above it.</summary>
        internal double GetMiddle(float size)
        {
            (float ascent, float descent) = WholeOf(size);
            return Math.Ceiling((ascent + descent) / 2) - ascent;
        }

        private (float Ascent, float Descent) WholeOf(float size)
        {
            FontLineMetrics metrics = GetMetrics(size);
            return (Whole(metrics.Ascent), Whole(metrics.Descent));
        }

        private static float Whole(float length) => MathF.Floor(length + 0.5f);

        private float AdvanceOf(int codePoint) =>
            Shaping.Face.CharacterMap is { } map && map.TryGetGlyph(codePoint, out ushort glyph)
                ? Shaping.Instance.GetAdvanceWidth(glyph)
                : (float)UnitsPerEm / 2;
    }

    /// <summary>
    /// Glyphs on one baseline, from <paramref name="X"/> on. Those of a run from top to bottom stand upright on a line of their
    /// own, <paramref name="Across"/> below the baseline where the line of text is laid out from left to right.
    /// </summary>
    internal readonly record struct PlacedRun(GlyphRun Run, PageFont Font, double X, float Size, double Across = 0);
}
