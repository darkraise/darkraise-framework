// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/OT/Layout/GDEF/GDEF.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Shaping.OpenType;

// GDEF version 1: the glyph classes and mark attachment classes shaping reads. An absent or dropped table is HarfBuzz's
// Null GDEF: no glyph classes, so the shaper synthesizes them from Unicode.
internal sealed class GlyphDefinitionTable
{
    private const int BaseGlyph = 1;
    private const int LigatureGlyph = 2;
    private const int MarkGlyph = 3;

    private readonly ClassDefinition _glyphClasses;
    private readonly ClassDefinition _markAttachClasses;

    private GlyphDefinitionTable(ClassDefinition glyphClasses, ClassDefinition markAttachClasses)
    {
        _glyphClasses = glyphClasses;
        _markAttachClasses = markAttachClasses;
    }

    public static GlyphDefinitionTable Empty { get; } = new(default, default);

    public bool HasGlyphClasses => !_glyphClasses.IsNull;

    public static GlyphDefinitionTable Read(TableReader table)
    {
        if (table.UInt16(0) != 1)
        {
            return Empty;
        }

        var glyphClasses = new ClassDefinition(table, table.UInt16(4));
        var markAttachClasses = new ClassDefinition(table, table.UInt16(10));
        glyphClasses.Check();
        markAttachClasses.Check();
        return new GlyphDefinitionTable(glyphClasses, markAttachClasses);
    }

    // get_glyph_props: the class as a LookupFlag-compatible bit, a mark's attachment class in the high byte.
    public int GetGlyphProps(int glyph) =>
        _glyphClasses.GetClass(glyph) switch
        {
            BaseGlyph => GlyphProps.BaseGlyph,
            LigatureGlyph => GlyphProps.Ligature,
            MarkGlyph => GlyphProps.Mark | (_markAttachClasses.GetClass(glyph) << 8),
            _ => 0,
        };
}
