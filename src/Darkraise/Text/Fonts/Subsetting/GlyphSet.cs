namespace Darkraise.Text.Fonts.Subsetting;

// The glyphs of a subset in the order they were added, which is their new ids.
internal sealed class GlyphSet
{
    private readonly List<ushort> _glyphs = [];
    private readonly Dictionary<ushort, ushort> _ids = [];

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

    public bool TryGet(ushort glyphId, out ushort id) => _ids.TryGetValue(glyphId, out id);
}
