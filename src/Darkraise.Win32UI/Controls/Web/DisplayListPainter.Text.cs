using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Win32UI.Graphics;
using Color = Darkraise.Win32UI.Graphics.Color;

namespace Darkraise.Win32UI.Controls.Web;

internal sealed partial class DisplayListPainter
{
    private readonly Dictionary<RunKey, RunEntry> _runs = [];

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

    // A run's text, font and advances: two runs that agree shape the same.
    private readonly struct RunKey(string text, int font, IReadOnlyList<float> advances) : IEquatable<RunKey>
    {
        private readonly string _text = text;
        private readonly int _font = font;
        private readonly IReadOnlyList<float> _advances = advances;

        internal RunKey Stored() => new(_text, _font, [.. _advances]);

        public bool Equals(RunKey other)
        {
            if (_font != other._font || !string.Equals(_text, other._text, StringComparison.Ordinal))
                return false;
            if (_advances.Count != other._advances.Count)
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
        if (run.Text.Length == 0)
            return;
        FontLineMetrics metrics = MetricsOf(run.Font);
        // Slanted and stacked glyphs, and those of fallback fonts, reach out of the font's lines and past their advances.
        float ink = Math.Max(2, (metrics.Ascent + metrics.Descent) / 2);
        float reach = ink;
        foreach (TextShadow shadow in run.Shadows)
            reach = Math.Max(reach, Math.Max(Math.Abs(shadow.OffsetX), Math.Abs(shadow.OffsetY)) + 2 * shadow.Blur + ink);
        float top = run.Baseline - metrics.Ascent - reach;
        var bounds = new DisplayRect(run.X - reach, top, run.Width + 2 * reach, metrics.Ascent + metrics.Descent + 2 * reach);
        if (!Visible(bounds))
            return;
        DrawGlyphs(context, run.Text, run.Font, run.X, run.Baseline, run.Advances, ToColor(run.Color), run.Shadows);
    }

    // Whether text of a font size is drawn: a page may ask for any, and for none.
    internal static bool Draws(float fontSize) => fontSize > 0 && fontSize <= 1024;

    // Text set from x on a baseline with the given advance per UTF-16 unit, its shadows under it, the last one lowest.
    private void DrawGlyphs(
        IDrawingContext context,
        string text,
        FontHandle handle,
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
        TextPiece[] chunks = Shaped(text, handle, font, advances);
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

    private TextPiece[] Shaped(string text, FontHandle handle, WebTextFont font, IReadOnlyList<float> advances)
    {
        var key = new RunKey(text, handle.Value, advances);
        if (_runs.TryGetValue(key, out RunEntry? found))
        {
            found.LastUsed = _frame;
            return found.Chunks;
        }
        TextPiece[] chunks = TextPiece.Shape(
            text,
            advances,
            (piece, clusters) => _shaper!.Shape(piece, font.Family, font.Size, font.FontStyle, clusters)
        );
        _runs[key.Stored()] = new RunEntry(chunks) { LastUsed = _frame };
        return chunks;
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
