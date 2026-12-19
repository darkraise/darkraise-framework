// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shaper-arabic.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Shaping.OpenType;
using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping.Shapers;

// _hb_ot_shaper_arabic: the joining scripts (Arabic, Syriac, Mongolian, N'Ko and the others HarfBuzz sends here). The
// joining state machine picks isol, fina, fin2, fin3, medi, med2 or init per character; stch stretches what it
// multiplied; fonts without those features in Arabic take the presentation-form fallback (ArabicFallback).
internal sealed class ArabicShaper : ComplexShaper
{
    // HarfBuzz's joining types and groups, the columns of the state table; T and X are not columns.
    private const int JoiningU = 0;
    private const int JoiningR = 2;
    private const int JoiningT = 7;
    private const int JoiningX = 8;

    // arabic_action_t: the features' order, then the stch actions sharing the byte.
    private const byte Isol = 0;
    private const byte Fina = 1;
    private const byte Fin2 = 2;
    private const byte Fin3 = 3;
    private const byte Medi = 4;
    private const byte Med2 = 5;
    private const byte Init = 6;
    private const byte None = 7;
    private const byte StchFixed = 8;
    private const byte StchRepeating = 9;

    private const int FeatureCount = None;

    private const ScratchFlags HasStch = ScratchFlags.Shaper0;

    // HB_MODIFIED_COMBINING_CLASS_CCC22 and CCC26.
    private const int ModifiedClassCcc22 = 25;
    private const int ModifiedClassCcc26 = 26;

    private static readonly uint[] Features =
    [
        ShapePlan.Tag("isol"),
        ShapePlan.Tag("fina"),
        ShapePlan.Tag("fin2"),
        ShapePlan.Tag("fin3"),
        ShapePlan.Tag("medi"),
        ShapePlan.Tag("med2"),
        ShapePlan.Tag("init"),
    ];

    // arabic_state_table: per state and joining column, the previous character's action, the current one's and the
    // next state.
    private static readonly (byte Prev, byte Curr, byte Next)[,] StateTable =
    {
        // State 0: prev was U, not willing to join.
        { (None, None, 0), (None, Isol, 2), (None, Isol, 1), (None, Isol, 2), (None, Isol, 1), (None, Isol, 6) },
        // State 1: prev was R or ISOL/ALAPH, not willing to join.
        { (None, None, 0), (None, Isol, 2), (None, Isol, 1), (None, Isol, 2), (None, Fin2, 5), (None, Isol, 6) },
        // State 2: prev was D/L in ISOL form, willing to join.
        { (None, None, 0), (None, Isol, 2), (Init, Fina, 1), (Init, Fina, 3), (Init, Fina, 4), (Init, Fina, 6) },
        // State 3: prev was D in FINA form, willing to join.
        { (None, None, 0), (None, Isol, 2), (Medi, Fina, 1), (Medi, Fina, 3), (Medi, Fina, 4), (Medi, Fina, 6) },
        // State 4: prev was FINA ALAPH, not willing to join.
        { (None, None, 0), (None, Isol, 2), (Med2, Isol, 1), (Med2, Isol, 2), (Med2, Fin2, 5), (Med2, Isol, 6) },
        // State 5: prev was FIN2/FIN3 ALAPH, not willing to join.
        { (None, None, 0), (None, Isol, 2), (Isol, Isol, 1), (Isol, Isol, 2), (Isol, Fin2, 5), (Isol, Isol, 6) },
        // State 6: prev was DALATH/RISH, not willing to join.
        { (None, None, 0), (None, Isol, 2), (None, Isol, 1), (None, Isol, 2), (None, Fin3, 5), (None, Isol, 6) },
    };

    // modifier_combining_marks (UTR #53): the marks reordered to the front of their combining class.
    private static readonly int[] ModifierCombiningMarks =
    [
        0x0654,
        0x0655,
        0x0658,
        0x06DC,
        0x06E3,
        0x06E7,
        0x06E8,
        0x08CA,
        0x08CB,
        0x08CD,
        0x08CE,
        0x08CF,
        0x08D3,
        0x08F3,
    ];

    private static readonly PauseFunc RecordStchPause = RecordStch;
    private static readonly PauseFunc FallbackShapePause = FallbackShape;

    public static ArabicShaper Instance { get; } = new();

    private ArabicShaper() { }

    public override string Name => "arabic";

    public override bool HasCollectFeatures => true;

    public override bool HasPostprocessGlyphs => true;

    public override bool HasSetupMasks => true;

    public override bool HasReorderMarks => true;

    // collect_features_arabic: the features in the specification's order, with the pauses between them.
    public override void CollectFeatures(ShapePlanner planner)
    {
        FeatureMapBuilder map = planner.Map;

        map.EnableFeature(ShapePlan.Tag("stch"));
        map.AddGsubPause(RecordStchPause);

        map.EnableFeature(ShapePlan.Tag("ccmp"), FeatureFlags.ManualZwj);
        map.EnableFeature(ShapePlan.Tag("locl"), FeatureFlags.ManualZwj);

        map.AddGsubPause(null);

        for (int i = 0; i < FeatureCount; i++)
        {
            bool hasFallback = planner.Script == UnicodeScript.Arabic && !IsSyriac(Features[i]);
            map.AddFeature(Features[i], FeatureFlags.ManualZwj | (hasFallback ? FeatureFlags.HasFallback : FeatureFlags.None));
            map.AddGsubPause(null);
        }

        // HarfBuzz's deallocate_buffer_var pause only releases a debugging allocation.
        map.AddGsubPause(null);

        // A ZWJ means "do not ligate" in Arabic as a ZWNJ does, so the ligating features take ZWJ by hand.
        map.EnableFeature(ShapePlan.Tag("rlig"), FeatureFlags.ManualZwj | FeatureFlags.HasFallback);

        if (planner.Script == UnicodeScript.Arabic)
        {
            map.AddGsubPause(FallbackShapePause);
        }

        map.EnableFeature(ShapePlan.Tag("calt"), FeatureFlags.ManualZwj);
        if (!map.HasFeature(ShapePlan.Tag("rclt")))
        {
            map.AddGsubPause(null);
        }

        map.EnableFeature(ShapePlan.Tag("liga"), FeatureFlags.ManualZwj);
        map.EnableFeature(ShapePlan.Tag("clig"), FeatureFlags.ManualZwj);

        // cswh stays off, as Windows 8 and later leave it.
        map.EnableFeature(ShapePlan.Tag("mset"), FeatureFlags.ManualZwj);
    }

    public override object? CreateData(ShapePlan plan) => CreatePlan(plan);

    // data_create_arabic; the USE shaper makes one for its joining scripts too.
    public static ArabicPlan CreatePlan(ShapePlan plan)
    {
        var masks = new uint[FeatureCount + 1];
        bool doFallback = plan.Script == UnicodeScript.Arabic;
        for (int i = 0; i < FeatureCount; i++)
        {
            masks[i] = plan.Map.Get1Mask(Features[i]);
            doFallback = doFallback && (IsSyriac(Features[i]) || plan.Map.NeedsFallback(Features[i]));
        }

        return new ArabicPlan(masks, doFallback, plan.Map.Get1Mask(ShapePlan.Tag("stch")) != 0);
    }

    public override void SetupMasks(ShapePlan plan, ShapingBuffer buffer, ShapingFont font) =>
        SetupMasks((ArabicPlan)plan.Data!, buffer, plan.Script);

    // setup_masks_arabic_plan.
    public static void SetupMasks(ArabicPlan arabicPlan, ShapingBuffer buffer, UnicodeScript script)
    {
        Joining(buffer);
        if (script == UnicodeScript.Mongolian)
        {
            MongolianVariationSelectors(buffer);
        }

        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            info[i].Mask |= arabicPlan.Masks[Action(info[i])];
        }
    }

    public override void PostprocessGlyphs(ShapePlan plan, ShapingBuffer buffer, ShapingFont font) => ApplyStch(buffer);

    // reorder_marks_arabic: the modifier combining marks of classes 220 and 230 move to the front of the run, which
    // takes the modified classes 25 and 26, below every Arabic class, so the normalizer still sees the run sorted;
    // fallback mark positioning folds them back to 220 and 230.
    public override void ReorderMarks(ShapePlan plan, ShapingBuffer buffer, int start, int end)
    {
        GlyphInfo[] info = buffer.Info;
        int i = start;
        for (int cc = 220; cc <= 230; cc += 10)
        {
            while (i < end && UnicodeProps.GetModifiedCombiningClass(info[i]) < cc)
            {
                i++;
            }

            if (i == end)
            {
                break;
            }

            if (UnicodeProps.GetModifiedCombiningClass(info[i]) > cc)
            {
                continue;
            }

            int j = i;
            while (j < end && UnicodeProps.GetModifiedCombiningClass(info[j]) == cc && IsModifierCombiningMark(info[j]))
            {
                j++;
            }

            if (i == j)
            {
                continue;
            }

            buffer.MergeClusters(start, j);
            GlyphInfo[] moved = info[i..j];
            buffer.ConsumeOperations(1L + (i - start));
            Array.Copy(info, start, info, start + j - i, i - start);
            moved.CopyTo(info, start);

            int newStart = start + j - i;
            int newClass = cc == 220 ? ModifiedClassCcc22 : ModifiedClassCcc26;
            while (start < newStart)
            {
                UnicodeProps.SetModifiedCombiningClass(ref info[start], newClass);
                start++;
            }

            i = j;
        }
    }

    // The joining scripts: every one the Arabic shaper takes, and the USE scripts that join (has_arabic_joining).
    public static bool HasArabicJoining(UnicodeScript script) =>
        script
            is UnicodeScript.Arabic
                or UnicodeScript.Chorasmian
                or UnicodeScript.HanifiRohingya
                or UnicodeScript.Mandaic
                or UnicodeScript.Manichaean
                or UnicodeScript.Mongolian
                or UnicodeScript.Nko
                or UnicodeScript.OldUyghur
                or UnicodeScript.PhagsPa
                or UnicodeScript.PsalterPahlavi
                or UnicodeScript.Sogdian
                or UnicodeScript.Syriac;

    // FEATURE_IS_SYRIAC: fin2, fin3 and med2.
    private static bool IsSyriac(uint tag) => (byte)tag is (byte)'2' or (byte)'3';

    // arabic_shaping_action(), HarfBuzz's auxiliary shaper byte.
    private static byte Action(in GlyphInfo info) => info.ShaperPosition;

    private static void SetAction(ref GlyphInfo info, byte action) => info.ShaperPosition = action;

    // get_joining_type.
    private static int JoiningType(int u, GeneralCategory category)
    {
        int type = UnicodeProperties.GetArabicJoiningType(u);
        if (type != JoiningX)
        {
            return type;
        }

        return category is GeneralCategory.Mn or GeneralCategory.Me or GeneralCategory.Cf ? JoiningT : JoiningU;
    }

    // arabic_joining: the state machine over the pre-context, the text and the post-context.
    private static void Joining(ShapingBuffer buffer)
    {
        GlyphInfo[] info = buffer.Info;
        int count = buffer.Len;
        int prev = -1;
        int state = 0;

        for (int i = 0; i < buffer.ContextLen[0]; i++)
        {
            int u = buffer.Context[0][i];
            int type = JoiningType(u, UnicodeProperties.GetGeneralCategory(u));
            if (type == JoiningT)
            {
                continue;
            }

            state = StateTable[state, type].Next;
            break;
        }

        for (int i = 0; i < count; i++)
        {
            int type = JoiningType(info[i].Codepoint, UnicodeProps.GetGeneralCategory(info[i]));
            if (type == JoiningT)
            {
                SetAction(ref info[i], None);
                continue;
            }

            (byte prevAction, byte currAction, byte next) = StateTable[state, type];
            if (prevAction != None && prev != -1)
            {
                SetAction(ref info[prev], prevAction);
                buffer.SafeToInsertTatweel(prev, i + 1);
            }
            else if (prev == -1)
            {
                if (type >= JoiningR)
                {
                    buffer.UnsafeToConcatFromOutbuffer(0, i + 1);
                }
            }
            else if (type >= JoiningR || state is >= 2 and <= 5)
            {
                // States 2 to 5 have a possible previous action.
                buffer.UnsafeToConcat(prev, i + 1);
            }

            SetAction(ref info[i], currAction);
            prev = i;
            state = next;
        }

        for (int i = 0; i < buffer.ContextLen[1]; i++)
        {
            int u = buffer.Context[1][i];
            int type = JoiningType(u, UnicodeProperties.GetGeneralCategory(u));
            if (type == JoiningT)
            {
                continue;
            }

            byte prevAction = StateTable[state, type].Prev;
            if (prevAction != None && prev != -1)
            {
                SetAction(ref info[prev], prevAction);
                buffer.SafeToInsertTatweel(prev, buffer.Len);
            }
            else if (prev != -1 && state is >= 2 and <= 5)
            {
                // A run of transparent characters after a joining pre-context has no prev; HarfBuzz's unsigned loop
                // from UINT_MAX does nothing there.
                buffer.UnsafeToConcat(prev, buffer.Len);
            }

            break;
        }
    }

    // mongolian_variation_selectors: the free variation selectors take their base's action.
    private static void MongolianVariationSelectors(ShapingBuffer buffer)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = 1; i < buffer.Len; i++)
        {
            if (info[i].Codepoint is >= 0x180B and <= 0x180D or 0x180F)
            {
                SetAction(ref info[i], Action(info[i - 1]));
            }
        }
    }

    // arabic_fallback_shape: the presentation-form lookups, built once per plan.
    private static bool FallbackShape(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        var arabicPlan = (ArabicPlan)plan.Data!;
        if (!arabicPlan.DoFallback)
        {
            return false;
        }

        ArabicFallback? fallback = arabicPlan.Fallback;
        if (fallback is null)
        {
            ArabicFallback created = ArabicFallback.Create(plan, font);
            fallback = Interlocked.CompareExchange(ref arabicPlan.Fallback, created, null) ?? created;
        }

        fallback.Shape(font, buffer);
        return true;
    }

    // record_stch: stch has just applied; each glyph it multiplied is a fixed tile (even component) or a repeating
    // one (odd component).
    private static bool RecordStch(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        var arabicPlan = (ArabicPlan)plan.Data!;
        if (!arabicPlan.HasStch)
        {
            return false;
        }

        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            if ((info[i].GlyphProps & GlyphProps.Multiplied) != 0)
            {
                int component = LigatureProps.GetLigComp(info[i]);
                SetAction(ref info[i], component % 2 != 0 ? StchRepeating : StchFixed);
                buffer.ScratchFlags |= HasStch;
            }
        }

        return false;
    }

    private static bool IsStch(in GlyphInfo info) => Action(info) is StchFixed or StchRepeating;

    // HB_ARABIC_GENERAL_CATEGORY_IS_WORD.
    private static bool IsWord(GeneralCategory category) =>
        category
            is GeneralCategory.Cn
                or GeneralCategory.Co
                or GeneralCategory.Lm
                or GeneralCategory.Lo
                or GeneralCategory.Mc
                or GeneralCategory.Me
                or GeneralCategory.Mn
                or GeneralCategory.Nd
                or GeneralCategory.Nl
                or GeneralCategory.No
                or GeneralCategory.Sc
                or GeneralCategory.Sk
                or GeneralCategory.Sm
                or GeneralCategory.So;

    // apply_stch: each run of stch tiles fills the width of the rest of its word, the repeating tiles copied as often
    // as it takes. The first pass counts the copies, the second writes the glyphs from the end of the grown buffer.
    // Positions follow HarfBuzz's integer arithmetic, truncating where it divides; the font's scale is never negative
    // here, so HarfBuzz's sign is +1.
    private static void ApplyStch(ShapingBuffer buffer)
    {
        if ((buffer.ScratchFlags & HasStch) == 0)
        {
            return;
        }

        bool rtl = buffer.Direction == ShapingDirection.RightToLeft;
        if (!rtl)
        {
            buffer.Reverse();
        }

        GlyphMetrics metrics = buffer.Metrics;
        long extraGlyphsNeeded = 0;
        for (int step = 0; step <= 1; step++)
        {
            bool cut = step == 1;
            int count = buffer.Len;
            GlyphInfo[] info = buffer.Info;
            GlyphPosition[] pos = buffer.Pos;
            int newLength = (int)(count + extraGlyphsNeeded);
            int j = newLength;
            for (int i = count; i > 0; i--)
            {
                if (!IsStch(info[i - 1]))
                {
                    if (cut)
                    {
                        --j;
                        info[j] = info[i - 1];
                        pos[j] = pos[i - 1];
                    }

                    continue;
                }

                float total = 0;
                float fixedWidth = 0;
                float repeatingWidth = 0;
                int fixedCount = 0;
                int repeatingCount = 0;

                int end = i;
                while (i > 0 && IsStch(info[i - 1]))
                {
                    i--;
                    float width = metrics.GetHorizontalAdvance(info[i].Codepoint);
                    if (Action(info[i]) == StchFixed)
                    {
                        fixedWidth += width;
                        fixedCount++;
                    }
                    else
                    {
                        repeatingWidth += width;
                        repeatingCount++;
                    }
                }

                int start = i;
                int context = i;
                while (
                    context > 0
                    && !IsStch(info[context - 1])
                    && (
                        UnicodeProps.IsDefaultIgnorable(info[context - 1])
                        || IsWord(UnicodeProps.GetGeneralCategory(info[context - 1]))
                    )
                )
                {
                    context--;
                    total += pos[context].XAdvance;
                }

                i++;

                // The additional copies of each repeating tile, capped past the buffer's limit, which Ensure refuses.
                long copies = 0;
                float remaining = total - fixedWidth;
                if (remaining > repeatingWidth && repeatingWidth > 0)
                {
                    copies = (long)Math.Min(Math.Truncate((double)remaining / repeatingWidth), buffer.MaxLength + 1) - 1;
                }

                // An extra repeat squeezed in may fit better.
                float overlap = 0;
                float shortfall = remaining - (repeatingWidth * (copies + 1));
                if (shortfall > 0 && repeatingCount > 0)
                {
                    ++copies;
                    float excess = ((copies + 1) * repeatingWidth) - remaining;
                    if (excess > 0)
                    {
                        overlap = MathF.Truncate(excess / (copies * repeatingCount));
                        remaining = 0;
                    }
                }

                if (!cut)
                {
                    extraGlyphsNeeded += copies * repeatingCount;
                    continue;
                }

                buffer.UnsafeToBreak(context, end);
                float offset = MathF.Truncate(remaining / 2);
                for (int k = end; k > start; k--)
                {
                    float width = metrics.GetHorizontalAdvance(info[k - 1].Codepoint);
                    long repeat = 1;
                    if (Action(info[k - 1]) == StchRepeating)
                    {
                        repeat += copies;
                    }

                    pos[k - 1].XAdvance = 0;
                    for (long n = 0; n < repeat; n++)
                    {
                        if (rtl)
                        {
                            offset -= width;
                            if (n > 0)
                            {
                                offset += overlap;
                            }
                        }

                        pos[k - 1].XOffset = offset;
                        --j;
                        info[j] = info[k - 1];
                        pos[j] = pos[k - 1];

                        if (!rtl)
                        {
                            offset += width;
                            if (n > 0)
                            {
                                offset -= overlap;
                            }
                        }
                    }
                }
            }

            if (!cut)
            {
                buffer.Ensure((int)Math.Min(count + extraGlyphsNeeded, int.MaxValue));
                buffer.ConsumeOperations(extraGlyphsNeeded);
            }
            else
            {
                buffer.Len = newLength;
            }
        }

        if (!rtl)
        {
            buffer.Reverse();
        }
    }

    private static bool IsModifierCombiningMark(in GlyphInfo info) => Array.IndexOf(ModifierCombiningMarks, info.Codepoint) >= 0;
}

// arabic_shape_plan_t: the mask of each joining action (None's is 0), whether the presentation-form fallback runs,
// whether stch is on, and the fallback lookups once a font has built them.
internal sealed class ArabicPlan(uint[] masks, bool doFallback, bool hasStch)
{
    public uint[] Masks { get; } = masks;

    public bool DoFallback { get; } = doFallback;

    public bool HasStch { get; } = hasStch;

    public ArabicFallback? Fallback;
}
