namespace Darkraise.Text.Fonts.Subsetting;

// The glyphs of a subset in the order they were added, which is their new ids.
internal sealed class GlyphSet
{
    private readonly List<ushort> _glyphs = [];
    private readonly Dictionary<ushort, ushort> _ids = [];
    private readonly Dictionary<int, ComposedGlyph> _composed = [];

    // Glyph 0 stands for those that the font has not.
    public IReadOnlyList<ushort> Glyphs => _glyphs;

    public ushort Add(ushort glyphId)
    {
        if (!_ids.TryGetValue(glyphId, out ushort id))
        {
            id = (ushort)_glyphs.Count;
            _ids.Add(glyphId, id);
            _glyphs.Add(glyphId);
        }

        return id;
    }

    public void Add(ComposedGlyph glyph)
    {
        _composed.Add(_glyphs.Count, glyph);
        _glyphs.Add(0);
    }

    public bool TryGet(ushort glyphId, out ushort id) => _ids.TryGetValue(glyphId, out id);

    public ComposedGlyph? GetComposed(int id) => _composed.GetValueOrDefault(id);

    public float GetAdvanceWidth(FontInstance font, int id, MetricWork work) =>
        GetComposed(id)?.Advance ?? font.GetAdvanceWidth(_glyphs[id], work);

    public void SendOutline(FontInstance font, int id, IGlyphOutlineSink sink, MetricWork work)
    {
        if (GetComposed(id) is not { } composed)
        {
            font.GetOutline(_glyphs[id], sink, work);
            return;
        }

        foreach (GlyphPart part in composed.Parts)
            font.GetOutline(part.GlyphId, new MovedSink(sink, part.X, part.Y), work);
    }

    private sealed class MovedSink(IGlyphOutlineSink sink, float right, float up) : IGlyphOutlineSink
    {
        public void MoveTo(float x, float y) => sink.MoveTo(x + right, y + up);

        public void LineTo(float x, float y) => sink.LineTo(x + right, y + up);

        public void QuadraticTo(float controlX, float controlY, float x, float y) =>
            sink.QuadraticTo(controlX + right, controlY + up, x + right, y + up);

        public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
            sink.CubicTo(control1X + right, control1Y + up, control2X + right, control2Y + up, x + right, y + up);

        public void Close() => sink.Close();
    }
}
