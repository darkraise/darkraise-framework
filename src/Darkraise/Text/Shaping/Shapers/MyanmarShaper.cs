// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shaper-myanmar.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping.Shapers;

// _hb_ot_shaper_myanmar: Myanmar syllables under the 'mym2' tag, each sorted by position (kinzi, pre-base medial
// and left matra first) before the basic features.
internal sealed class MyanmarShaper : ComplexShaper
{
    // CONSONANT_FLAGS_MYANMAR: CM is deliberately not one.
    private const uint ConsonantFlags =
        (1u << MyanmarMachine.C)
        | (1u << MyanmarMachine.CS)
        | (1u << MyanmarMachine.Ra)
        | (1u << MyanmarMachine.IV)
        | (1u << MyanmarMachine.GB)
        | (1u << MyanmarMachine.DOTTEDCIRCLE);

    // The basic features, applied in order, one at a time, after reordering, constrained to the syllable.
    private static readonly uint[] BasicFeatures =
    [
        ShapePlan.Tag("rphf"),
        ShapePlan.Tag("pref"),
        ShapePlan.Tag("blwf"),
        ShapePlan.Tag("pstf"),
    ];

    // The other features, applied all at once, after clearing syllables.
    private static readonly uint[] OtherFeatures =
    [
        ShapePlan.Tag("pres"),
        ShapePlan.Tag("abvs"),
        ShapePlan.Tag("blws"),
        ShapePlan.Tag("psts"),
    ];

    private static readonly PauseFunc SetupSyllablesPause = SetupSyllables;
    private static readonly PauseFunc ReorderPause = Reorder;

    public static MyanmarShaper Instance { get; } = new();

    private MyanmarShaper() { }

    public override string Name => "myanmar";

    public override bool HasCollectFeatures => true;

    public override bool HasSetupMasks => true;

    public override NormalizationMode NormalizationPreference => NormalizationMode.ComposedDiacriticsNoShortCircuit;

    public override ZeroWidthMarks ZeroWidthMarks => ZeroWidthMarks.ByGdefEarly;

    public override bool FallbackPosition => false;

    // collect_features_myanmar.
    public override void CollectFeatures(ShapePlanner planner)
    {
        FeatureMapBuilder map = planner.Map;

        // Do this before any lookups have been applied.
        map.AddGsubPause(SetupSyllablesPause);

        map.EnableFeature(ShapePlan.Tag("locl"), FeatureFlags.PerSyllable);

        // The Indic specs do not require ccmp, but we apply it here since if there is a use of it, it's typically at
        // the beginning.
        map.EnableFeature(ShapePlan.Tag("ccmp"), FeatureFlags.PerSyllable);

        map.AddGsubPause(ReorderPause);

        foreach (uint tag in BasicFeatures)
        {
            map.EnableFeature(tag, FeatureFlags.ManualZwj | FeatureFlags.PerSyllable);
            map.AddGsubPause(null);
        }

        // hb_syllabic_clear_var's pause, which only releases a buffer variable.
        map.AddGsubPause(null);

        foreach (uint tag in OtherFeatures)
        {
            map.EnableFeature(tag, FeatureFlags.ManualZwj);
        }
    }

    // setup_masks_myanmar: no masks, only the characters' categories.
    public override void SetupMasks(ShapePlan plan, ShapingBuffer buffer, ShapingFont font)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            info[i].ShaperCategory = (byte)(UnicodeProperties.GetIndicCategories(info[i].Codepoint) & 0xFF);
        }
    }

    private static bool IsConsonant(in GlyphInfo info) =>
        // If it ligated, all bets are off.
        !UnicodeProps.IsLigated(info) && (IndicShaper.Flag(info.ShaperCategory) & ConsonantFlags) != 0;

    private static bool SetupSyllables(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        Syllabic.FindSyllables(MyanmarMachine.Machine, buffer);
        return false;
    }

    // reorder_myanmar.
    private static bool Reorder(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        bool changed = Syllabic.InsertDottedCircles(font, buffer, MyanmarMachine.BrokenCluster, MyanmarMachine.DOTTEDCIRCLE);

        for (int start = 0, end; start < buffer.Len; start = end)
        {
            end = Syllabic.NextSyllable(buffer, start);

            // Dotted circles are already in the broken clusters, which reorder as consonant syllables.
            if ((buffer.Info[start].Syllable & 0x0F) is MyanmarMachine.ConsonantSyllable or MyanmarMachine.BrokenCluster)
            {
                InitialReorderingConsonantSyllable(buffer, start, end);
            }
        }

        return changed;
    }

    // initial_reordering_consonant_syllable, after
    // https://docs.microsoft.com/en-us/typography/script-development/myanmar.
    private static void InitialReorderingConsonantSyllable(ShapingBuffer buffer, int start, int end)
    {
        GlyphInfo[] info = buffer.Info;

        int baseIndex = end;
        bool hasReph = false;
        {
            int limit = start;
            if (
                start + 3 <= end
                && info[start].ShaperCategory == MyanmarMachine.Ra
                && info[start + 1].ShaperCategory == MyanmarMachine.As
                && info[start + 2].ShaperCategory == MyanmarMachine.H
            )
            {
                limit += 3;
                baseIndex = start;
                hasReph = true;
            }

            if (!hasReph)
            {
                baseIndex = limit;
            }

            for (int i = limit; i < end; i++)
            {
                if (IsConsonant(info[i]))
                {
                    baseIndex = i;
                    break;
                }
            }
        }

        // Reorder!
        {
            int i = start;
            for (; i < start + (hasReph ? 3 : 0); i++)
            {
                info[i].ShaperPosition = OtPosition.AfterMain;
            }

            for (; i < baseIndex; i++)
            {
                info[i].ShaperPosition = OtPosition.PreC;
            }

            if (i < end)
            {
                info[i].ShaperPosition = OtPosition.BaseC;
                i++;
            }

            // The following loop may be ugly, but it implements all of Myanmar reordering!
            byte position = OtPosition.AfterMain;
            for (; i < end; i++)
            {
                byte category = info[i].ShaperCategory;
                if (category == MyanmarMachine.MR) // Pre-base reordering
                {
                    info[i].ShaperPosition = OtPosition.PreC;
                }
                else if (category == MyanmarMachine.VPre) // Left matra
                {
                    info[i].ShaperPosition = OtPosition.PreM;
                }
                else if (category == MyanmarMachine.VS)
                {
                    info[i].ShaperPosition = info[i - 1].ShaperPosition;
                }
                else if (position == OtPosition.AfterMain && category == MyanmarMachine.VBlw)
                {
                    position = OtPosition.BelowC;
                    info[i].ShaperPosition = position;
                }
                else if (position == OtPosition.BelowC && category == MyanmarMachine.A)
                {
                    info[i].ShaperPosition = OtPosition.BeforeSub;
                }
                else if (position == OtPosition.BelowC && category == MyanmarMachine.VBlw)
                {
                    info[i].ShaperPosition = position;
                }
                else if (position == OtPosition.BelowC && category != MyanmarMachine.A)
                {
                    position = OtPosition.AfterSub;
                    info[i].ShaperPosition = position;
                }
                else
                {
                    info[i].ShaperPosition = position;
                }
            }
        }

        // Sit tight, rock 'n roll!
        buffer.Sort(start, end, static (a, b) => a.ShaperPosition - b.ShaperPosition);

        // Flip left-matra sequence.
        int firstLeftMatra = end;
        int lastLeftMatra = end;
        for (int i = start; i < end; i++)
        {
            if (info[i].ShaperPosition == OtPosition.PreM)
            {
                if (firstLeftMatra == end)
                {
                    firstLeftMatra = i;
                }

                lastLeftMatra = i;
            }
        }

        // https://github.com/harfbuzz/harfbuzz/issues/3863
        if (firstLeftMatra < lastLeftMatra)
        {
            // No need to merge clusters, done already?
            buffer.ReverseRange(firstLeftMatra, lastLeftMatra + 1);

            // Reverse back VS, etc.
            int i = firstLeftMatra;
            for (int j = i; j <= lastLeftMatra; j++)
            {
                if (info[j].ShaperCategory == MyanmarMachine.VPre)
                {
                    buffer.ReverseRange(i, j + 1);
                    i = j + 1;
                }
            }
        }
    }
}

// _hb_ot_shaper_myanmar_zawgyi: the Zawgyi encoding, shaped with no normalization, no marks zeroed and nothing more.
internal sealed class MyanmarZawgyiShaper : ComplexShaper
{
    public static MyanmarZawgyiShaper Instance { get; } = new();

    private MyanmarZawgyiShaper() { }

    public override string Name => "myanmar_zawgyi";

    public override NormalizationMode NormalizationPreference => NormalizationMode.None;

    public override ZeroWidthMarks ZeroWidthMarks => ZeroWidthMarks.None;

    public override bool FallbackPosition => false;
}
