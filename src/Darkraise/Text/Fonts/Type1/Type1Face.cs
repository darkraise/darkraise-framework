using System.Buffers.Binary;
using System.Text;
using Darkraise.IO;
using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts.Type1;

// A Type1 font. Everything it answers comes from its dictionary and glyph programs.
internal sealed class Type1Face : FaceData
{
    private const int MapHeaderBytes = 16;
    private const int MapGroupBytes = 12;
    private const int MapFormat = 12;
    private const int UnicodePlatform = 0;
    private const int FullRepertoire = 4;
    private const int NamesPerTokenCheck = 1_024;

    private readonly PostScriptDescription _description;
    private readonly GlyphMetrics[] _metrics;

    private Type1Face(Type1Font font, GlyphMetrics[] metrics, CmapTable characterMaps)
    {
        Font = font;
        _description = font.Dictionary.Description;
        _metrics = metrics;
        CharacterMaps = characterMaps;
        Names = _description.Names;
        Style = _description.Style;
        Metrics = _description.Metrics;
    }

    public Type1Font Font { get; }

    public override FontFormat Format => FontFormat.Type1;

    public override int UnitsPerEm => _description.UnitsPerEm;

    public override FontMatrix Matrix => _description.Matrix;

    public override FontBounds Bounds => _description.Bounds;

    public override int GlyphCount => _metrics.Length;

    public override FontNames Names { get; }

    public override FontStyle Style { get; }

    public override FontMetrics Metrics { get; }

    public override CmapTable CharacterMaps { get; }

    public static Type1Face Load(ReadOnlyMemory<byte> file, LoadContext context)
    {
        var font = Type1Font.Parse(file, context);
        return new Type1Face(font, font.ReadMetrics(context), MapCharacters(font.GlyphNames, context));
    }

    public static PostScriptDescription Describe(ReadOnlyMemory<byte> file, LoadContext context) =>
        Type1Dictionary.Parse(Type1Data.Join(file, context).Span, context).Description;

    public override string? GetGlyphName(int glyphId) => glyphId < GlyphCount ? Font.GlyphNames[glyphId] : null;

    public override float GetAdvanceWidth(int glyphId) => glyphId < GlyphCount ? _metrics[glyphId].Advance : 0;

    public override float GetLeftSideBearing(int glyphId) => glyphId < GlyphCount ? _metrics[glyphId].LeftSideBearing : 0;

    public override FontBounds? SendOutline(
        int glyphId,
        IGlyphOutlineSink sink,
        CancellationToken cancellationToken,
        MetricWork? work = null
    ) => glyphId < GlyphCount ? Font.Send(glyphId, sink, cancellationToken, work) : null;

    // The Unicode map the glyph names give, written as the cmap subtable an OpenType font would hold. Of two glyphs whose
    // names stand for the same character the first has it.
    private static CmapTable MapCharacters(IReadOnlyList<string> names, LoadContext context)
    {
        var glyphs = new SortedDictionary<int, int>();
        for (int glyph = 1; glyph < names.Count; glyph++)
        {
            if (glyph % NamesPerTokenCheck == 1)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
            }

            string text = GlyphList.ToUnicode(names[glyph]);
            if (Rune.DecodeFromUtf16(text, out Rune character, out int length) == 0 && length == text.Length)
            {
                glyphs.TryAdd(character.Value, glyph);
            }
        }

        if (glyphs.Count == 0)
        {
            return CmapTable.None;
        }

        byte[] data = AllocationHook.Allocate<byte>(MapHeaderBytes + ((long)MapGroupBytes * glyphs.Count));
        BinaryPrimitives.WriteUInt16BigEndian(data, MapFormat);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(4), data.Length);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(12), glyphs.Count);
        Span<byte> group = data.AsSpan(MapHeaderBytes);
        foreach ((int code, int glyph) in glyphs)
        {
            BinaryPrimitives.WriteInt32BigEndian(group, code);
            BinaryPrimitives.WriteInt32BigEndian(group[4..], code);
            BinaryPrimitives.WriteInt32BigEndian(group[8..], glyph);
            group = group[MapGroupBytes..];
        }

        var map = new CharacterMap(UnicodePlatform, FullRepertoire, CmapSubtable.Read(data)!, null, names.Count);
        return new CmapTable(Array.AsReadOnly([map]), map, null);
    }
}
