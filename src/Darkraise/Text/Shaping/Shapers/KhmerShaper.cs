// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shaper-khmer.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping.Shapers;

// _hb_ot_shaper_khmer: Khmer syllables, the Coeng,Ro pair and the left matra piece moved to the syllable's start
// before the basic features. HarfBuzz's Uniscribe-bug-compatible mode (HB_OPTIONS, off by default), which also
// disables kern, is not ported.
internal sealed class KhmerShaper : ComplexShaper
{
    // khmer_features' indices.
    private const int Pref = 0;
    private const int Blwf = 1;
    private const int Abvf = 2;
    private const int Pstf = 3;
    private const int Cfar = 4;
    private const int BasicFeatures = 5;

    // khmer_features: the basic features, applied all at once before reordering, constrained to the syllable; then the
    // others, all at once after clearing syllables.
    private static readonly (uint Tag, FeatureFlags Flags)[] Features =
    [
        (ShapePlan.Tag("pref"), FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("blwf"), FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("abvf"), FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("pstf"), FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("cfar"), FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("pres"), FeatureFlags.GlobalManualJoiners),
        (ShapePlan.Tag("abvs"), FeatureFlags.GlobalManualJoiners),
        (ShapePlan.Tag("blws"), FeatureFlags.GlobalManualJoiners),
        (ShapePlan.Tag("psts"), FeatureFlags.GlobalManualJoiners),
    ];

    private static readonly PauseFunc SetupSyllablesPause = SetupSyllables;
    private static readonly PauseFunc ReorderPause = Reorder;

    public static KhmerShaper Instance { get; } = new();

    private KhmerShaper() { }

    public override string Name => "khmer";

    public override bool HasCollectFeatures => true;

    public override bool HasSetupMasks => true;

    public override NormalizationMode NormalizationPreference => NormalizationMode.ComposedDiacriticsNoShortCircuit;

    public override ZeroWidthMarks ZeroWidthMarks => ZeroWidthMarks.None;

    public override bool FallbackPosition => false;

    // collect_features_khmer. Testing suggests that Uniscribe does NOT pause between basic features
    // (https://github.com/harfbuzz/harfbuzz/issues/974).
    public override void CollectFeatures(ShapePlanner planner)
    {
        FeatureMapBuilder map = planner.Map;

        // Do this before any lookups have been applied.
        map.AddGsubPause(SetupSyllablesPause);
        map.AddGsubPause(ReorderPause);

        map.EnableFeature(ShapePlan.Tag("locl"), FeatureFlags.PerSyllable);
        map.EnableFeature(ShapePlan.Tag("ccmp"), FeatureFlags.PerSyllable);

        int i = 0;
        for (; i < BasicFeatures; i++)
        {
            map.AddFeature(Features[i].Tag, Features[i].Flags);
        }

        // https://github.com/harfbuzz/harfbuzz/issues/3531; the pause is hb_syllabic_clear_var's, which only releases
        // a buffer variable.
        map.AddGsubPause(null);

        for (; i < Features.Length; i++)
        {
            map.AddFeature(Features[i].Tag, Features[i].Flags);
        }
    }

    // override_features_khmer: the Khmer spec has 'clig' as part of required shaping features ("Apply feature 'clig'
    // to form ligatures that are desired for typographical correctness."), hence in overrides.
    public override void OverrideFeatures(ShapePlanner planner)
    {
        planner.Map.EnableFeature(ShapePlan.Tag("clig"));
        planner.Map.DisableFeature(ShapePlan.Tag("liga"));
    }

    // data_create_khmer.
    public override object? CreateData(ShapePlan plan)
    {
        var masks = new uint[Features.Length];
        for (int i = 0; i < masks.Length; i++)
        {
            masks[i] = (Features[i].Flags & FeatureFlags.Global) != 0 ? 0 : plan.Map.Get1Mask(Features[i].Tag);
        }

        return masks;
    }

    // decompose_khmer: the split matras without Unicode decompositions.
    public override bool Decompose(Normalizer.Context c, int ab, out int a, out int b)
    {
        switch (ab)
        {
            case 0x17BE:
            case 0x17BF:
            case 0x17C0:
            case 0x17C4:
            case 0x17C5:
                a = 0x17C1;
                b = ab;
                return true;
        }

        return UnicodeProperties.TryDecompose(ab, out a, out b);
    }

    // compose_khmer: avoid recomposing split matras.
    public override bool Compose(Normalizer.Context c, int a, int b, out int ab)
    {
        if (UnicodeProps.IsMark(UnicodeProperties.GetGeneralCategory(a)))
        {
            ab = 0;
            return false;
        }

        return UnicodeProperties.TryCompose(a, b, out ab);
    }

    // setup_masks_khmer: masks cannot be set up here; the characters' categories are saved for the pauses.
    public override void SetupMasks(ShapePlan plan, ShapingBuffer buffer, ShapingFont font)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            info[i].ShaperCategory = (byte)(UnicodeProperties.GetIndicCategories(info[i].Codepoint) & 0xFF);
        }
    }

    private static bool SetupSyllables(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        Syllabic.FindSyllables(KhmerMachine.Machine, buffer);
        return false;
    }

    // reorder_khmer.
    private static bool Reorder(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        bool changed = Syllabic.InsertDottedCircles(font, buffer, KhmerMachine.BrokenCluster, KhmerMachine.DOTTEDCIRCLE);

        var masks = (uint[])plan.Data!;
        for (int start = 0, end; start < buffer.Len; start = end)
        {
            end = Syllabic.NextSyllable(buffer, start);

            // Dotted circles are already in the broken clusters, which reorder as consonant syllables.
            if ((buffer.Info[start].Syllable & 0x0F) is KhmerMachine.ConsonantSyllable or KhmerMachine.BrokenCluster)
            {
                ReorderConsonantSyllable(masks, buffer, start, end);
            }
        }

        return changed;
    }

    // reorder_consonant_syllable, after https://docs.microsoft.com/en-us/typography/script-development/devanagari.
    private static void ReorderConsonantSyllable(uint[] masks, ShapingBuffer buffer, int start, int end)
    {
        GlyphInfo[] info = buffer.Info;

        // Setup masks: post-base.
        uint mask = masks[Blwf] | masks[Abvf] | masks[Pstf];
        for (int i = start + 1; i < end; i++)
        {
            info[i].Mask |= mask;
        }

        int coengs = 0;
        for (int i = start + 1; i < end; i++)
        {
            // When a COENG + (Cons | IndV) combination are found (and subscript count is less than two) the character
            // combination is handled according to the subscript type of the character following the COENG. Subscript
            // Type 2: the COENG + RO characters are reordered to immediately before the base glyph, then assigned to
            // have the 'pref' OpenType feature applied to them.
            if (info[i].ShaperCategory == KhmerMachine.H && coengs <= 2 && i + 1 < end)
            {
                coengs++;

                if (info[i + 1].ShaperCategory == KhmerMachine.Ra)
                {
                    for (int j = 0; j < 2; j++)
                    {
                        info[i + j].Mask |= masks[Pref];
                    }

                    // Move the Coeng,Ro sequence to the start.
                    buffer.MergeClusters(start, i + 2);
                    GlyphInfo t0 = info[i];
                    GlyphInfo t1 = info[i + 1];
                    buffer.ConsumeOperations(1L + (i - start));
                    Array.Copy(info, start, info, start + 2, i - start);
                    info[start] = t0;
                    info[start + 1] = t1;

                    // Mark the subsequent stuff with 'cfar'. This allows distinguishing U+1784,U+17D2,U+179A,U+17D2,
                    // U+1782 from U+1784,U+17D2,U+1782,U+17D2,U+179A with MS Khmer fonts.
                    if (masks[Cfar] != 0)
                    {
                        for (int j = i + 2; j < end; j++)
                        {
                            info[j].Mask |= masks[Cfar];
                        }
                    }

                    coengs = 2; // Done.
                }
            }
            else if (info[i].ShaperCategory == KhmerMachine.VPre)
            {
                // Reorder left matra piece: move to the start.
                buffer.MergeClusters(start, i + 1);
                GlyphInfo t = info[i];
                buffer.ConsumeOperations(1L + (i - start));
                Array.Copy(info, start, info, start + 1, i - start);
                info[start] = t;
            }
        }
    }
}
