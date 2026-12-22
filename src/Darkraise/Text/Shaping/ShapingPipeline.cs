// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shape.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Shaping.OpenType;
using Darkraise.Text.Shaping.Shapers;
using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping;

// hb_ot_shape_internal: the steps every run takes, in HarfBuzz's order.
internal static class ShapingPipeline
{
    private const int DottedCircle = 0x25CC;

    public static void Shape(ShapePlan plan, ShapingFont font, ShapingBuffer buffer, IReadOnlyList<FontFeature> userFeatures)
    {
        // The original direction, used later.
        ShapingDirection targetDirection = buffer.Direction;

        buffer.ResetMasks(plan.Map.GlobalMask);
        SetUnicodeProps(buffer);
        InsertDottedCircle(buffer, font);
        FormClusters(buffer);
        EnsureNativeDirection(buffer);

        if (plan.Shaper.HasPreprocessText)
        {
            plan.Shaper.PreprocessText(plan, buffer, font);
        }

        SubstituteDefault(plan, font, buffer, userFeatures, targetDirection);
        SubstitutePlan(plan, font, buffer);
        Position(plan, font, buffer);
        SubstitutePost(plan, font, buffer);
        PropagateFlags(buffer);

        buffer.Direction = targetDirection;
    }

    // hb_set_unicode_props: enough of grapheme clusters that shaping in reverse does not break them. Marks, ZWJ and
    // ZWJ + Extended_Pictographic, emoji modifiers, regional indicator pairs and the non-mark Other_Grapheme_Extend
    // characters (U+FF9E, U+FF9F, tags) are continuations; ZWNJ stays its own cluster.
    private static void SetUnicodeProps(ShapingBuffer buffer)
    {
        int count = buffer.Len;
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < count; i++)
        {
            UnicodeProps.Set(ref info[i], buffer);

            GeneralCategory category = UnicodeProps.GetGeneralCategory(info[i]);
            if ((UnicodeProps.IsLetter(category) && category != GeneralCategory.Lm) || category == GeneralCategory.Zs)
            {
                continue;
            }

            int u = info[i].Codepoint;
            if (category == GeneralCategory.Sk && u is >= 0x1F3FB and <= 0x1F3FF)
            {
                UnicodeProps.SetContinuation(ref info[i]);
            }
            else if (i > 0 && UnicodeFunctions.IsRegionalIndicator(u))
            {
                // https://github.com/harfbuzz/harfbuzz/issues/2265
                if (UnicodeFunctions.IsRegionalIndicator(info[i - 1].Codepoint) && !UnicodeProps.IsContinuation(info[i - 1]))
                {
                    UnicodeProps.SetContinuation(ref info[i]);
                }
            }
            else if (UnicodeProps.IsZwj(info[i]))
            {
                UnicodeProps.SetContinuation(ref info[i]);
                if (i + 1 < count && UnicodeFunctions.IsEmojiExtendedPictographic(info[i + 1].Codepoint))
                {
                    i++;
                    UnicodeProps.Set(ref info[i], buffer);
                    UnicodeProps.SetContinuation(ref info[i]);
                }
            }
            else if (u is >= 0xFF9E and <= 0xFF9F or >= 0xE0020 and <= 0xE007F)
            {
                UnicodeProps.SetContinuation(ref info[i]);
            }
        }
    }

    private static void InsertDottedCircle(ShapingBuffer buffer, ShapingFont font)
    {
        if ((buffer.Flags & ShapingFlags.DoNotInsertDottedCircle) != 0)
        {
            return;
        }

        if (
            (buffer.Flags & ShapingFlags.BeginningOfText) == 0
            || buffer.ContextLen[0] != 0
            || !UnicodeProps.IsUnicodeMark(buffer.Info[0])
            || !font.HasGlyph(DottedCircle)
        )
        {
            return;
        }

        var dottedCircle = new GlyphInfo { Codepoint = DottedCircle };
        UnicodeProps.Set(ref dottedCircle, buffer);

        buffer.ClearOutput();
        buffer.Idx = 0;
        dottedCircle.Cluster = buffer.Cur().Cluster;
        dottedCircle.Mask = buffer.Cur().Mask;
        buffer.OutputInfo(dottedCircle);
        buffer.Sync();
    }

    private static void FormClusters(ShapingBuffer buffer)
    {
        if ((buffer.ScratchFlags & ScratchFlags.HasNonAscii) == 0)
        {
            return;
        }

        bool graphemes = ShapingBuffer.IsGraphemes(buffer.ClusterLevel);
        for (int start = 0, end; start < buffer.Len; start = end)
        {
            end = buffer.GroupEnd(start, ShapingBuffer.IsGraphemeContinuation);
            if (graphemes)
            {
                buffer.MergeClusters(start, end);
            }
            else
            {
                buffer.UnsafeToBreak(start, end);
            }
        }
    }

    private static void EnsureNativeDirection(ShapingBuffer buffer)
    {
        ShapingDirection direction = buffer.Direction;
        ShapingDirection horizontal = Directions.HorizontalDirection(buffer.Script);

        // Digits (or regional indicators) without letters in a right-to-left script run left to right natively, so
        // ligatures of numbers work. https://github.com/harfbuzz/harfbuzz/issues/501, issues/3314
        if (horizontal == ShapingDirection.RightToLeft && direction == ShapingDirection.LeftToRight)
        {
            bool foundNumber = false;
            bool foundLetter = false;
            bool foundRegionalIndicator = false;
            for (int i = 0; i < buffer.Len; i++)
            {
                GeneralCategory category = UnicodeProps.GetGeneralCategory(buffer.Info[i]);
                if (UnicodeProps.IsLetter(category))
                {
                    foundLetter = true;
                    break;
                }

                if (category == GeneralCategory.Nd)
                {
                    foundNumber = true;
                }
                else if (UnicodeFunctions.IsRegionalIndicator(buffer.Info[i].Codepoint))
                {
                    foundRegionalIndicator = true;
                }
            }

            if ((foundNumber || foundRegionalIndicator) && !foundLetter)
            {
                horizontal = ShapingDirection.LeftToRight;
            }
        }

        if (
            (Directions.IsHorizontal(direction) && direction != horizontal && Directions.IsValid(horizontal))
            || (Directions.IsVertical(direction) && direction != ShapingDirection.TopToBottom)
        )
        {
            // _hb_ot_layout_reverse_graphemes: graphemes are already monotone; characters merge when asked.
            buffer.ReverseGroups(
                ShapingBuffer.IsGraphemeContinuation,
                buffer.ClusterLevel == ShapingClusterLevel.MonotoneCharacters
            );
            buffer.Direction = Directions.Reverse(buffer.Direction);
        }
    }

    private static void RotateChars(ShapePlan plan, ShapingFont font, ShapingBuffer buffer, ShapingDirection targetDirection)
    {
        int count = buffer.Len;
        GlyphInfo[] info = buffer.Info;
        if (Directions.IsBackward(targetDirection))
        {
            for (int i = 0; i < count; i++)
            {
                int mirrored = UnicodeFunctions.Mirroring(info[i].Codepoint);
                if (mirrored != info[i].Codepoint && font.HasGlyph(mirrored))
                {
                    info[i].Codepoint = mirrored;
                }
                else
                {
                    info[i].Mask |= plan.RtlmMask;
                }
            }
        }

        if (Directions.IsVertical(targetDirection) && !plan.HasVert)
        {
            for (int i = 0; i < count; i++)
            {
                int vertical = UnicodeFunctions.VerticalCharFor(info[i].Codepoint);
                if (vertical != info[i].Codepoint && font.HasGlyph(vertical))
                {
                    info[i].Codepoint = vertical;
                }
            }
        }
    }

    // Automatic fractions around U+2044 FRACTION SLASH.
    private static void SetupMasksFraction(ShapePlan plan, ShapingBuffer buffer)
    {
        if ((buffer.ScratchFlags & ScratchFlags.HasNonAscii) == 0 || !plan.HasFrac)
        {
            return;
        }

        uint preMask;
        uint postMask;
        if (Directions.IsForward(buffer.Direction))
        {
            preMask = plan.NumrMask | plan.FracMask;
            postMask = plan.FracMask | plan.DnomMask;
        }
        else
        {
            preMask = plan.FracMask | plan.DnomMask;
            postMask = plan.NumrMask | plan.FracMask;
        }

        int count = buffer.Len;
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < count; i++)
        {
            if (info[i].Codepoint != 0x2044)
            {
                continue;
            }

            int start = i;
            int end = i + 1;
            while (start > 0 && UnicodeProps.GetGeneralCategory(info[start - 1]) == GeneralCategory.Nd)
            {
                start--;
            }

            while (end < count && UnicodeProps.GetGeneralCategory(info[end]) == GeneralCategory.Nd)
            {
                end++;
            }

            if (start == i || end == i + 1)
            {
                if (start == i)
                {
                    buffer.UnsafeToConcat(start, start + 1);
                }

                if (end == i + 1)
                {
                    buffer.UnsafeToConcat(end - 1, end);
                }

                continue;
            }

            buffer.UnsafeToBreak(start, end);
            for (int j = start; j < i; j++)
            {
                info[j].Mask |= preMask;
            }

            info[i].Mask |= plan.FracMask;
            for (int j = i + 1; j < end; j++)
            {
                info[j].Mask |= postMask;
            }

            i = end - 1;
        }
    }

    private static void SetupMasks(
        ShapePlan plan,
        ShapingFont font,
        ShapingBuffer buffer,
        IReadOnlyList<FontFeature> userFeatures
    )
    {
        SetupMasksFraction(plan, buffer);

        if (plan.Shaper.HasSetupMasks)
        {
            plan.Shaper.SetupMasks(plan, buffer, font);
        }

        foreach (FontFeature feature in userFeatures)
        {
            if (!feature.IsGlobal)
            {
                uint mask = plan.Map.GetMask(feature.TagValue, out int shift);
                buffer.SetMasks(feature.Value << shift, mask, feature.Start, feature.End);
            }
        }
    }

    private static void SubstituteDefault(
        ShapePlan plan,
        ShapingFont font,
        ShapingBuffer buffer,
        IReadOnlyList<FontFeature> userFeatures,
        ShapingDirection targetDirection
    )
    {
        RotateChars(plan, font, buffer, targetDirection);
        Normalizer.Normalize(plan, buffer, font);
        SetupMasks(plan, font, buffer, userFeatures);

        // Unfortunate to go here, but necessary, as HarfBuzz says.
        if (plan.FallbackMarkPositioning)
        {
            ShapingFallback.RecategorizeMarks(buffer);
        }

        // hb_ot_map_glyphs_fast: the normalizer found every glyph.
        for (int i = 0; i < buffer.Len; i++)
        {
            buffer.Info[i].Codepoint = buffer.Info[i].GlyphIndex;
        }
    }

    private static void SubstitutePlan(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        // hb_ot_layout_substitute_start: GDEF's glyph properties, no ligature properties yet.
        int count = buffer.Len;
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < count; i++)
        {
            info[i].GlyphProps = (ushort)font.Gdef.GetGlyphProps(info[i].Codepoint);
            info[i].LigProps = 0;
        }

        if (plan.FallbackGlyphClasses)
        {
            SynthesizeGlyphClasses(buffer);
        }

        LookupApplier.Substitute(plan, font, buffer);
    }

    // Glyph classes from Unicode for a font without GDEF classes. Default ignorables are never marks: Uniscribe treats
    // the Mongolian variation selectors and COMBINING GRAPHEME JOINER as non-marks.
    private static void SynthesizeGlyphClasses(ShapingBuffer buffer)
    {
        int count = buffer.Len;
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < count; i++)
        {
            bool mark =
                UnicodeProps.GetGeneralCategory(info[i]) == GeneralCategory.Mn && !UnicodeProps.IsDefaultIgnorable(info[i]);
            info[i].GlyphProps = (ushort)(mark ? GlyphProps.Mark : GlyphProps.BaseGlyph);
        }
    }

    private static void Position(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        buffer.ClearPositions();
        PositionDefault(font, buffer);
        PositionPlan(plan, font, buffer);

        if (Directions.IsBackward(buffer.Direction))
        {
            buffer.Reverse();
        }
    }

    private static void PositionDefault(ShapingFont font, ShapingBuffer buffer)
    {
        int count = buffer.Len;
        GlyphInfo[] info = buffer.Info;
        GlyphPosition[] pos = buffer.Pos;
        if (Directions.IsHorizontal(buffer.Direction))
        {
            for (int i = 0; i < count; i++)
            {
                pos[i].XAdvance = buffer.Metrics.GetHorizontalAdvance(info[i].Codepoint);
            }
        }
        else
        {
            for (int i = 0; i < count; i++)
            {
                pos[i].YAdvance = -buffer.Metrics.GetVerticalAdvance(info[i].Codepoint);
                (float x, float y) = buffer.Metrics.GetVerticalOrigin(info[i].Codepoint);
                pos[i].XOffset -= x;
                pos[i].YOffset -= y;
            }
        }

        if ((buffer.ScratchFlags & ScratchFlags.HasSpaceFallback) != 0)
        {
            ShapingFallback.Spaces(font, buffer);
        }
    }

    // hb_ot_position_plan. The OpenType font functions have no horizontal origins, so none are added or taken away.
    private static void PositionPlan(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        // With no GPOS and a forward run, a zeroed mark keeps its place over the glyph before it.
        bool adjustOffsetsWhenZeroing = plan.AdjustMarkPositioningWhenZeroing && Directions.IsForward(buffer.Direction);

        // GPOS::position_start.
        for (int i = 0; i < buffer.Len; i++)
        {
            buffer.Pos[i].AttachChain = 0;
            buffer.Pos[i].AttachType = 0;
        }

        if (plan.ZeroMarks && plan.Shaper.ZeroWidthMarks == ZeroWidthMarks.ByGdefEarly)
        {
            ZeroMarkWidthsByGdef(buffer, adjustOffsetsWhenZeroing);
        }

        // hb_ot_shape_plan_t::position. Fallback kerning asks the font functions for kerning, which HarfBuzz's OpenType
        // functions do not give, so it does nothing (ApplyFallbackKern).
        if (plan.ApplyGpos)
        {
            LookupApplier.Position(plan, font, buffer);
        }

        if (plan.ApplyKern)
        {
            font.Kern.Apply(plan, font, buffer);
        }

        if (plan.ZeroMarks && plan.Shaper.ZeroWidthMarks == ZeroWidthMarks.ByGdefLate)
        {
            ZeroMarkWidthsByGdef(buffer, adjustOffsetsWhenZeroing);
        }

        // Finish off, in this order; GPOS::position_finish_advances does nothing.
        ZeroWidthDefaultIgnorables(buffer);
        PositioningLookups.PositionFinishOffsets(font, buffer);

        if (plan.FallbackMarkPositioning)
        {
            ShapingFallback.PositionMarks(plan, buffer, adjustOffsetsWhenZeroing);
        }
    }

    private static void ZeroMarkWidthsByGdef(ShapingBuffer buffer, bool adjustOffsets)
    {
        int count = buffer.Len;
        for (int i = 0; i < count; i++)
        {
            if (UnicodeProps.IsMarkGlyph(buffer.Info[i]))
            {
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
    }

    private static void ZeroWidthDefaultIgnorables(ShapingBuffer buffer)
    {
        if (
            (buffer.ScratchFlags & ScratchFlags.HasDefaultIgnorables) == 0
            || (buffer.Flags & (ShapingFlags.PreserveDefaultIgnorables | ShapingFlags.RemoveDefaultIgnorables)) != 0
        )
        {
            return;
        }

        bool horizontal = Directions.IsHorizontal(buffer.Direction);
        for (int i = 0; i < buffer.Len; i++)
        {
            if (UnicodeProps.IsDefaultIgnorable(buffer.Info[i]))
            {
                ref GlyphPosition pos = ref buffer.Pos[i];
                pos.XAdvance = 0;
                pos.YAdvance = 0;
                if (horizontal)
                {
                    pos.XOffset = 0;
                }
                else
                {
                    pos.YOffset = 0;
                }
            }
        }
    }

    private static void SubstitutePost(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        HideDefaultIgnorables(buffer, font);

        if (plan.Shaper.HasPostprocessGlyphs)
        {
            plan.Shaper.PostprocessGlyphs(plan, buffer, font);
        }
    }

    private static void HideDefaultIgnorables(ShapingBuffer buffer, ShapingFont font)
    {
        if (
            (buffer.ScratchFlags & ScratchFlags.HasDefaultIgnorables) == 0
            || (buffer.Flags & ShapingFlags.PreserveDefaultIgnorables) != 0
        )
        {
            return;
        }

        int invisible = buffer.Invisible;
        if (
            (buffer.Flags & ShapingFlags.RemoveDefaultIgnorables) == 0
            && (invisible != 0 || font.TryGetNominalGlyph(' ', out invisible))
        )
        {
            // A zero-advance invisible glyph in their place.
            for (int i = 0; i < buffer.Len; i++)
            {
                if (UnicodeProps.IsDefaultIgnorable(buffer.Info[i]))
                {
                    buffer.Info[i].Codepoint = invisible;
                }
            }
        }
        else
        {
            buffer.DeleteGlyphsInplace(static info => UnicodeProps.IsDefaultIgnorable(info));
        }
    }

    // hb_propagate_flags: every glyph of a cluster carries the cluster's flags.
    private static void PropagateFlags(ShapingBuffer buffer)
    {
        if ((buffer.ScratchFlags & ScratchFlags.HasGlyphFlags) == 0)
        {
            return;
        }

        bool flipTatweel = (buffer.Flags & ShapingFlags.ProduceSafeToInsertTatweel) != 0;
        bool clearConcat = (buffer.Flags & ShapingFlags.ProduceUnsafeToConcat) == 0;
        GlyphInfo[] info = buffer.Info;
        for (int start = 0, end; start < buffer.Len; start = end)
        {
            end = buffer.GroupEnd(start, ShapingBuffer.SameCluster);
            uint mask = 0;
            for (int i = start; i < end; i++)
            {
                mask |= info[i].Mask & GlyphFlag.Defined;
            }

            if (flipTatweel)
            {
                if ((mask & GlyphFlag.UnsafeToBreak) != 0)
                {
                    mask &= ~GlyphFlag.SafeToInsertTatweel;
                }

                if ((mask & GlyphFlag.SafeToInsertTatweel) != 0)
                {
                    mask |= GlyphFlag.UnsafeToBreak | GlyphFlag.UnsafeToConcat;
                }
            }

            if (clearConcat)
            {
                mask &= ~GlyphFlag.UnsafeToConcat;
            }

            for (int i = start; i < end; i++)
            {
                info[i].Mask = mask;
            }
        }
    }
}
