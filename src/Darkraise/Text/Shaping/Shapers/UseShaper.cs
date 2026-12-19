// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shaper-use.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using Darkraise.Text.Shaping.OpenType;
using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping.Shapers;

// _hb_ot_shaper_use: the Universal Shaping Engine (https://docs.microsoft.com/en-us/typography/script-development/use).
// The joining USE scripts take the Arabic joining masks in place of the topographical ones.
internal sealed class UseShaper : ComplexShaper
{
    // use_basic_features: applied all at once, before reordering, constrained to the syllable.
    private static readonly uint[] BasicFeatures =
    [
        ShapePlan.Tag("rkrf"),
        ShapePlan.Tag("abvf"),
        ShapePlan.Tag("blwf"),
        ShapePlan.Tag("half"),
        ShapePlan.Tag("pstf"),
        ShapePlan.Tag("vatu"),
        ShapePlan.Tag("cjct"),
    ];

    // use_topographical_features, in the order of the joining forms below.
    private static readonly uint[] TopographicalFeatures =
    [
        ShapePlan.Tag("isol"),
        ShapePlan.Tag("init"),
        ShapePlan.Tag("medi"),
        ShapePlan.Tag("fina"),
    ];

    // joining_form_t.
    private const int FormIsol = 0;
    private const int FormInit = 1;
    private const int FormMedi = 2;
    private const int FormFina = 3;
    private const int FormNone = 4;

    // use_other_features: applied all at once, after reordering and clearing syllables.
    private static readonly uint[] OtherFeatures =
    [
        ShapePlan.Tag("abvs"),
        ShapePlan.Tag("blws"),
        ShapePlan.Tag("haln"),
        ShapePlan.Tag("pres"),
        ShapePlan.Tag("psts"),
    ];

    // POST_BASE_FLAGS64.
    private const ulong PostBaseFlags =
        (1UL << UseMachine.FAbv)
        | (1UL << UseMachine.FBlw)
        | (1UL << UseMachine.FPst)
        | (1UL << UseMachine.FMAbv)
        | (1UL << UseMachine.FMBlw)
        | (1UL << UseMachine.FMPst)
        | (1UL << UseMachine.MAbv)
        | (1UL << UseMachine.MBlw)
        | (1UL << UseMachine.MPst)
        | (1UL << UseMachine.MPre)
        | (1UL << UseMachine.VAbv)
        | (1UL << UseMachine.VBlw)
        | (1UL << UseMachine.VPst)
        | (1UL << UseMachine.VPre)
        | (1UL << UseMachine.VMAbv)
        | (1UL << UseMachine.VMBlw)
        | (1UL << UseMachine.VMPst)
        | (1UL << UseMachine.VMPre);

    private static readonly PauseFunc SetupSyllablesPause = SetupSyllables;
    private static readonly PauseFunc ClearSubstitutionFlagsPause = ClearSubstitutionFlags;
    private static readonly PauseFunc RecordRphfPause = RecordRphf;
    private static readonly PauseFunc RecordPrefPause = RecordPref;
    private static readonly PauseFunc ReorderPause = Reorder;

    public static UseShaper Instance { get; } = new();

    private UseShaper() { }

    public override string Name => "use";

    public override bool HasCollectFeatures => true;

    public override bool HasPreprocessText => true;

    public override bool HasSetupMasks => true;

    public override NormalizationMode NormalizationPreference => NormalizationMode.ComposedDiacriticsNoShortCircuit;

    public override ZeroWidthMarks ZeroWidthMarks => ZeroWidthMarks.ByGdefEarly;

    public override bool FallbackPosition => false;

    // collect_features_use.
    public override void CollectFeatures(ShapePlanner planner)
    {
        FeatureMapBuilder map = planner.Map;

        // Do this before any lookups have been applied.
        map.AddGsubPause(SetupSyllablesPause);

        // "Default glyph pre-processing group"
        map.EnableFeature(ShapePlan.Tag("locl"), FeatureFlags.PerSyllable);
        map.EnableFeature(ShapePlan.Tag("ccmp"), FeatureFlags.PerSyllable);
        map.EnableFeature(ShapePlan.Tag("nukt"), FeatureFlags.PerSyllable);
        map.EnableFeature(ShapePlan.Tag("akhn"), FeatureFlags.ManualZwj | FeatureFlags.PerSyllable);

        // "Reordering group"
        map.AddGsubPause(ClearSubstitutionFlagsPause);
        map.AddFeature(ShapePlan.Tag("rphf"), FeatureFlags.ManualZwj | FeatureFlags.PerSyllable);
        map.AddGsubPause(RecordRphfPause);
        map.AddGsubPause(ClearSubstitutionFlagsPause);
        map.EnableFeature(ShapePlan.Tag("pref"), FeatureFlags.ManualZwj | FeatureFlags.PerSyllable);
        map.AddGsubPause(RecordPrefPause);

        // "Orthographic unit shaping group"
        foreach (uint tag in BasicFeatures)
        {
            map.EnableFeature(tag, FeatureFlags.ManualZwj | FeatureFlags.PerSyllable);
        }

        map.AddGsubPause(ReorderPause);

        // hb_syllabic_clear_var's pause, which only releases a buffer variable.
        map.AddGsubPause(null);

        // "Topographical features"
        foreach (uint tag in TopographicalFeatures)
        {
            map.AddFeature(tag);
        }

        map.AddGsubPause(null);

        // "Standard typographic presentation"
        foreach (uint tag in OtherFeatures)
        {
            map.EnableFeature(tag, FeatureFlags.ManualZwj);
        }
    }

    // data_create_use.
    public override object? CreateData(ShapePlan plan) =>
        new UsePlan(
            plan.Map.Get1Mask(ShapePlan.Tag("rphf")),
            ArabicShaper.HasArabicJoining(plan.Script) ? ArabicShaper.CreatePlan(plan) : null
        );

    // preprocess_text_use.
    public override void PreprocessText(ShapePlan plan, ShapingBuffer buffer, ShapingFont font) =>
        VowelConstraints.Preprocess(buffer);

    // compose_use: avoid recomposing split matras.
    public override bool Compose(Normalizer.Context c, int a, int b, out int ab)
    {
        if (UnicodeProps.IsMark(UnicodeProperties.GetGeneralCategory(a)))
        {
            ab = 0;
            return false;
        }

        return UnicodeProperties.TryCompose(a, b, out ab);
    }

    // setup_masks_use: masks cannot be set up here; the characters' categories are saved for the pauses.
    public override void SetupMasks(ShapePlan plan, ShapingBuffer buffer, ShapingFont font)
    {
        var usePlan = (UsePlan)plan.Data!;

        // Do this before allocating use_category().
        if (usePlan.ArabicPlan is not null)
        {
            ArabicShaper.SetupMasks(usePlan.ArabicPlan, buffer, plan.Script);
        }

        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            info[i].ShaperCategory = UnicodeProperties.GetUseCategory(info[i].Codepoint);
        }
    }

    // setup_syllables_use.
    private static bool SetupSyllables(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        FindSyllables(buffer);
        for (int start = 0, end; start < buffer.Len; start = end)
        {
            end = Syllabic.NextSyllable(buffer, start);
            buffer.UnsafeToBreak(start, end);
        }

        SetupRphfMask(plan, buffer);
        SetupTopographicalMasks(plan, buffer);
        return false;
    }

    // find_syllables_use: the machine skips CGJ, and a ZWNJ whose next glyph other than CGJ is a mark.
    private static void FindSyllables(ShapingBuffer buffer)
    {
        GlyphInfo[] info = buffer.Info;
        int length = buffer.Len;
        int[] map = ArrayPool<int>.Shared.Rent(length + 1);
        try
        {
            int count = 0;
            for (int i = 0; i < length; i++)
            {
                if (info[i].ShaperCategory == UseMachine.CGJ)
                {
                    continue;
                }

                if (info[i].ShaperCategory == UseMachine.ZWNJ && IsFollowedByMark(info, i, length))
                {
                    continue;
                }

                map[count++] = i;
            }

            map[count] = length;
            if (UseMachine.Machine.FindSyllables(info, map, count))
            {
                buffer.ScratchFlags |= ScratchFlags.HasBrokenSyllable;
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(map);
        }
    }

    private static bool IsFollowedByMark(GlyphInfo[] info, int zwnj, int length)
    {
        for (int i = zwnj + 1; i < length; i++)
        {
            if (info[i].ShaperCategory != UseMachine.CGJ)
            {
                return UnicodeProps.IsUnicodeMark(info[i]);
            }
        }

        return false;
    }

    // setup_rphf_mask.
    private static void SetupRphfMask(ShapePlan plan, ShapingBuffer buffer)
    {
        uint mask = ((UsePlan)plan.Data!).RphfMask;
        if (mask == 0)
        {
            return;
        }

        GlyphInfo[] info = buffer.Info;
        for (int start = 0, end; start < buffer.Len; start = end)
        {
            end = Syllabic.NextSyllable(buffer, start);
            int limit = info[start].ShaperCategory == UseMachine.R ? 1 : Math.Min(3, end - start);
            for (int i = start; i < start + limit; i++)
            {
                info[i].Mask |= mask;
            }
        }
    }

    // setup_topographical_masks.
    private static void SetupTopographicalMasks(ShapePlan plan, ShapingBuffer buffer)
    {
        if (((UsePlan)plan.Data!).ArabicPlan is not null)
        {
            return;
        }

        Span<uint> masks = stackalloc uint[4];
        uint allMasks = 0;
        for (int i = 0; i < 4; i++)
        {
            masks[i] = plan.Map.Get1Mask(TopographicalFeatures[i]);
            if (masks[i] == plan.Map.GlobalMask)
            {
                masks[i] = 0;
            }

            allMasks |= masks[i];
        }

        if (allMasks == 0)
        {
            return;
        }

        uint otherMasks = ~allMasks;
        int lastStart = 0;
        int lastForm = FormNone;
        GlyphInfo[] info = buffer.Info;
        for (int start = 0, end; start < buffer.Len; start = end)
        {
            end = Syllabic.NextSyllable(buffer, start);
            switch (info[start].Syllable & 0x0F)
            {
                case UseMachine.HieroglyphCluster:
                case UseMachine.NonCluster:
                    // These don't join.
                    lastForm = FormNone;
                    break;
                default:
                    bool join = lastForm is FormFina or FormIsol;
                    if (join)
                    {
                        // Fix up the previous syllable's form.
                        lastForm = lastForm == FormFina ? FormMedi : FormInit;
                        for (int i = lastStart; i < start; i++)
                        {
                            info[i].Mask = (info[i].Mask & otherMasks) | masks[lastForm];
                        }
                    }

                    // The form of this syllable.
                    lastForm = join ? FormFina : FormIsol;
                    for (int i = start; i < end; i++)
                    {
                        info[i].Mask = (info[i].Mask & otherMasks) | masks[lastForm];
                    }

                    break;
            }

            lastStart = start;
        }
    }

    // _hb_clear_substitution_flags.
    private static bool ClearSubstitutionFlags(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            info[i].GlyphProps &= unchecked((ushort)~GlyphProps.Substituted);
        }

        return false;
    }

    // record_rphf_use: a substituted repha is marked USE(R).
    private static bool RecordRphf(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        uint mask = ((UsePlan)plan.Data!).RphfMask;
        if (mask == 0)
        {
            return false;
        }

        GlyphInfo[] info = buffer.Info;
        for (int start = 0, end; start < buffer.Len; start = end)
        {
            end = Syllabic.NextSyllable(buffer, start);
            for (int i = start; i < end && (info[i].Mask & mask) != 0; i++)
            {
                if (UnicodeProps.IsSubstituted(info[i]))
                {
                    info[i].ShaperCategory = UseMachine.R;
                    break;
                }
            }
        }

        return false;
    }

    // record_pref_use: a substituted pref is marked VPre, as they behave the same way.
    private static bool RecordPref(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        GlyphInfo[] info = buffer.Info;
        for (int start = 0, end; start < buffer.Len; start = end)
        {
            end = Syllabic.NextSyllable(buffer, start);
            for (int i = start; i < end; i++)
            {
                if (UnicodeProps.IsSubstituted(info[i]))
                {
                    info[i].ShaperCategory = UseMachine.VPre;
                    break;
                }
            }
        }

        return false;
    }

    // reorder_use.
    private static bool Reorder(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        bool changed = Syllabic.InsertDottedCircles(font, buffer, UseMachine.BrokenCluster, UseMachine.B, UseMachine.R);
        for (int start = 0, end; start < buffer.Len; start = end)
        {
            end = Syllabic.NextSyllable(buffer, start);
            ReorderSyllable(buffer, start, end);
        }

        return changed;
    }

    private static bool IsHalant(in GlyphInfo info) =>
        (info.ShaperCategory is UseMachine.H or UseMachine.HVM or UseMachine.IS) && !UnicodeProps.IsLigated(info);

    // reorder_syllable_use.
    private static void ReorderSyllable(ShapingBuffer buffer, int start, int end)
    {
        GlyphInfo[] info = buffer.Info;

        // Only a few syllable types need reordering.
        if (
            (info[start].Syllable & 0x0F)
            is not (
                UseMachine.ViramaTerminatedCluster
                or UseMachine.SakotTerminatedCluster
                or UseMachine.StandardCluster
                or UseMachine.SymbolCluster
                or UseMachine.BrokenCluster
            )
        )
        {
            return;
        }

        // Move things forward.
        if (info[start].ShaperCategory == UseMachine.R && end - start > 1)
        {
            // Got a repha. Reorder it towards the end, but before the first post-base glyph.
            for (int i = start + 1; i < end; i++)
            {
                bool isPostBaseGlyph = (Flag64(info[i].ShaperCategory) & PostBaseFlags) != 0 || IsHalant(info[i]);
                if (isPostBaseGlyph || i == end - 1)
                {
                    // If we hit a post-base glyph, move before it; otherwise move to the end. Shift things in between
                    // backward.
                    if (isPostBaseGlyph)
                    {
                        i--;
                    }

                    buffer.MergeClusters(start, i + 1);
                    GlyphInfo t = info[start];
                    buffer.ConsumeOperations(1L + (i - start));
                    Array.Copy(info, start + 1, info, start, i - start);
                    info[i] = t;
                    break;
                }
            }
        }

        // Move things back.
        int j = start;
        for (int i = start; i < end; i++)
        {
            if (IsHalant(info[i]))
            {
                // If we hit a halant, move after it; otherwise move to the beginning, and shift things in between
                // forward.
                j = i + 1;
            }
            else if (
                info[i].ShaperCategory is UseMachine.VPre or UseMachine.VMPre
                // Only move the first component of a MultipleSubst.
                && LigatureProps.GetLigComp(info[i]) == 0
                && j < i
            )
            {
                buffer.MergeClusters(j, i + 1);
                GlyphInfo t = info[i];
                buffer.ConsumeOperations(1L + (i - j));
                Array.Copy(info, j, info, j + 1, i - j);
                info[j] = t;
            }
        }
    }

    // FLAG64_UNSAFE.
    private static ulong Flag64(byte category) => category < 64 ? 1UL << category : 0;

    // use_shape_plan_t.
    private sealed record UsePlan(uint RphfMask, ArabicPlan? ArabicPlan);
}
