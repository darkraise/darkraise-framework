// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shaper-syllabic.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Shaping.Shapers;

// What the syllable-based shapers share: a dotted circle at the start of each broken syllable, and HarfBuzz's
// foreach_syllable walk.
internal static class Syllabic
{
    private const int DottedCircle = 0x25CC;

    // hb_syllabic_insert_dotted_circles: a dotted circle glyph, with the given category and position bytes, before the
    // first glyph of each broken syllable, or after its leading repha glyphs. Returns whether the buffer changed.
    public static bool InsertDottedCircles(
        ShapingFont font,
        ShapingBuffer buffer,
        int brokenSyllableType,
        byte dottedCircleCategory,
        int rephaCategory = -1,
        int dottedCirclePosition = -1
    )
    {
        if ((buffer.Flags & ShapingFlags.DoNotInsertDottedCircle) != 0)
        {
            return false;
        }

        if ((buffer.ScratchFlags & ScratchFlags.HasBrokenSyllable) == 0)
        {
            return false;
        }

        if (!font.TryGetNominalGlyph(DottedCircle, out int dottedCircleGlyph))
        {
            return false;
        }

        var dottedCircle = new GlyphInfo { Codepoint = dottedCircleGlyph, ShaperCategory = dottedCircleCategory };
        if (dottedCirclePosition != -1)
        {
            dottedCircle.ShaperPosition = (byte)dottedCirclePosition;
        }

        buffer.ClearOutput();
        buffer.Idx = 0;
        int lastSyllable = 0;
        while (buffer.Idx < buffer.Len)
        {
            int syllable = buffer.Cur().Syllable;
            if (lastSyllable != syllable && (syllable & 0x0F) == brokenSyllableType)
            {
                lastSyllable = syllable;

                GlyphInfo info = dottedCircle;
                info.Cluster = buffer.Cur().Cluster;
                info.Mask = buffer.Cur().Mask;
                info.Syllable = buffer.Cur().Syllable;

                if (rephaCategory != -1)
                {
                    while (
                        buffer.Idx < buffer.Len
                        && lastSyllable == buffer.Cur().Syllable
                        && buffer.Cur().ShaperCategory == rephaCategory
                    )
                    {
                        buffer.NextGlyph();
                    }
                }

                buffer.OutputInfo(info);
            }
            else
            {
                buffer.NextGlyph();
            }
        }

        buffer.Sync();
        return true;
    }

    // _hb_next_syllable: the end of the syllable starting at start.
    public static int NextSyllable(ShapingBuffer buffer, int start)
    {
        GlyphInfo[] info = buffer.Info;
        byte syllable = info[start].Syllable;
        while (++start < buffer.Len && syllable == info[start].Syllable) { }

        return start;
    }

    // find_syllables_* followed by the unsafe-to-break marking every syllabic shaper's setup pause does.
    public static void FindSyllables(SyllableMachine machine, ShapingBuffer buffer)
    {
        if (machine.FindSyllables(buffer.Info, buffer.Len))
        {
            buffer.ScratchFlags |= ScratchFlags.HasBrokenSyllable;
        }

        for (int start = 0, end; start < buffer.Len; start = end)
        {
            end = NextSyllable(buffer, start);
            buffer.UnsafeToBreak(start, end);
        }
    }
}
