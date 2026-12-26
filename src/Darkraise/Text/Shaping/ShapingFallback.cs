// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shape-fallback.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Shaping.OpenType;
using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping;

// HarfBuzz's fallbacks for fonts without GPOS marks or the spaces the text asks for (shaping plan D10): marks placed
// around their base by combining class, from the glyphs' extents, and the U+2000 spaces a font lacks given widths from
// the em or from its own glyphs. Extents and advances are HarfBuzz's integers at its scale, here font units.
// _hb_ot_shape_fallback_kern is not ported: it asks the font functions for kerning, which HarfBuzz's OpenType ones do
// not give.
internal static class ShapingFallback
{
    // HB_UNICODE_COMBINING_CLASS_*.
    private const int AttachedBelowLeft = 200;
    private const int AttachedBelow = 202;
    private const int AttachedAbove = 214;
    private const int AttachedAboveRight = 216;
    private const int BelowLeft = 218;
    private const int Below = 220;
    private const int BelowRight = 222;
    private const int AboveLeft = 228;
    private const int Above = 230;
    private const int AboveRight = 232;
    private const int DoubleBelow = 233;
    private const int DoubleAbove = 234;

    // _hb_ot_shape_fallback_mark_position_recategorize_marks: non-spacing marks take the class of where they go.
    public static void RecategorizeMarks(ShapingBuffer buffer)
    {
        int count = buffer.Len;
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < count; i++)
        {
            if (UnicodeProps.GetGeneralCategory(info[i]) == GeneralCategory.Mn)
            {
                int combiningClass = UnicodeProps.GetModifiedCombiningClass(info[i]);
                UnicodeProps.SetModifiedCombiningClass(
                    ref info[i],
                    RecategorizeCombiningClass(info[i].Codepoint, combiningClass)
                );
            }
        }
    }

    // _hb_ot_shape_fallback_mark_position: each cluster's marks around its base.
    public static void PositionMarks(ShapePlan plan, ShapingBuffer buffer, bool adjustOffsetsWhenZeroing)
    {
        int start = 0;
        int count = buffer.Len;
        GlyphInfo[] info = buffer.Info;
        for (int i = 1; i < count; i++)
        {
            if (
                !UnicodeProps.IsUnicodeMark(info[i])
                && !UnicodeProps.IsHidden(info[i])
                && !UnicodeProps.IsDefaultIgnorable(info[i])
            )
            {
                PositionCluster(plan, buffer, start, i, adjustOffsetsWhenZeroing);
                start = i;
            }
        }

        PositionCluster(plan, buffer, start, count, adjustOffsetsWhenZeroing);
    }

    // _hb_ot_shape_fallback_spaces: spaces the font lacks, shaped with the space glyph, take their widths.
    public static void Spaces(ShapingFont font, ShapingBuffer buffer)
    {
        GlyphInfo[] info = buffer.Info;
        GlyphPosition[] pos = buffer.Pos;
        bool horizontal = Directions.IsHorizontal(buffer.Direction);
        int upem = font.Face.UnitsPerEm;
        int count = buffer.Len;
        for (int i = 0; i < count; i++)
        {
            if (!UnicodeProps.IsUnicodeSpace(info[i]) || (info[i].GlyphProps & GlyphProps.Ligated) != 0)
            {
                continue;
            }

            // A font without an ASCII space whose invisible glyph stands in gives it a quarter em.
            if (buffer.Invisible != 0 && info[i].Codepoint == buffer.Invisible)
            {
                if (horizontal)
                {
                    pos[i].XAdvance = upem / 4;
                }
                else
                {
                    pos[i].YAdvance = -upem / 4;
                }
            }

            SpaceType type = UnicodeProps.GetSpaceFallbackType(info[i]);
            switch (type)
            {
                case SpaceType.Em:
                case SpaceType.Em2:
                case SpaceType.Em3:
                case SpaceType.Em4:
                case SpaceType.Em5:
                case SpaceType.Em6:
                case SpaceType.Em16:
                {
                    int divisor = (int)type;
                    int advance = (upem + (divisor / 2)) / divisor;
                    SetAdvance(ref pos[i], horizontal, horizontal ? advance : -advance);
                    break;
                }
                case SpaceType.FourEm18:
                    SetAdvance(ref pos[i], horizontal, (int)((horizontal ? (long)upem : -(long)upem) * 4 / 18));
                    break;
                case SpaceType.Figure:
                    for (int u = '0'; u <= '9'; u++)
                    {
                        if (font.TryGetNominalGlyph(u, out int glyph))
                        {
                            SetAdvance(ref pos[i], horizontal, GlyphAdvance(buffer, glyph, horizontal));
                            break;
                        }
                    }

                    break;
                case SpaceType.Punctuation:
                    if (font.TryGetNominalGlyph('.', out int period) || font.TryGetNominalGlyph(',', out period))
                    {
                        SetAdvance(ref pos[i], horizontal, GlyphAdvance(buffer, period, horizontal));
                    }

                    break;
                case SpaceType.Narrow:
                    // Half the space's own width, truncated as HarfBuzz's integer halving.
                    if (horizontal)
                    {
                        pos[i].XAdvance = Halve(pos[i].XAdvance);
                    }
                    else
                    {
                        pos[i].YAdvance = Halve(pos[i].YAdvance);
                    }

                    break;
            }
        }
    }

    private static void SetAdvance(ref GlyphPosition pos, bool horizontal, float advance)
    {
        if (horizontal)
        {
            pos.XAdvance = advance;
        }
        else
        {
            pos.YAdvance = advance;
        }
    }

    // get_glyph_h_advance, or get_glyph_v_advance (negative: y grows up here).
    private static float GlyphAdvance(ShapingBuffer buffer, int glyph, bool horizontal) =>
        horizontal ? buffer.Metrics.GetHorizontalAdvance(glyph) : -buffer.Metrics.GetVerticalAdvance(glyph);

    private static float Halve(float value) => MathF.Truncate(value / 2);

    // roundf.
    private static int Round(float value) => (int)MathF.Round(value, MidpointRounding.AwayFromZero);

    private static int RecategorizeCombiningClass(int u, int klass)
    {
        if (klass >= 200)
        {
            return klass;
        }

        // Thai and Lao need some per-character work.
        if ((u & ~0xFF) == 0x0E00)
        {
            if (klass == 0)
            {
                klass = u switch
                {
                    0x0E31 or 0x0E34 or 0x0E35 or 0x0E36 or 0x0E37 or 0x0E47 or 0x0E4C or 0x0E4D or 0x0E4E => AboveRight,
                    0x0EB1 or 0x0EB4 or 0x0EB5 or 0x0EB6 or 0x0EB7 or 0x0EBB or 0x0ECC or 0x0ECD => Above,
                    0x0EBC => Below,
                    _ => klass,
                };
            }
            else if (u == 0x0E3A)
            {
                // The Thai virama is below-right.
                klass = BelowRight;
            }
        }

        // The cases are HB_MODIFIED_COMBINING_CLASS_CCCn, named in the comments.
        return klass switch
        {
            // Hebrew: sheva (10), hataf segol (11), hataf patah (12), hataf qamats (13), hiriq (14), tsere (15),
            // segol (16), patah (17), qamats and qamats qatan (18), qubuts (20), meteg (22).
            22 or 15 or 16 or 17 or 23 or 18 or 19 or 20 or 21 or 24 or 25 => Below,
            13 => AttachedAbove, // rafe (23)
            10 => AboveRight, // shin dot (24)
            11 or 14 => AboveLeft, // sin dot (25), holam and holam haser for vav (19)
            26 => Above, // point varika (26)
            12 => klass, // dagesh (21)

            // Arabic and Syriac: fathatan (27), dammatan (28), fatha (30), damma (31), shadda (33), sukun (34),
            // superscript alef (35), superscript alaph (36); kasratan (29) and kasra (32) below.
            28 or 29 or 31 or 32 or 27 or 34 or 35 or 36 => Above,
            30 or 33 => Below,

            3 => BelowRight, // Thai sara u and sara uu (103)
            107 => AboveRight, // Thai mai (107)
            118 => Below, // Lao sign u and sign uu (118)
            122 => Above, // Lao mai (122)
            129 => Below, // Tibetan sign aa (129)
            132 => Above, // Tibetan sign i (130)
            131 => Below, // Tibetan sign u (132)
            _ => klass,
        };
    }

    private static void PositionCluster(ShapePlan plan, ShapingBuffer buffer, int start, int end, bool adjustOffsets)
    {
        if (end - start < 2)
        {
            return;
        }

        // The base glyph, then its marks.
        GlyphInfo[] info = buffer.Info;
        for (int i = start; i < end; i++)
        {
            if (UnicodeProps.IsUnicodeMark(info[i]))
            {
                continue;
            }

            int j;
            for (j = i + 1; j < end; j++)
            {
                if (UnicodeProps.IsHidden(info[j]) || UnicodeProps.IsDefaultIgnorable(info[j]))
                {
                    continue;
                }

                if (!UnicodeProps.IsUnicodeMark(info[j]))
                {
                    break;
                }
            }

            PositionAroundBase(plan, buffer, i, j, adjustOffsets);
            i = j - 1;
        }
    }

    private static void PositionAroundBase(ShapePlan plan, ShapingBuffer buffer, int @base, int end, bool adjustOffsets)
    {
        ShapingDirection? horizontalDirection = null;
        buffer.UnsafeToBreak(@base, end);
        GlyphInfo[] info = buffer.Info;
        GlyphPosition[] pos = buffer.Pos;
        if (!buffer.Metrics.TryGetExtents(info[@base].Codepoint, out GlyphExtents found))
        {
            // Without extents the marks are zeroed and left.
            ZeroMarkAdvances(buffer, @base + 1, end, adjustOffsets);
            return;
        }

        // The horizontal advance stands for the base's width, which also serves glyphs without ink.
        var baseExtents = new Extents(
            0,
            found.YBearing + Round(pos[@base].YOffset),
            Round(buffer.Metrics.GetHorizontalAdvance(info[@base].Codepoint)),
            found.Height
        );

        int ligId = LigatureProps.GetLigId(info[@base]);
        int ligComponents = LigatureProps.GetLigNumComps(info[@base]);

        float xOffset = 0;
        float yOffset = 0;
        bool forward = Directions.IsForward(buffer.Direction);
        if (forward)
        {
            xOffset -= pos[@base].XAdvance;
            yOffset -= pos[@base].YAdvance;
        }

        Extents componentExtents = baseExtents;
        int lastLigComponent = -1;
        int lastCombiningClass = 255;
        Extents clusterExtents = baseExtents;
        for (int i = @base + 1; i < end; i++)
        {
            int combiningClass = UnicodeProps.GetModifiedCombiningClass(info[i]);
            if (combiningClass == 0)
            {
                if (forward)
                {
                    xOffset -= pos[i].XAdvance;
                    yOffset -= pos[i].YAdvance;
                }
                else
                {
                    xOffset += pos[i].XAdvance;
                    yOffset += pos[i].YAdvance;
                }

                continue;
            }

            if (ligComponents > 1)
            {
                int thisLigId = LigatureProps.GetLigId(info[i]);
                int thisLigComponent = LigatureProps.GetLigComp(info[i]) - 1;

                // Attached to the last component unless it names one of this ligature's.
                if (ligId == 0 || ligId != thisLigId || thisLigComponent >= ligComponents)
                {
                    thisLigComponent = ligComponents - 1;
                }

                if (lastLigComponent != thisLigComponent)
                {
                    lastLigComponent = thisLigComponent;
                    lastCombiningClass = 255;
                    componentExtents = baseExtents;
                    if (horizontalDirection is null)
                    {
                        horizontalDirection = Directions.IsHorizontal(plan.Direction)
                            ? plan.Direction
                            : Directions.HorizontalDirection(plan.Script);
                    }

                    int components =
                        horizontalDirection == ShapingDirection.LeftToRight
                            ? thisLigComponent
                            : ligComponents - 1 - thisLigComponent;
                    componentExtents.XBearing += components * componentExtents.Width / ligComponents;
                    componentExtents.Width /= ligComponents;
                }
            }

            if (lastCombiningClass != combiningClass)
            {
                lastCombiningClass = combiningClass;
                clusterExtents = componentExtents;
            }

            PositionMark(buffer, ref clusterExtents, i, combiningClass);
            pos[i].XAdvance = 0;
            pos[i].YAdvance = 0;
            pos[i].XOffset += xOffset;
            pos[i].YOffset += yOffset;
        }
    }

    private static void PositionMark(ShapingBuffer buffer, ref Extents baseExtents, int i, int combiningClass)
    {
        if (!buffer.Metrics.TryGetExtents(buffer.Info[i].Codepoint, out GlyphExtents mark))
        {
            return;
        }

        int yGap = buffer.Metrics.UnitsPerEm / 16;
        ref GlyphPosition pos = ref buffer.Pos[i];
        int xOffset = 0;
        int yOffset = 0;

        // LEFT and RIGHT marks are not positioned. X first.
        switch (combiningClass)
        {
            case DoubleBelow or DoubleAbove when buffer.Direction == ShapingDirection.LeftToRight:
                xOffset += baseExtents.XBearing + baseExtents.Width - (mark.Width / 2) - mark.XBearing;
                break;
            case DoubleBelow or DoubleAbove when buffer.Direction == ShapingDirection.RightToLeft:
                xOffset += baseExtents.XBearing - (mark.Width / 2) - mark.XBearing;
                break;
            case AttachedBelowLeft or BelowLeft or AboveLeft:
                // Left align.
                xOffset += baseExtents.XBearing - mark.XBearing;
                break;
            case AttachedAboveRight or BelowRight or AboveRight:
                // Right align.
                xOffset += baseExtents.XBearing + baseExtents.Width - mark.Width - mark.XBearing;
                break;
            default:
                // Centre align.
                xOffset += baseExtents.XBearing + ((baseExtents.Width - mark.Width) / 2) - mark.XBearing;
                break;
        }

        // Then Y.
        switch (combiningClass)
        {
            case DoubleBelow or BelowLeft or Below or BelowRight or AttachedBelowLeft or AttachedBelow:
                if (combiningClass is not (AttachedBelowLeft or AttachedBelow))
                {
                    // With a gap.
                    baseExtents.Height -= yGap;
                }

                yOffset = baseExtents.YBearing + baseExtents.Height - mark.YBearing;

                // "Below" marks never shift up.
                if (yGap > 0 == yOffset > 0)
                {
                    baseExtents.Height -= yOffset;
                    yOffset = 0;
                }

                baseExtents.Height += mark.Height;
                break;
            case DoubleAbove or AboveLeft or Above or AboveRight or AttachedAbove or AttachedAboveRight:
                if (combiningClass is not (AttachedAbove or AttachedAboveRight))
                {
                    // With a gap.
                    baseExtents.YBearing += yGap;
                    baseExtents.Height -= yGap;
                }

                yOffset = baseExtents.YBearing - (mark.YBearing + mark.Height);

                // "Above" marks do not shift down much.
                if (yGap > 0 != yOffset > 0)
                {
                    int correction = -yOffset / 2;
                    baseExtents.YBearing += correction;
                    baseExtents.Height -= correction;
                    yOffset += correction;
                }

                baseExtents.YBearing -= mark.Height;
                baseExtents.Height += mark.Height;
                break;
        }

        pos.XOffset = xOffset;
        pos.YOffset = yOffset;
    }

    private static void ZeroMarkAdvances(ShapingBuffer buffer, int start, int end, bool adjustOffsets)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = start; i < end; i++)
        {
            if (UnicodeProps.GetGeneralCategory(info[i]) != GeneralCategory.Mn)
            {
                continue;
            }

            ref GlyphPosition pos = ref buffer.Pos[i];
            if (adjustOffsets)
            {
                pos.XOffset -= pos.XAdvance;
                pos.YOffset -= pos.YAdvance;
            }

            pos.XAdvance = 0;
            pos.YAdvance = 0;
        }
    }

    // hb_glyph_extents_t as position_around_base changes it.
    private struct Extents(int xBearing, int yBearing, int width, int height)
    {
        public int XBearing = xBearing;
        public int YBearing = yBearing;
        public int Width = width;
        public int Height = height;
    }
}
