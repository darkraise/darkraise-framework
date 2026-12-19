using Darkraise.Text.Shaping.OpenType;
using Xunit;
using static Darkraise.Tests.Fonts.SfntBuilder;
using static Darkraise.Tests.Shaping.LayoutTables;

namespace Darkraise.Tests.Shaping;

/// <summary>GDEF's mark filtering sets, which HarfBuzz's accelerator holds exactly (an hb_bit_set_t per set).</summary>
public sealed class MarkFilteringSetTests
{
    // The set's three-word digest also takes glyphs 0x2CA and 0x305, which are not in it.
    [Fact]
    public void A_mark_filtering_set_holds_exactly_its_glyphs()
    {
        byte[] gdef = [.. Words(1, 2, 0, 0, 0, 0, 14), .. Words(1, 1, 0, 8), .. Coverage(0x2C5, 0x2D0, 0x2F1, 0x30A)];
        GlyphDefinitionTable table = GlyphDefinitionTable.Create(new TableReader(gdef, "GDEF"), 0, 0);

        Assert.All([0x2C5, 0x2D0, 0x2F1, 0x30A], glyph => Assert.True(table.MarkSetCovers(0, glyph)));
        Assert.All([0x2CA, 0x305, 0x2C6], glyph => Assert.False(table.MarkSetCovers(0, glyph)));
        Assert.False(table.MarkSetCovers(1, 0x2C5));
    }
}
