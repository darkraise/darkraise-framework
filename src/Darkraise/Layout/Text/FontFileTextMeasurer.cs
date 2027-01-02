using System.Buffers.Binary;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;

namespace Darkraise.Layout.Text;

/// <summary>
/// Measures text from one font face's advances, with no shaping, kerning or fallback: every family resolves to the face,
/// and a weight or slant it does not have keeps its advances (synthetic bold and oblique). Exact for fonts whose
/// glyphs do not interact, such as the box font the webview tests use. Not thread-safe.
/// </summary>
public sealed class FontFileTextMeasurer : ITextMeasurer
{
    private readonly FontInstance _instance;
    private readonly CharacterMap? _characters;
    private readonly float _unitsPerEm;
    private readonly float _average;
    private readonly List<float> _sizes = [];
    private readonly Dictionary<float, int> _handles = [];
    private readonly Dictionary<int, float> _advances = [];

    /// <summary>Creates a measurer over a face at its default instance.</summary>
    /// <param name="face">The face.</param>
    /// <exception cref="ArgumentNullException"><paramref name="face"/> is null.</exception>
    public FontFileTextMeasurer(FontFace face)
    {
        ArgumentNullException.ThrowIfNull(face);
        _instance = face.DefaultInstance;
        _characters = face.CharacterMap;
        _unitsPerEm = face.UnitsPerEm;
        // xAvgCharWidth. As in Chrome the letter x is the average of a font that does not say, and the height of an x that of a
        // font without the letter.
        short average =
            face.TryGetTable("OS/2", out ReadOnlyMemory<byte> table) && table.Length >= 4
                ? BinaryPrimitives.ReadInt16BigEndian(table.Span[2..])
                : (short)0;
        _average =
            average != 0 ? average
            : _characters is not null && _characters.TryGetGlyph('x', out _) ? AdvanceOf('x')
            : XHeight;
    }

    internal int UnitsPerEm => (int)_unitsPerEm;

    /// <inheritdoc/>
    public FontHandle ResolveFont(FontQuery query)
    {
        float size = float.IsFinite(query.Size) ? Math.Max(0, query.Size) : 0;
        if (!_handles.TryGetValue(size, out int handle))
        {
            handle = _sizes.Count;
            _sizes.Add(size);
            _handles[size] = handle;
        }
        return new FontHandle(handle);
    }

    /// <inheritdoc/>
    public FontLineMetrics GetMetrics(FontHandle font)
    {
        float scale = Size(font) / _unitsPerEm;
        FontMetrics metrics = _instance.Metrics;
        float ascent = metrics.Ascender * scale;
        return new FontLineMetrics
        {
            Ascent = ascent,
            Descent = -metrics.Descender * scale,
            LineGap = metrics.LineGap * scale,
            XHeight = XHeight * scale,
            CapHeight = (metrics.CapHeight is { } cap and > 0 ? cap : metrics.Ascender) * scale,
            ZeroAdvance = AdvanceOf('0') * scale,
            AverageAdvance = _average * scale,
            MaxAdvance = (_instance.Face.Bounds.XMax - _instance.Face.Bounds.XMin) * scale,
            UnderlineOffset = -(metrics.UnderlinePosition ?? -_unitsPerEm / 10) * scale,
            UnderlineThickness = (metrics.UnderlineThickness ?? _unitsPerEm / 20) * scale,
            StrikeoutOffset = (metrics.StrikeoutPosition ?? (metrics.XHeight ?? metrics.Ascender / 2) / 2) * scale,
            StrikeoutThickness = (metrics.StrikeoutThickness ?? _unitsPerEm / 20) * scale,
        };
    }

    bool ITextMeasurer.ShapesVertically => true;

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
        float scale = Size(font) / _unitsPerEm;
        metrics = GetMetrics(font);
        // Of a font without vertical metrics, as Chrome has it.
        float? upright = context is { IsUpright: true } ? metrics.Whole.Ascent + metrics.Whole.Descent : null;
        float x = 0;
        int i = 0;
        while (i < text.Length)
        {
            caretOffsets[i] = x;
            int codePoint = text[i];
            int units = 1;
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                codePoint = char.ConvertToUtf32(text[i], text[i + 1]);
                caretOffsets[i + 1] = x;
                units = 2;
            }
            x += upright ?? AdvanceOf(codePoint) * scale;
            i += units;
        }
        caretOffsets[text.Length] = x;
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
        float scale = Size(font) / _unitsPerEm;
        FontLineMetrics metrics = GetMetrics(font);
        float x = 0;
        for (int i = 0; i < text.Length; i++)
        {
            bool pair = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
            int codePoint = pair ? char.ConvertToUtf32(text[i], text[i + 1]) : text[i];
            IGlyphOutlineSink placed = context is { IsUpright: true }
                ? new UprightSink(sink, scale, x + metrics.Ascent, metrics.Middle + AdvanceOf(codePoint) * scale / 2)
                : new PlacedSink(sink, scale, x);
            _instance.GetOutline(GlyphOf(codePoint), placed);
            x += advances[i];
            if (pair)
                x += advances[++i];
        }
        return true;
    }

    // In font units; half the ascender where the font does not say.
    private float XHeight => _instance.Metrics.XHeight is { } x and > 0 ? x : _instance.Metrics.Ascender / 2f;

    private float Size(FontHandle font) =>
        font.Value >= 0 && font.Value < _sizes.Count
            ? _sizes[font.Value]
            : throw new ArgumentException("The handle is not one this measurer returned.", nameof(font));

    // In font units; a character the face lacks takes the advance of its missing glyph, and one that shows nothing by itself,
    // such as a variation selector, none.
    private float AdvanceOf(int codePoint)
    {
        if (!_advances.TryGetValue(codePoint, out float advance))
        {
            _advances[codePoint] = advance = UnicodeFunctions.IsDefaultIgnorable(codePoint)
                ? 0
                : _instance.GetAdvanceWidth(GlyphOf(codePoint));
        }
        return advance;
    }

    private ushort GlyphOf(int codePoint) =>
        _characters is not null && _characters.TryGetGlyph(codePoint, out ushort found) ? found : (ushort)0;

    // A glyph's outline in pixels at its place, the right way up for a page.
    private sealed class PlacedSink(IGlyphOutlineSink sink, float scale, float left) : IGlyphOutlineSink
    {
        public void MoveTo(float x, float y) => sink.MoveTo(left + x * scale, -y * scale);

        public void LineTo(float x, float y) => sink.LineTo(left + x * scale, -y * scale);

        public void QuadraticTo(float controlX, float controlY, float x, float y) =>
            sink.QuadraticTo(left + controlX * scale, -controlY * scale, left + x * scale, -y * scale);

        public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
            sink.CubicTo(
                left + control1X * scale,
                -control1Y * scale,
                left + control2X * scale,
                -control2Y * scale,
                left + x * scale,
                -y * scale
            );

        public void Close() => sink.Close();
    }

    // A glyph that stands upright on a line which is laid out as if it ran to the right: turned back, its foot at an x and its
    // left at a y.
    private sealed class UprightSink(IGlyphOutlineSink sink, float scale, float foot, float left) : IGlyphOutlineSink
    {
        public void MoveTo(float x, float y) => sink.MoveTo(foot - y * scale, left - x * scale);

        public void LineTo(float x, float y) => sink.LineTo(foot - y * scale, left - x * scale);

        public void QuadraticTo(float controlX, float controlY, float x, float y) =>
            sink.QuadraticTo(foot - controlY * scale, left - controlX * scale, foot - y * scale, left - x * scale);

        public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
            sink.CubicTo(
                foot - control1Y * scale,
                left - control1X * scale,
                foot - control2Y * scale,
                left - control2X * scale,
                foot - y * scale,
                left - x * scale
            );

        public void Close() => sink.Close();
    }
}
