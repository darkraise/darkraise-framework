using System.Diagnostics;
using System.Numerics;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Win32UI.Graphics;
using Color = Darkraise.Win32UI.Graphics.Color;

namespace Darkraise.Win32UI.Controls.Web;

internal sealed partial class DisplayListPainter
{
    private readonly Dictionary<RunKey, RunEntry> _runs = [];
    private readonly Dictionary<RunKey, (TextOutline Outline, long LastUsed)> _outlines = [];

    // The points of the kept outlines, which are all let go past the most.
    private const int MostOutlinePoints = 4_000_000;
    private long _outlinePoints;

    // The clip of the text a background shows through, kept for the element's next background layer.
    private IPathBuilder? _textClip;
    private (IReadOnlyList<DisplayItem>? Shapes, DisplayRect Cull, bool Culling, Matrix3x2 Transform) _textClipOf;

    private sealed class RunEntry(TextPiece[] chunks)
    {
        internal TextPiece[] Chunks { get; } = chunks;

        internal long LastUsed { get; set; }

        internal void Dispose()
        {
            foreach (TextPiece chunk in Chunks)
                chunk.Text.Dispose();
        }
    }

    // A run's text, font, context and advances: two runs that agree shape the same.
    private readonly struct RunKey(
        string text,
        int font,
        TextRunContext? context,
        IReadOnlyList<float> advances,
        PageTextFont? own = null
    ) : IEquatable<RunKey>
    {
        private readonly string _text = text;
        private readonly int _font = font;
        private readonly TextRunContext? _context = context;
        private readonly IReadOnlyList<float> _advances = advances;
        private readonly PageTextFont? _own = own;

        internal static RunKey Of(TextRunItem run) => new(run.Text, run.Font.Value, run.Context, run.Advances, run.PageFont);

        internal RunKey Stored() => new(_text, _font, _context, [.. _advances], _own);

        public bool Equals(RunKey other)
        {
            if (
                _font != other._font
                || !ReferenceEquals(_own, other._own)
                || !string.Equals(_text, other._text, StringComparison.Ordinal)
            )
                return false;
            if (_advances.Count != other._advances.Count || _context != other._context)
                return false;
            for (int i = 0; i < _advances.Count; i++)
                if (_advances[i] != other._advances[i])
                    return false;
            return true;
        }

        public override bool Equals(object? obj) => obj is RunKey other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(_text, StringComparer.Ordinal);
            hash.Add(_font);
            hash.Add(_context);
            foreach (float advance in _advances)
                hash.Add(advance);
            return hash.ToHashCode();
        }
    }

    private FontLineMetrics MetricsOf(FontHandle font)
    {
        if (!_metrics.TryGetValue(font, out FontLineMetrics metrics))
            _metrics[font] = metrics = _measurer.GetMetrics(font);
        return metrics;
    }

    private void PaintRun(IDrawingContext context, TextRunItem run)
    {
        if (run.Text.Length == 0 || !Visible(run, run.Shadows))
            return;
        if (run.PageFont is not { } own || !TryDrawPageGlyphs(context, run, own))
            DrawGlyphs(
                context,
                run.Text,
                run.Font,
                run.Context,
                run.X,
                run.Baseline,
                run.Advances,
                ToColor(run.Color),
                run.Shadows
            );
    }

    private bool Visible(TextRunItem run, IReadOnlyList<TextShadow> shadows)
    {
        FontLineMetrics metrics = MetricsOf(run.Font);
        // Slanted and stacked glyphs, and those of fallback fonts, reach out of the font's lines and past their advances.
        float ink = Math.Max(2, Math.Max((metrics.Ascent + metrics.Descent) / 2, run.PageFont?.Size ?? 0));
        float reach = ink;
        foreach (TextShadow shadow in shadows)
            reach = Math.Max(reach, Math.Max(Math.Abs(shadow.OffsetX), Math.Abs(shadow.OffsetY)) + 2 * shadow.Blur + ink);
        float top = run.Baseline - metrics.Ascent - reach;
        return Visible(new DisplayRect(run.X - reach, top, run.Width + 2 * reach, metrics.Ascent + metrics.Descent + 2 * reach));
    }

    private float SizeOf(TextRunItem run) => run.PageFont?.Size ?? _measurer.FontOf(run.Font).Size;

    // Whether text of a font size is drawn: a page may ask for any, and for none.
    internal static bool Draws(float fontSize) => fontSize > 0 && fontSize <= 1024;

    // Text set from x on a baseline with the given advance per UTF-16 unit, its shadows under it, the last one lowest.
    private void DrawGlyphs(
        IDrawingContext context,
        string text,
        FontHandle handle,
        TextRunContext? around,
        float x,
        float baseline,
        IReadOnlyList<float> advances,
        Color color,
        IReadOnlyList<TextShadow> shadows
    )
    {
        WebTextFont font = _measurer.FontOf(handle);
        if (text.Length == 0 || advances.Count < text.Length || !Draws(font.Size))
            return;
        if (string.IsNullOrWhiteSpace(font.Family))
            font = font with { Family = WebTextMeasurers.DefaultFamily };
        if (_shaper is null)
        {
            FontLineMetrics metrics = MetricsOf(handle);
            float width = 0;
            for (int i = 0; i < text.Length; i++)
                width += advances[i];
            context.DrawText(
                text,
                font.Family,
                font.Size,
                font.FontStyle,
                color,
                x,
                baseline - metrics.Ascent,
                width + 1,
                metrics.Ascent + metrics.Descent
            );
            return;
        }
        TextPiece[] chunks = Shaped(text, handle, font, around, advances);
        for (int s = shadows.Count - 1; s >= 0; s--)
        {
            TextShadow shadow = shadows[s];
            if (shadow.Color.IsTransparent)
                continue;
            float left = x + shadow.OffsetX;
            float line = SnapBaseline(baseline, font.Size, shadow.OffsetY);
            // A blur spreads as a Gaussian of half its size does; under a tenth of a pixel it does not show.
            float deviation = shadow.Blur * _scale / 2 > 0.1f ? shadow.Blur / 2 : 0;
            foreach (TextPiece chunk in chunks)
            {
                // A sharp shadow is the text drawn once more, except where a colour font would draw it in its own colours.
                if (deviation > 0 || chunk.Text.HasColorGlyphs)
                    _shaper.DrawShadow(chunk.Text, left + chunk.Offset, line, ToColor(shadow.Color), deviation);
                else
                    _shaper.DrawOutlined(chunk.Text, left + chunk.Offset, line, ToColor(shadow.Color));
            }
        }
        float own = SnapBaseline(baseline, font.Size);
        foreach (TextPiece chunk in chunks)
            _shaper.DrawOutlined(chunk.Text, x + chunk.Offset, own, color);
    }

    private TextPiece[] Shaped(
        string text,
        FontHandle handle,
        WebTextFont font,
        TextRunContext? context,
        IReadOnlyList<float> advances
    )
    {
        var key = new RunKey(text, handle.Value, context, advances);
        if (_runs.TryGetValue(key, out RunEntry? found))
        {
            found.LastUsed = _frame;
            return found.Chunks;
        }
        TextPiece[] chunks = TextPiece.Shape(
            text,
            context,
            advances,
            (piece, clusters, around) => _shaper!.Shape(piece, font.Family, font.Size, font.FontStyle, clusters, around)
        );
        _runs[key.Stored()] = new RunEntry(chunks) { LastUsed = _frame };
        return chunks;
    }

    // Clips to letters and lines, each placed as it is drawn. A colour glyph shows through its plain outline.
    private void ClipToText(IDrawingContext context, IReadOnlyList<DisplayItem> shapes)
    {
        var of = (shapes, _cull, _culling, _transform);
        if (_textClip is not null && _textClipOf == of)
        {
            context.SetClipPath(_textClip);
            return;
        }
        ForgetTextClip();
        IPathBuilder path = _textClip = context.CreatePath();
        _textClipOf = of;
        path.FillByWinding();
        foreach (DisplayItem shape in shapes)
        {
            if (shape is DecorationItem { Bounds: var line } decoration)
            {
                if (!Visible(Grown(line, ReachOf(decoration))))
                    continue;
                foreach ((float from, float to) in PartsOf(decoration))
                    AddBox(path, new DisplayRect(from, Snap(line.Y), to - from, line.Height), default);
            }
            else if (shape is TextRunItem run && Visible(run, []) && OutlineOf(run) is { } outline)
                outline.WriteTo(new PathSink(path), run.X, SnapBaseline(run.Baseline, SizeOf(run)));
        }
        context.SetClipPath(path);
    }

    private sealed class PathSink(IPathBuilder path) : IGlyphOutlineSink
    {
        public void MoveTo(float x, float y) => path.MoveTo(x, y);

        public void LineTo(float x, float y) => path.LineTo(x, y);

        public void QuadraticTo(float controlX, float controlY, float x, float y) =>
            throw new NotSupportedException("The outlines have cubic curves only.");

        public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
            path.BezierTo(control1X, control1Y, control2X, control2Y, x, y);

        public void Close() => path.CloseFigure();
    }

    private void ForgetTextClip()
    {
        _textClip?.Dispose();
        _textClip = null;
        _textClipOf = default;
    }

    // What is left of a line between the letters that cross it. Chrome cuts at whole device pixels.
    private List<(float From, float To)> PartsOf(DecorationItem decoration)
    {
        DisplayRect line = decoration.Bounds;
        var parts = new List<(float From, float To)>();
        float at = line.X;
        foreach (TextRunItem run in InkOf(decoration))
        {
            if (OutlineOf(run) is not { } outline)
                continue;
            float baseline = SnapBaseline(run.Baseline, SizeOf(run));
            (float above, float below) = Reach(decoration.Style, line.Height);
            float top = Snap(line.Y) - baseline;
            foreach ((float from, float to) in outline.Crossings(top - above, top + line.Height + below))
            {
                float end = Snap(run.X + from - decoration.InkMargin);
                if (end > at)
                    parts.Add((at, Math.Min(end, line.Right)));
                at = Math.Max(at, Snap(run.X + to + decoration.InkMargin));
                if (at >= line.Right)
                    return parts;
            }
        }
        parts.Add((at, line.Right));
        return parts;
    }

    private static IReadOnlyList<TextRunItem> InkOf(DecorationItem decoration) =>
        decoration.SkippedInk is not { } run ? []
        : run.Parts.Count > 0 ? run.Parts
        : [run];

    // How far a line of a style reaches above and below its bounds.
    private static (float Above, float Below) Reach(DecorationLineStyle style, float thickness) =>
        style switch
        {
            DecorationLineStyle.Double => (0, 2 * thickness),
            DecorationLineStyle.Wavy => (Math.Max(1, thickness), Math.Max(1, thickness)),
            _ => (0, 0),
        };

    private TextOutline? OutlineOf(TextRunItem run)
    {
        if (run.Text.Length == 0 || run.Advances.Count < run.Text.Length || !Draws(SizeOf(run)))
            return null;
        var key = RunKey.Of(run);
        if (_outlines.TryGetValue(key, out (TextOutline Outline, long LastUsed) known))
        {
            _outlines[key] = known with { LastUsed = _frame };
            if (run.PageFont is null)
                return known.Outline;
            _shownPoints += known.Outline.Points;
            return _shownPoints <= MostPagePoints ? known.Outline : null;
        }
        var outline = new TextOutline();
        // A host's measurer may know no outlines; the letters drawn have some.
        if (run.PageFont is { } own)
        {
            if (!MayMakeText())
                return outline;
            long start = Stopwatch.GetTimestamp();
            own.WriteOutline(run.Text, run.Context, run.Advances, outline);
            _spentOnText += Stopwatch.GetElapsedTime(start);
            _shownPoints += outline.Points;
        }
        else if (!_measurer.TryWriteOutline(run.Font, run.Text, run.Context, run.Advances, outline) && _shaper is not null)
            foreach (TextPiece piece in Shaped(run.Text, run.Font, _measurer.FontOf(run.Font), run.Context, run.Advances))
                piece.WriteOutline(outline);
        _outlinePoints += outline.Points;
        if (_outlinePoints > MostOutlinePoints)
        {
            _outlines.Clear();
            _outlinePoints = outline.Points;
        }
        _outlines[key.Stored()] = (outline, _frame);
        return outline;
    }

    // Drops what the last two frames did not draw.
    private void Evict()
    {
        long keep = _frame - 1;
        foreach ((RunKey key, RunEntry entry) in _runs.Where(pair => pair.Value.LastUsed < keep).ToArray())
        {
            entry.Dispose();
            _runs.Remove(key);
        }
        foreach ((RunKey key, PageRun run) in _pageRuns.Where(pair => pair.Value.LastUsed < keep).ToArray())
        {
            Forget(run);
            _pageRuns.Remove(key);
        }
        foreach (PageGlyphKey key in _pageGlyphs.Where(pair => pair.Value.LastUsed < keep).Select(pair => pair.Key).ToArray())
        {
            _pagePixels -= BytesOf(_pageGlyphs[key].Picture);
            _pageGlyphs.Remove(key);
        }
        foreach (RunKey key in _outlines.Where(pair => pair.Value.LastUsed < keep).Select(pair => pair.Key).ToArray())
        {
            _outlinePoints -= _outlines[key].Outline.Points;
            _outlines.Remove(key);
        }
        foreach (long version in _pixels.Where(pair => pair.Value.LastUsed < keep).Select(pair => pair.Key).ToArray())
            _pixels.Remove(version);
        foreach (string key in _gradients.Where(pair => pair.Value.LastUsed < keep).Select(pair => pair.Key).ToArray())
            _gradients.Remove(key);
        foreach ((object, SheetPart) key in _sheets.Where(pair => pair.Value.LastUsed < keep).Select(pair => pair.Key).ToArray())
            _sheets.Remove(key);
        foreach ((long, int, int) key in _pieces.Where(pair => pair.Value.LastUsed < keep).Select(pair => pair.Key).ToArray())
            _pieces.Remove(key);
        foreach (ShadowShape shape in _shadows.Where(pair => pair.Value.LastUsed < keep).Select(pair => pair.Key).ToArray())
            _shadows.Remove(shape);
    }
}
