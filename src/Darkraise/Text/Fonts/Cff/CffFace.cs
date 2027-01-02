using Darkraise.IO;

namespace Darkraise.Text.Fonts.Cff;

// A CFF font that stands alone, as PDF embeds it. Everything it answers comes from its dictionaries and glyph programs.
internal sealed class CffFace : FaceData
{
    private readonly PostScriptDescription _description;

    // Not a number until a glyph's width is asked for: reading them all takes longer than the rest of the font.
    private readonly float[] _widths;

    // A small font can hold many glyphs that each call subroutines up to the limit of one glyph.
    private long _workLeft;

    private CffFace(CffFont font, PostScriptDescription description, float[] widths, long workLeft)
    {
        Font = font;
        _description = description;
        _widths = widths;
        _workLeft = workLeft;
        Names = description.Names;
        Style = description.Style;
        Metrics = description.Metrics;
    }

    public CffFont Font { get; }

    public override FontFormat Format => FontFormat.Cff;

    public override int UnitsPerEm => _description.UnitsPerEm;

    public override FontMatrix Matrix => _description.Matrix;

    public override FontBounds Bounds => _description.Bounds;

    public override int GlyphCount => _widths.Length;

    public override FontNames Names { get; }

    public override FontStyle Style { get; }

    public override FontMetrics Metrics { get; }

    public static CffFace Load(ReadOnlyMemory<byte> data, LoadContext context)
    {
        var font = CffFont.Parse(data, standsAlone: true, context);
        context.Charge((long)sizeof(float) * font.GlyphCount, "CFF font");
        float[] widths = AllocationHook.Allocate<float>(font.GlyphCount);
        Array.Fill(widths, float.NaN);
        return new CffFace(font, font.Describe(), widths, context.Limits.MaxDecompressedBytes);
    }

    public static PostScriptDescription Describe(ReadOnlyMemory<byte> data, LoadContext context) =>
        CffFont.Parse(data, standsAlone: true, context).Describe();

    public override string? GetGlyphName(int glyphId) => glyphId < GlyphCount ? Font.GetGlyphName(glyphId) : null;

    public override float GetAdvanceWidth(int glyphId) => glyphId < GlyphCount ? GetWidth(glyphId) : 0;

    // Two threads that ask at the same time find the same width.
    private float GetWidth(int glyphId)
    {
        float width = Volatile.Read(ref _widths[glyphId]);
        if (!float.IsNaN(width))
            return width;
        width = Font.ReadWidth(glyphId, Math.Max(Interlocked.Read(ref _workLeft), 1), out long done);
        Interlocked.Add(ref _workLeft, -done);
        Volatile.Write(ref _widths[glyphId], width);
        return width;
    }

    public override float GetLeftSideBearing(int glyphId) => glyphId < GlyphCount ? Font.GetBounds(glyphId)?.XMin ?? 0 : 0;

    public override FontBounds? SendOutline(
        int glyphId,
        IGlyphOutlineSink sink,
        CancellationToken cancellationToken,
        MetricWork? work = null
    ) => glyphId < GlyphCount ? Font.Send(glyphId, default, sink, cancellationToken, work) : null;
}
