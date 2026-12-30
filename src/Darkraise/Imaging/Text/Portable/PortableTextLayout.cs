using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Graphics;
using Darkraise.Graphics.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Tiles;
using Darkraise.Text.FontCollections;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;

namespace Darkraise.Imaging.Text.Portable;

internal sealed class PortableTextLayout : ITextLayout
{
    private const double PointsPerInch = 72;

    // Where the baseline lies in a line of a set height, as DirectWrite has it.
    private const double Baseline = 0.8;

    // What a font without a bold or an italic face is changed by.
    private const double MadeBold = 1 / 24.0;
    private const double MadeSlant = 0.2;

    private readonly TextContent _content;
    private readonly Dictionary<ShapingFont, FontMatch> _matches = [];
    private readonly Dictionary<ShapingFont, GlyphPainter> _painters = [];
    private readonly List<Line> _lines = [];
    private readonly List<Drawn> _drawn = [];
    private readonly int[] _graphemes;
    private bool _disposed;

    internal PortableTextLayout(TextContent content, double ppi, FontCollection fonts, Func<FontMatch, ShapingFont> ready)
    {
        _content = content;
        string text = Printable(content.Text);
        List<TextSegment> segments = TextSegment.Of(content);
        var runs = new List<TextStyleRun>(segments.Count);
        foreach (TextSegment segment in segments)
        {
            ReadOnlySpan<char> part = text.AsSpan(segment.Start, segment.End - segment.Start);
            runs.Add(
                new TextStyleRun(segment.Start, part.Length, Fonts(segment, part.ToString()), Size(segment.SizePt), [], null)
            );
        }

        var bounds = new List<int>();
        foreach (TextRange grapheme in Graphemes.Enumerate(text))
            bounds.Add(grapheme.Start);
        bounds.Add(text.Length);
        _graphemes = [.. bounds];

        bool isParagraph = content.Kind == TextKind.Paragraph;
        double box = isParagraph ? Math.Max(content.BoxSize.Width, 0) : 0;
        IReadOnlyList<TextLine> lines =
            text.Length == 0
                ? []
                : TextBlock
                    .Create(text, runs, BidiDirection.LeftToRight)
                    .BreakLines(isParagraph ? (float)box : float.PositiveInfinity);
        double y = 0;
        foreach (TextLine line in lines)
            y += Add(line, segments, y, box);
        // The caret after the last line break, or in an empty text, stands on a line of its own.
        if (text.Length == 0 || IsBreak(text[^1]))
        {
            TextSegment style = segments.Count > 0 ? segments[^1] : Whole();
            ShapingFont font = Fonts(style, "").Fonts[0];
            (double ascent, double height) = Measure(font, Size(style.SizePt));
            (ascent, height) = SetHeight(ascent, height);
            _lines.Add(new Line(text.Length, text.Length, y, height, Offset(box, 0), 0, []));
        }

        FontFallback Fonts(TextSegment segment, string part)
        {
            FontRequest request = PortableFontCatalog.Request(segment.Weight, segment.Style);
            IReadOnlyList<FontMatch> matches = fonts.MatchText(part, segment.FontFamily, request);
            if (matches.Count == 0)
                throw new TextBackendUnavailableException("Text needs a font, and none is installed or given.");
            var loaded = new List<ShapingFont>(matches.Count);
            foreach (FontMatch match in matches)
            {
                ShapingFont font = ready(match);
                _matches[font] = match;
                loaded.Add(font);
            }

            return new FontFallback(loaded);
        }

        TextSegment Whole() =>
            new(0, 0, content.Style.FontFamily, content.Style.Weight, content.Style.Style, content.Style.SizePt, default);

        float Size(double points) => (float)(points * ppi / PointsPerInch);

        (double Ascent, double Height) SetHeight(double ascent, double height)
        {
            if (content.Style.LineHeightFactor is not { } factor)
                return (ascent, height);
            double set = Size(content.Style.SizePt) * factor;
            return (set * Baseline, set);
        }

        // The line's height.
        double Add(TextLine line, List<TextSegment> styles, double top, double width)
        {
            double ascent = line.Ascent,
                height = line.Ascent + line.Descent;
            foreach (LineRun run in line.Runs)
            {
                (double own, double all) = Measure(run.Run.Font, run.Size);
                height = Math.Max(height, ascent + all - own);
            }

            if (line.Runs.Count == 0)
            {
                TextStyleRun style = runs.Find(run => line.Start < run.End)!;
                (ascent, height) = Measure(style.Fonts.Fonts[0], style.Size);
            }

            (ascent, height) = SetHeight(ascent, height);
            int end = line.Start + line.Length,
                visible = end;
            while (visible > line.Start && IsBreak(text[visible - 1]))
                visible--;
            // The last line of a paragraph is not stretched.
            bool isStretched = content.Style.Alignment == TextAlignment.Justify && visible == end && end < text.Length;
            int spaces = isStretched ? Spaces(line, visible) : 0;
            double extra = spaces > 0 ? Math.Max(width - line.Width, 0) / spaces : 0;
            double left = Offset(width, line.Width);
            var cells = new List<Cell>();
            double shift = left;
            int shown = ContentEnd(line.Start, visible);
            foreach (LineRun run in line.Runs)
                Place(run, styles, top + ascent, extra, shown, cells, ref shift);
            _lines.Add(new Line(line.Start, visible, top, height, left, line.Width + (extra * spaces), [.. cells]));
            return height;
        }

        double Offset(double width, double used) =>
            content.Style.Alignment switch
            {
                TextAlignment.Center => (width - used) / 2,
                TextAlignment.Right => width - used,
                _ => 0,
            };

        int ContentEnd(int start, int end)
        {
            while (end > start && char.IsWhiteSpace(text[end - 1]))
                end--;
            return end;
        }

        int Spaces(TextLine line, int visible) =>
            text.AsSpan(line.Start, ContentEnd(line.Start, visible) - line.Start).Count(' ');

        void Place(
            LineRun line,
            List<TextSegment> styles,
            double baseline,
            double extra,
            int contentEnd,
            List<Cell> cells,
            ref double shift
        )
        {
            GlyphRun run = line.Run;
            ReadOnlySpan<ShapedGlyph> glyphs = run.Glyphs.Span;
            double unit = (double)line.Size / run.Font.Face.UnitsPerEm,
                pen = line.X + shift;
            bool isRightToLeft = run.Direction == ShapingDirection.RightToLeft;
            var placed = new PlacedGlyph[glyphs.Length];
            // The end of a cluster is the start of the next in the text: after it, or before it from right to left.
            for (int first = 0; first < glyphs.Length; )
            {
                int next = first + 1;
                while (next < glyphs.Length && glyphs[next].Cluster == glyphs[first].Cluster)
                    next++;
                int start = glyphs[first].Cluster,
                    after = isRightToLeft ? first - 1 : next;
                int end = after >= 0 && after < glyphs.Length ? glyphs[after].Cluster : run.Start + run.Length;
                double from = pen;
                for (int i = first; i < next; i++)
                {
                    placed[i] = new PlacedGlyph(
                        glyphs[i].GlyphId,
                        new PointD(pen + (glyphs[i].XOffset * unit), baseline - (glyphs[i].YOffset * unit))
                    );
                    pen += glyphs[i].XAdvance * unit;
                }

                if (extra > 0 && start < contentEnd && text[start] == ' ')
                {
                    pen += extra;
                    shift += extra;
                }

                AddCells(cells, start, end, from, pen, isRightToLeft);
                first = next;
            }

            ColorRgba color = styles.Find(style => run.Start >= style.Start && run.Start < style.End).Color;
            _drawn.Add(new Drawn(run.Font, line.Size, new SolidPaint(color), placed));
        }
    }

    public RectD Metrics
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            double left = _lines.Min(line => line.X),
                right = _lines.Max(line => line.X + line.Width);
            return new RectD(left, 0, right - left, _lines[^1].Y + _lines[^1].Height);
        }
    }

    public ImmutableArray<int> ClusterBoundaries()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return ImmutableArray.Create(_graphemes);
    }

    public int HitTestPoint(float x, float y)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int index = _lines.FindIndex(candidate => y < candidate.Y + candidate.Height);
        Line line = _lines[index < 0 ? ^1 : index];
        foreach (Cell cell in line.Cells)
        {
            if (x < cell.X + cell.Width)
                return x < cell.X + (cell.Width / 2) == cell.IsRightToLeft ? cell.End : cell.Start;
        }

        return line.Cells.Length == 0 ? line.Start
            : line.Cells[^1].IsRightToLeft ? line.Cells[^1].Start
            : line.Cells[^1].End;
    }

    public TextCaretMetrics HitTestTextPosition(int position)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        position = Math.Clamp(position, 0, _content.Text.Length);
        Line line = _lines[Math.Max(_lines.FindLastIndex(candidate => candidate.Start <= position), 0)];
        return new TextCaretMetrics((float)CaretX(line, position), (float)line.Y, (float)line.Height);
    }

    public ImmutableArray<RectD> HitTestTextRange(int start, int length)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        long end = (long)start + length;
        var rectangles = ImmutableArray.CreateBuilder<RectD>();
        foreach (Line line in _lines)
        {
            double? from = null;
            double to = 0;
            foreach (Cell cell in line.Cells)
            {
                if (cell.Start < end && cell.End > start)
                {
                    from ??= cell.X;
                    to = cell.X + cell.Width;
                }
                else
                {
                    Close(line, from, to);
                    from = null;
                }
            }

            Close(line, from, to);
        }

        return rectangles.ToImmutable();

        void Close(Line line, double? from, double to)
        {
            if (from is { } left)
                rectangles.Add(new RectD(left, line.Y, to - left, line.Height));
        }
    }

    public void Rasterize(in ContentRasterRequest request)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        request.Ct.ThrowIfCancellationRequested();
        RectI region = request.Region;
        if (region.IsEmpty)
            return;
        TileFormat format = request.Target.Format;
        using PixelBuffer pixels = Draw(region, request.Scale, format, request.Ct);
        int bytes = format.Depth == PixelDepth.Unorm16 ? 8 : 4;
        const int Side = TileFormat.TileSize;
        foreach (TileIndex tile in TileMath.TilesCovering(region))
        {
            Span<byte> target = request.Target.GetTileSpan(tile);
            int tileX = tile.X * Side,
                tileY = tile.Y * Side;
            int left = Math.Max(region.X, tileX),
                right = Math.Min(region.Right, tileX + Side);
            for (int y = Math.Max(region.Y, tileY); y < Math.Min(region.Bottom, tileY + Side); y++)
            {
                pixels
                    .GetRow(0, y - region.Y)
                    .Slice((left - region.X) * bytes, (right - left) * bytes)
                    .CopyTo(target[((((y - tileY) * Side) + left - tileX) * bytes)..]);
            }
        }
    }

    public void RasterizeToBuffer(RectI region, double scale, Span<byte> dest, TileFormat format, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ct.ThrowIfCancellationRequested();
        if (region.IsEmpty)
            return;
        using PixelBuffer pixels = Draw(region, scale, format, ct);
        int bytes = region.Width * (format.Depth == PixelDepth.Unorm16 ? 8 : 4);
        for (int y = 0; y < region.Height; y++)
            pixels.GetRow(0, y)[..bytes].CopyTo(dest[(y * bytes)..]);
    }

    public void Dispose()
    {
        _disposed = true;
        _painters.Clear();
    }

    private PixelBuffer Draw(RectI region, double scale, TileFormat format, CancellationToken cancellationToken)
    {
        PixelBuffer pixels = PixelBuffer.Allocate(
            region.Width,
            region.Height,
            format.Depth == PixelDepth.Unorm16 ? PixelFormat.Bgra16 : PixelFormat.Bgra8
        );
        try
        {
            var canvas = new Canvas(pixels, new PointI(region.X, region.Y), cancellationToken: cancellationToken);
            canvas.Transform(Matrix3x2D.Scale(scale, scale) * _content.Transform);
            canvas.Transform(new Matrix3x2D(1, 0, 0, 1, _content.Anchor.X, _content.Anchor.Y));
            foreach (Drawn run in _drawn)
                Painter(run.Font).Draw(canvas, run.Glyphs, run.Size, run.Paint, cancellationToken);
            return pixels;
        }
        catch
        {
            pixels.Dispose();
            throw;
        }
    }

    private GlyphPainter Painter(ShapingFont font)
    {
        if (_painters.TryGetValue(font, out GlyphPainter? painter))
            return painter;
        FontMatch match = _matches[font];
        var style = new GlyphStyle { Embolden = match.NeedsBold ? MadeBold : 0, Slant = match.NeedsSlant ? MadeSlant : 0 };
        painter = new GlyphPainter(font.Instance, style);
        _painters.Add(font, painter);
        return painter;
    }

    // Before the character at the position, else after the one before it, else where the line starts.
    private static double CaretX(Line line, int position)
    {
        Cell? before = null;
        foreach (Cell cell in line.Cells)
        {
            if (cell.Start <= position && position < cell.End)
                return cell.IsRightToLeft ? cell.X + cell.Width : cell.X;
            if (cell.End <= position && (before is null || cell.End > before.Value.End))
                before = cell;
        }

        return before is not { } last ? line.X
            : last.IsRightToLeft ? last.X
            : last.X + last.Width;
    }

    // A cluster of several characters, such as a ligature, shares its width out among them.
    private void AddCells(List<Cell> cells, int start, int end, double from, double to, bool isRightToLeft)
    {
        int first = Array.BinarySearch(_graphemes, start),
            last = Array.BinarySearch(_graphemes, end);
        first = first < 0 ? ~first - 1 : first;
        last = last < 0 ? ~last : last;
        int count = Math.Max(last - first, 1);
        double each = (to - from) / count;
        for (int i = 0; i < count; i++)
        {
            int at = first + (isRightToLeft ? count - 1 - i : i);
            cells.Add(
                new Cell(
                    _graphemes[at],
                    _graphemes[Math.Min(at + 1, _graphemes.Length - 1)],
                    from + (i * each),
                    each,
                    isRightToLeft
                )
            );
        }
    }

    private static (double Ascent, double Height) Measure(ShapingFont font, double size)
    {
        FontMetrics metrics = font.Instance.Metrics;
        double unit = size / font.Face.UnitsPerEm;
        return (metrics.Ascender * unit, (metrics.Ascender - metrics.Descender + Math.Max(metrics.LineGap, 0)) * unit);
    }

    private static bool IsBreak(char character) => character is '\n' or '\r' or '\v' or '\f' or '\u0085' or '\u2028' or '\u2029';

    // Control characters have no glyphs: a tab is a space, and the others are nothing.
    private static string Printable(string text) =>
        text.AsSpan().IndexOfAnyInRange('\0', '\u001F') < 0
            ? text
            : string.Create(
                text.Length,
                text,
                static (target, source) =>
                {
                    for (int i = 0; i < source.Length; i++)
                    {
                        target[i] = source[i] switch
                        {
                            '\t' => ' ',
                            < ' ' and var control when !IsBreak(control) => '\u200B',
                            var other => other,
                        };
                    }
                }
            );

    // A grapheme cluster on a line.
    private readonly record struct Cell(int Start, int End, double X, double Width, bool IsRightToLeft);

    // End leaves the line break out.
    private readonly record struct Line(int Start, int End, double Y, double Height, double X, double Width, Cell[] Cells);

    private readonly record struct Drawn(ShapingFont Font, double Size, Paint Paint, PlacedGlyph[] Glyphs);
}
