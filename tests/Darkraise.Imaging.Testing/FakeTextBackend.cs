using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Text;
using EngineRectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Testing;

/// <summary>
/// A text backend without a font: every grapheme cluster is one filled box, <see cref="BoxWidthEm"/> em wide and
/// <see cref="AscentEm"/> em tall at the top of its line; a space advances <see cref="SpaceWidthEm"/> em without
/// ink; clusters advance left to right and a line break starts the next line. The same content gives the same
/// pixels on every CPU and OS, which is what the portable tests need from a text backend.
/// </summary>
public sealed class FakeTextBackend : ITextBackend
{
    public const double BoxWidthEm = 0.6;
    public const double SpaceWidthEm = 0.3;
    public const double AscentEm = 0.8;

    public static FakeTextBackend Instance { get; } = new();

    public ITextLayout CreateLayout(TextContent content, double ppi)
    {
        ArgumentNullException.ThrowIfNull(content);
        return new FakeTextLayout(content, ppi);
    }
}

internal sealed class FakeTextLayout : ITextLayout
{
    private const double PointsPerInch = 72.0;

    // A cluster's box in layout space: Width is its advance, Inked is false for whitespace and line breaks.
    private readonly record struct Cluster(
        int Start,
        int Length,
        int Line,
        double X,
        double Width,
        double Em,
        bool Inked,
        ColorRgba Color
    );

    // Start..End is the line's text without its break; Width is where its caret ends.
    private readonly record struct Line(int Start, int End, double Y, double Width);

    private readonly TextContent _content;
    private readonly double _lineHeight;
    private readonly Cluster[] _clusters;
    private readonly Line[] _lines;

    internal FakeTextLayout(TextContent content, double ppi)
    {
        _content = content;
        double baseEm = content.Style.SizePt * ppi / PointsPerInch;
        _lineHeight = baseEm * (content.Style.LineHeightFactor ?? 1.0);
        double wrapAt =
            content.Kind == TextKind.Paragraph && content.BoxSize.Width > 0 ? content.BoxSize.Width : double.PositiveInfinity;

        var clusters = new List<Cluster>();
        var lines = new List<Line>();
        string text = content.Text;
        int lineStart = 0,
            line = 0;
        double x = 0;
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            int start = elements.ElementIndex;
            string element = elements.GetTextElement();
            if (element is "\r\n" or "\n" or "\r")
            {
                clusters.Add(new Cluster(start, element.Length, line, x, 0, baseEm, false, default));
                lines.Add(new Line(lineStart, start, line * _lineHeight, x));
                line++;
                lineStart = start + element.Length;
                x = 0;
                continue;
            }
            double em = SizeAt(start) * ppi / PointsPerInch;
            bool inked = !string.IsNullOrWhiteSpace(element);
            double advance = (inked ? FakeTextBackend.BoxWidthEm : FakeTextBackend.SpaceWidthEm) * em;
            if (x > 0 && x + advance > wrapAt)
            {
                lines.Add(new Line(lineStart, start, line * _lineHeight, x));
                line++;
                lineStart = start;
                x = 0;
            }
            clusters.Add(new Cluster(start, element.Length, line, x, advance, em, inked, ColorAt(start)));
            x += advance;
        }
        lines.Add(new Line(lineStart, text.Length, line * _lineHeight, x));
        _clusters = [.. clusters];
        _lines = [.. lines];
    }

    public RectD Metrics => new(0, 0, _lines.Max(l => l.Width), _lines.Length * _lineHeight);

    public ImmutableArray<int> ClusterBoundaries()
    {
        var bounds = new int[_clusters.Length + 1];
        for (int i = 0; i < _clusters.Length; i++)
            bounds[i] = _clusters[i].Start;
        bounds[^1] = _content.Text.Length;
        return ImmutableArray.Create(bounds);
    }

    public int HitTestPoint(float x, float y)
    {
        int index = Math.Clamp((int)Math.Floor(y / _lineHeight), 0, _lines.Length - 1);
        var line = _lines[index];
        foreach (var c in _clusters)
        {
            if (c.Line != index || c.Width <= 0)
                continue;
            if (x < c.X + c.Width)
                return x < c.X + (c.Width / 2) ? c.Start : c.Start + c.Length;
        }
        return line.End;
    }

    public TextCaretMetrics HitTestTextPosition(int position)
    {
        position = Math.Clamp(position, 0, _content.Text.Length);
        int index = LineIndexAt(position);
        return new TextCaretMetrics((float)CaretX(index, position), (float)_lines[index].Y, (float)_lineHeight);
    }

    public ImmutableArray<RectD> HitTestTextRange(int start, int length)
    {
        int end = start + length;
        var rects = ImmutableArray.CreateBuilder<RectD>();
        for (int index = 0; index < _lines.Length; index++)
        {
            var line = _lines[index];
            int from = Math.Max(start, line.Start);
            int to = Math.Min(end, line.End);
            if (from >= to)
                continue;
            double x0 = CaretX(index, from),
                x1 = CaretX(index, to);
            rects.Add(new RectD(x0, line.Y, x1 - x0, _lineHeight));
        }
        return rects.ToImmutable();
    }

    public void Rasterize(in ContentRasterRequest request)
    {
        request.Ct.ThrowIfCancellationRequested();
        var region = request.Region;
        if (region.IsEmpty)
            return;
        var pixels = Cover(region, request.Scale);
        bool wide = request.Target.Format.Depth == PixelDepth.Unorm16;
        const int ts = TileFormat.TileSize;
        foreach (var tile in TileMath.TilesCovering(region))
        {
            var span = request.Target.GetTileSpan(tile);
            var span16 = wide ? MemoryMarshal.Cast<byte, ushort>(span) : default;
            int tileX0 = tile.X * ts,
                tileY0 = tile.Y * ts;
            int x0 = Math.Max(region.X, tileX0),
                x1 = Math.Min(region.Right, tileX0 + ts);
            int y0 = Math.Max(region.Y, tileY0),
                y1 = Math.Min(region.Bottom, tileY0 + ts);
            for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                var c = pixels[((y - region.Y) * region.Width) + (x - region.X)];
                int i = ((y - tileY0) * ts) + (x - tileX0);
                if (wide)
                    WriteWide(span16, i, c);
                else
                    WriteNarrow(span, i, c);
            }
        }
    }

    public void RasterizeToBuffer(EngineRectI region, double scale, Span<byte> dest, TileFormat format, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (region.IsEmpty)
            return;
        var pixels = Cover(region, scale);
        if (format.Depth == PixelDepth.Unorm16)
        {
            var d16 = MemoryMarshal.Cast<byte, ushort>(dest);
            for (int i = 0; i < pixels.Length; i++)
                WriteWide(d16, i, pixels[i]);
        }
        else
        {
            for (int i = 0; i < pixels.Length; i++)
                WriteNarrow(dest, i, pixels[i]);
        }
    }

    public void Dispose() { }

    // Straight colour where a box covers the pixel centre, transparent elsewhere. Boxes live in layout space;
    // like the DirectWrite backend, a document pixel is (scale × content transform) applied to (anchor + layout
    // point), so the inverse of that maps each pixel centre back into layout space.
    private ColorRgba[] Cover(EngineRectI region, double scale)
    {
        var pixels = new ColorRgba[region.Width * region.Height];
        var forward = Matrix3x2D.Scale(scale, scale) * _content.Transform;
        var inverse = forward.Invert();
        var anchor = _content.Anchor;
        foreach (var c in _clusters)
        {
            if (!c.Inked || c.Color.A == 0)
                continue;
            double left = c.X,
                top = _lines[c.Line].Y,
                right = c.X + c.Width,
                bottom = top + (FakeTextBackend.AscentEm * c.Em);
            var bounds = DocBounds(forward, anchor, left, top, right, bottom);
            int px0 = Math.Max(region.X, (int)Math.Floor(bounds.X)),
                px1 = Math.Min(region.Right, (int)Math.Ceiling(bounds.X + bounds.Width));
            int py0 = Math.Max(region.Y, (int)Math.Floor(bounds.Y)),
                py1 = Math.Min(region.Bottom, (int)Math.Ceiling(bounds.Y + bounds.Height));
            for (int y = py0; y < py1; y++)
            for (int x = px0; x < px1; x++)
            {
                var p = inverse.Transform(new PointD(x + 0.5, y + 0.5));
                double lx = p.X - anchor.X,
                    ly = p.Y - anchor.Y;
                if (lx >= left && lx < right && ly >= top && ly < bottom)
                    pixels[((y - region.Y) * region.Width) + (x - region.X)] = c.Color;
            }
        }
        return pixels;
    }

    private static RectD DocBounds(Matrix3x2D m, PointD anchor, double left, double top, double right, double bottom)
    {
        double minX = double.PositiveInfinity,
            minY = double.PositiveInfinity,
            maxX = double.NegativeInfinity,
            maxY = double.NegativeInfinity;
        foreach (var (x, y) in new[] { (left, top), (right, top), (left, bottom), (right, bottom) })
        {
            var p = m.Transform(new PointD(anchor.X + x, anchor.Y + y));
            minX = Math.Min(minX, p.X);
            minY = Math.Min(minY, p.Y);
            maxX = Math.Max(maxX, p.X);
            maxY = Math.Max(maxY, p.Y);
        }
        return new RectD(minX, minY, maxX - minX, maxY - minY);
    }

    private static void WriteNarrow(Span<byte> dest, int i, ColorRgba c)
    {
        dest[i * 4] = c.B;
        dest[(i * 4) + 1] = c.G;
        dest[(i * 4) + 2] = c.R;
        dest[(i * 4) + 3] = c.A;
    }

    // 16-bit targets take each 8-bit straight sample expanded by ×257, as the engine's own rasterizers do.
    private static void WriteWide(Span<ushort> dest, int i, ColorRgba c)
    {
        dest[i * 4] = (ushort)(c.B * 257);
        dest[(i * 4) + 1] = (ushort)(c.G * 257);
        dest[(i * 4) + 2] = (ushort)(c.R * 257);
        dest[(i * 4) + 3] = (ushort)(c.A * 257);
    }

    // The line holding a caret position; a position inside a two-unit line break belongs to the line it ends.
    private int LineIndexAt(int position)
    {
        for (int i = 0; i < _lines.Length; i++)
            if (position >= _lines[i].Start && position <= _lines[i].End)
                return i;
        int last = 0;
        for (int i = 0; i < _lines.Length; i++)
            if (_lines[i].Start <= position)
                last = i;
        return last;
    }

    private double CaretX(int lineIndex, int position)
    {
        foreach (var c in _clusters)
            if (c.Line == lineIndex && c.Start <= position && position < c.Start + c.Length)
                return c.X;
        return _lines[lineIndex].Width;
    }

    private double SizeAt(int position) => RunAt(position)?.SizePt ?? _content.Style.SizePt;

    private ColorRgba ColorAt(int position) => RunAt(position)?.Color ?? _content.Style.Color;

    private RunStyleOverrides? RunAt(int position)
    {
        foreach (var run in _content.Runs)
            if (run.StartUtf16 <= position && position < run.StartUtf16 + run.LengthUtf16)
                return run.Overrides;
        return null;
    }
}
