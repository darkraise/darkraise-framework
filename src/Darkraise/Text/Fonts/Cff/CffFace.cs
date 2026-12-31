namespace Darkraise.Text.Fonts.Cff;

// A CFF font that stands alone, as PDF embeds it. Everything it answers comes from its dictionaries and glyph programs.
internal sealed class CffFace : FaceData
{
    private readonly PostScriptDescription _description;
    private readonly float[] _widths;

    private CffFace(CffFont font, PostScriptDescription description, float[] widths)
    {
        Font = font;
        _description = description;
        _widths = widths;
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
        return new CffFace(font, font.Describe(), font.ReadWidths(context));
    }

    public static PostScriptDescription Describe(ReadOnlyMemory<byte> data, LoadContext context) =>
        CffFont.Parse(data, standsAlone: true, context).Describe();

    public override string? GetGlyphName(int glyphId) => glyphId < GlyphCount ? Font.GetGlyphName(glyphId) : null;

    public override float GetAdvanceWidth(int glyphId) => glyphId < GlyphCount ? _widths[glyphId] : 0;

    public override float GetLeftSideBearing(int glyphId) => glyphId < GlyphCount ? Font.GetBounds(glyphId)?.XMin ?? 0 : 0;

    public override FontBounds? SendOutline(
        int glyphId,
        IGlyphOutlineSink sink,
        CancellationToken cancellationToken,
        MetricWork? work = null
    ) => glyphId < GlyphCount ? Font.Send(glyphId, default, sink, cancellationToken, work) : null;
}
