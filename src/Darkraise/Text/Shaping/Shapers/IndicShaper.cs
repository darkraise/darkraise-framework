// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shaper-indic.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Shaping.OpenType;
using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping.Shapers;

// ot_position_t (hb-ot-shaper-indic.hh): where a character goes in its syllable, shared by the Indic and Myanmar
// shapers.
internal static class OtPosition
{
    public const byte Start = 0;
    public const byte RaToBecomeReph = 1;
    public const byte PreM = 2;
    public const byte PreC = 3;
    public const byte BaseC = 4;
    public const byte AfterMain = 5;
    public const byte AboveC = 6;
    public const byte BeforeSub = 7;
    public const byte BelowC = 8;
    public const byte AfterSub = 9;
    public const byte BeforePost = 10;
    public const byte PostC = 11;
    public const byte AfterPost = 12;
    public const byte Smvd = 13;
    public const byte End = 14;
}

// _hb_ot_shaper_indic: Devanagari, Bengali, Gurmukhi, Gujarati, Oriya, Tamil, Telugu, Kannada and Malayalam under
// their OpenType tags. Each syllable's base consonant is found and its characters reordered before the basic features
// (initial reordering), and pre-base matras, reph and pre-base-reordering consonants are moved after them (final
// reordering). HarfBuzz's Uniscribe-bug-compatible mode (HB_OPTIONS, off by default) is not ported.
internal sealed class IndicShaper : ComplexShaper
{
    private enum RephMode
    {
        Implicit, // Reph formed out of initial Ra,H sequence.
        Explicit, // Reph formed out of initial Ra,H,ZWJ sequence.
        LogRepha, // Encoded Repha character, needs reordering.
    }

    private enum BlwfMode
    {
        PreAndPost, // Below-forms feature applied to pre-base and post-base.
        PostOnly, // Below-forms feature applied to post-base only.
    }

    // indic_features' indices.
    private const int Rphf = 2;
    private const int Pref = 4;
    private const int Blwf = 5;
    private const int Abvf = 6;
    private const int Half = 7;
    private const int Pstf = 8;
    private const int Init = 11;
    private const int BasicFeatures = Init;

    // CONSONANT_FLAGS_INDIC: vowels and placeholders are treated as consonants, which is safe because a vowel cannot
    // happen in a consonant syllable.
    private const uint ConsonantFlags =
        (1u << IndicMachine.C)
        | (1u << IndicMachine.CS)
        | (1u << IndicMachine.Ra)
        | (1u << IndicMachine.CM)
        | (1u << IndicMachine.V)
        | (1u << IndicMachine.PLACEHOLDER)
        | (1u << IndicMachine.DOTTEDCIRCLE);

    private const uint JoinerFlags = (1u << IndicMachine.ZWJ) | (1u << IndicMachine.ZWNJ);

    // indic_configs: per script, whether it has an old-spec tag, its virama and its reph and blwf behaviour; the first
    // is the default, under HB_SCRIPT_INVALID.
    private static readonly Config[] Configs =
    [
        new(default, false, 0, OtPosition.BeforePost, RephMode.Implicit, BlwfMode.PreAndPost),
        new(UnicodeScript.Devanagari, true, 0x094D, OtPosition.BeforePost, RephMode.Implicit, BlwfMode.PreAndPost),
        new(UnicodeScript.Bengali, true, 0x09CD, OtPosition.AfterSub, RephMode.Implicit, BlwfMode.PreAndPost),
        new(UnicodeScript.Gurmukhi, true, 0x0A4D, OtPosition.BeforeSub, RephMode.Implicit, BlwfMode.PreAndPost),
        new(UnicodeScript.Gujarati, true, 0x0ACD, OtPosition.BeforePost, RephMode.Implicit, BlwfMode.PreAndPost),
        new(UnicodeScript.Oriya, true, 0x0B4D, OtPosition.AfterMain, RephMode.Implicit, BlwfMode.PreAndPost),
        new(UnicodeScript.Tamil, true, 0x0BCD, OtPosition.AfterPost, RephMode.Implicit, BlwfMode.PreAndPost),
        new(UnicodeScript.Telugu, true, 0x0C4D, OtPosition.AfterPost, RephMode.Explicit, BlwfMode.PostOnly),
        new(UnicodeScript.Kannada, true, 0x0CCD, OtPosition.AfterPost, RephMode.Implicit, BlwfMode.PostOnly),
        new(UnicodeScript.Malayalam, true, 0x0D4D, OtPosition.AfterMain, RephMode.LogRepha, BlwfMode.PreAndPost),
    ];

    // indic_features: the basic features, applied one at a time after initial reordering, then the others, all at
    // once after final reordering; all constrained to the syllable.
    private static readonly (uint Tag, FeatureFlags Flags)[] Features =
    [
        (ShapePlan.Tag("nukt"), FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("akhn"), FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("rphf"), FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("rkrf"), FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("pref"), FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("blwf"), FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("abvf"), FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("half"), FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("pstf"), FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("vatu"), FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("cjct"), FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("init"), FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("pres"), FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("abvs"), FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("blws"), FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("psts"), FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
        (ShapePlan.Tag("haln"), FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
    ];

    private static readonly PauseFunc SetupSyllablesPause = SetupSyllables;
    private static readonly PauseFunc InitialReorderingPause = InitialReordering;
    private static readonly PauseFunc FinalReorderingPause = FinalReordering;

    public static IndicShaper Instance { get; } = new();

    private IndicShaper() { }

    public override string Name => "indic";

    public override bool HasCollectFeatures => true;

    public override bool HasPreprocessText => true;

    public override bool HasSetupMasks => true;

    public override NormalizationMode NormalizationPreference => NormalizationMode.ComposedDiacriticsNoShortCircuit;

    public override ZeroWidthMarks ZeroWidthMarks => ZeroWidthMarks.None;

    public override bool FallbackPosition => false;

    // collect_features_indic.
    public override void CollectFeatures(ShapePlanner planner)
    {
        FeatureMapBuilder map = planner.Map;

        // Do this before any lookups have been applied.
        map.AddGsubPause(SetupSyllablesPause);

        map.EnableFeature(ShapePlan.Tag("locl"), FeatureFlags.PerSyllable);

        // The Indic specs do not require ccmp, but we apply it here since if there is a use of it, it's typically at
        // the beginning.
        map.EnableFeature(ShapePlan.Tag("ccmp"), FeatureFlags.PerSyllable);

        int i = 0;
        map.AddGsubPause(InitialReorderingPause);

        for (; i < BasicFeatures; i++)
        {
            map.AddFeature(Features[i].Tag, Features[i].Flags);
            map.AddGsubPause(null);
        }

        map.AddGsubPause(FinalReorderingPause);

        for (; i < Features.Length; i++)
        {
            map.AddFeature(Features[i].Tag, Features[i].Flags);
        }
    }

    // override_features_indic; the pause is hb_syllabic_clear_var's, which only releases a buffer variable.
    public override void OverrideFeatures(ShapePlanner planner)
    {
        planner.Map.DisableFeature(ShapePlan.Tag("liga"));
        planner.Map.AddGsubPause(null);
    }

    // data_create_indic.
    public override object? CreateData(ShapePlan plan)
    {
        Config config = Configs[0];
        for (int i = 1; i < Configs.Length; i++)
        {
            if (plan.Script == Configs[i].Script)
            {
                config = Configs[i];
                break;
            }
        }

        bool isOldSpec = config.HasOldSpec && (plan.Map.ChosenScript[0] & 0xFF) != '2';

        // Use zero-context would_substitute() matching for new-spec of the main Indic scripts, and scripts with one
        // spec only, but not for old-specs. The new-spec for all dual-spec scripts says zero-context matching happens.
        // However, testing with Malayalam shows that old and new spec both allow context. Testing with Bengali new-spec
        // however shows that it doesn't. So, the heuristic here is the way it is. It should *only* be changed, as we
        // discover more cases of what Windows does. DON'T TOUCH OTHERWISE.
        bool zeroContext = !isOldSpec && plan.Script != UnicodeScript.Malayalam;

        var masks = new uint[Features.Length];
        for (int i = 0; i < masks.Length; i++)
        {
            masks[i] = (Features[i].Flags & FeatureFlags.Global) != 0 ? 0 : plan.Map.Get1Mask(Features[i].Tag);
        }

        return new IndicPlan
        {
            Config = config,
            IsOldSpec = isOldSpec,
            Rphf = new WouldSubstituteFeature(plan.Map, ShapePlan.Tag("rphf"), zeroContext),
            Pref = new WouldSubstituteFeature(plan.Map, ShapePlan.Tag("pref"), zeroContext),
            Blwf = new WouldSubstituteFeature(plan.Map, ShapePlan.Tag("blwf"), zeroContext),
            Pstf = new WouldSubstituteFeature(plan.Map, ShapePlan.Tag("pstf"), zeroContext),
            Vatu = new WouldSubstituteFeature(plan.Map, ShapePlan.Tag("vatu"), zeroContext),
            MaskArray = masks,
        };
    }

    // preprocess_text_indic.
    public override void PreprocessText(ShapePlan plan, ShapingBuffer buffer, ShapingFont font) =>
        VowelConstraints.Preprocess(buffer);

    // decompose_indic.
    public override bool Decompose(Normalizer.Context c, int ab, out int a, out int b)
    {
        switch (ab)
        {
            // Don't decompose these.
            case 0x0931: // DEVANAGARI LETTER RRA
            // https://github.com/harfbuzz/harfbuzz/issues/779
            case 0x09DC: // BENGALI LETTER RRA
            case 0x09DD: // BENGALI LETTER RHA
            case 0x0B94: // TAMIL LETTER AU
                a = ab;
                b = 0;
                return false;
        }

        return UnicodeProperties.TryDecompose(ab, out a, out b);
    }

    // compose_indic.
    public override bool Compose(Normalizer.Context c, int a, int b, out int ab)
    {
        // Avoid recomposing split matras.
        if (UnicodeProps.IsMark(UnicodeProperties.GetGeneralCategory(a)))
        {
            ab = 0;
            return false;
        }

        // Composition-exclusion exceptions that we want to recompose.
        if (a == 0x09AF && b == 0x09BC)
        {
            ab = 0x09DF;
            return true;
        }

        return UnicodeProperties.TryCompose(a, b, out ab);
    }

    // setup_masks_indic: masks cannot be set up here; the characters' properties are saved for the pauses.
    public override void SetupMasks(ShapePlan plan, ShapingBuffer buffer, ShapingFont font)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            ushort type = UnicodeProperties.GetIndicCategories(info[i].Codepoint);
            info[i].ShaperCategory = (byte)(type & 0xFF);
            info[i].ShaperPosition = (byte)(type >> 8);
        }
    }

    internal static uint Flag(int category) => category < 32 ? 1u << category : 0;

    private static bool IsOneOf(in GlyphInfo info, uint flags) =>
        // If it ligated, all bets are off.
        !UnicodeProps.IsLigated(info) && (Flag(info.ShaperCategory) & flags) != 0;

    private static bool IsConsonant(in GlyphInfo info) => IsOneOf(info, ConsonantFlags);

    private static bool IsJoiner(in GlyphInfo info) => IsOneOf(info, JoinerFlags);

    private static bool IsHalant(in GlyphInfo info) => IsOneOf(info, 1u << IndicMachine.H);

    private static bool SetupSyllables(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        Syllabic.FindSyllables(IndicMachine.Machine, buffer);
        return false;
    }

    // update_consonant_positions_indic.
    private static void UpdateConsonantPositions(IndicPlan indicPlan, ShapingFont font, ShapingBuffer buffer)
    {
        if (!indicPlan.LoadViramaGlyph(font, out int virama))
        {
            return;
        }

        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            if (info[i].ShaperPosition == OtPosition.BaseC)
            {
                info[i].ShaperPosition = ConsonantPositionFromFace(indicPlan, info[i].Codepoint, virama, font, buffer);
            }
        }
    }

    // consonant_position_from_face. For old-spec, the order of glyphs is Consonant,Virama, whereas for new-spec, it's
    // Virama,Consonant. However, some broken fonts (like Free Sans) simply copied lookups from old-spec to new-spec
    // without modification, and Uniscribe seems to respect those lookups, so both sequences are matched. Vatu is done
    // as well, for https://github.com/harfbuzz/harfbuzz/issues/1587.
    private static byte ConsonantPositionFromFace(
        IndicPlan indicPlan,
        int consonant,
        int virama,
        ShapingFont font,
        ShapingBuffer buffer
    )
    {
        ReadOnlySpan<int> glyphs = [virama, consonant, virama];
        if (
            indicPlan.Blwf.WouldSubstitute(glyphs[..2], font, buffer)
            || indicPlan.Blwf.WouldSubstitute(glyphs[1..], font, buffer)
            || indicPlan.Vatu.WouldSubstitute(glyphs[..2], font, buffer)
            || indicPlan.Vatu.WouldSubstitute(glyphs[1..], font, buffer)
        )
        {
            return OtPosition.BelowC;
        }

        if (
            indicPlan.Pstf.WouldSubstitute(glyphs[..2], font, buffer) || indicPlan.Pstf.WouldSubstitute(glyphs[1..], font, buffer)
        )
        {
            return OtPosition.PostC;
        }

        if (
            indicPlan.Pref.WouldSubstitute(glyphs[..2], font, buffer) || indicPlan.Pref.WouldSubstitute(glyphs[1..], font, buffer)
        )
        {
            return OtPosition.PostC;
        }

        return OtPosition.BaseC;
    }

    // initial_reordering_indic.
    private static bool InitialReordering(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        var indicPlan = (IndicPlan)plan.Data!;
        UpdateConsonantPositions(indicPlan, font, buffer);
        bool changed = Syllabic.InsertDottedCircles(
            font,
            buffer,
            IndicMachine.BrokenCluster,
            IndicMachine.DOTTEDCIRCLE,
            IndicMachine.Repha,
            OtPosition.End
        );

        for (int start = 0, end; start < buffer.Len; start = end)
        {
            end = Syllabic.NextSyllable(buffer, start);
            switch (buffer.Info[start].Syllable & 0x0F)
            {
                // We made the vowels look like consonants, and dotted circles are already in the broken clusters.
                case IndicMachine.VowelSyllable:
                case IndicMachine.ConsonantSyllable:
                case IndicMachine.BrokenCluster:
                case IndicMachine.StandaloneCluster:
                    InitialReorderingConsonantSyllable(plan, indicPlan, font, buffer, start, end);
                    break;
            }
        }

        return changed;
    }

    // initial_reordering_consonant_syllable, after
    // https://docs.microsoft.com/en-us/typography/script-development/devanagari.
    private static void InitialReorderingConsonantSyllable(
        ShapePlan plan,
        IndicPlan indicPlan,
        ShapingFont font,
        ShapingBuffer buffer,
        int start,
        int end
    )
    {
        GlyphInfo[] info = buffer.Info;
        Config config = indicPlan.Config;
        uint[] maskArray = indicPlan.MaskArray;

        // https://github.com/harfbuzz/harfbuzz/issues/435#issuecomment-335560167: for compatibility with legacy usage
        // in Kannada, Ra+h+ZWJ must behave like Ra+ZWJ+h.
        if (
            buffer.Script == UnicodeScript.Kannada
            && start + 3 <= end
            && IsOneOf(info[start], 1u << IndicMachine.Ra)
            && IsOneOf(info[start + 1], 1u << IndicMachine.H)
            && IsOneOf(info[start + 2], 1u << IndicMachine.ZWJ)
        )
        {
            buffer.MergeClusters(start + 1, start + 3);
            (info[start + 1], info[start + 2]) = (info[start + 2], info[start + 1]);
        }

        // 1. Find base consonant: starting from the end of the syllable, move backwards until a consonant is found
        // that does not have a below-base or post-base form (post-base forms have to follow below-base forms), or that
        // is not a pre-base-reordering Ra, or arrive at the first consonant. The consonant stopped at will be the
        // base. If the syllable starts with Ra + Halant (in a script that has Reph) and has more than one consonant,
        // Ra is excluded from candidates for base consonants.
        int baseIndex = end;
        bool hasReph = false;
        {
            int limit = start;
            if (
                maskArray[Rphf] != 0
                && start + 3 <= end
                && (
                    (config.RephMode == RephMode.Implicit && !IsJoiner(info[start + 2]))
                    || (config.RephMode == RephMode.Explicit && info[start + 2].ShaperCategory == IndicMachine.ZWJ)
                )
            )
            {
                // See if it matches the 'rphf' feature.
                ReadOnlySpan<int> glyphs =
                [
                    info[start].Codepoint,
                    info[start + 1].Codepoint,
                    config.RephMode == RephMode.Explicit ? info[start + 2].Codepoint : 0,
                ];
                if (
                    indicPlan.Rphf.WouldSubstitute(glyphs[..2], font, buffer)
                    || (config.RephMode == RephMode.Explicit && indicPlan.Rphf.WouldSubstitute(glyphs, font, buffer))
                )
                {
                    limit += 2;
                    while (limit < end && IsJoiner(info[limit]))
                    {
                        limit++;
                    }

                    baseIndex = start;
                    hasReph = true;
                }
            }
            else if (config.RephMode == RephMode.LogRepha && info[start].ShaperCategory == IndicMachine.Repha)
            {
                limit += 1;
                while (limit < end && IsJoiner(info[limit]))
                {
                    limit++;
                }

                baseIndex = start;
                hasReph = true;
            }

            {
                // Starting from the end of the syllable, move backwards.
                int i = end;
                bool seenBelow = false;
                do
                {
                    i--;

                    // Until a consonant is found
                    if (IsConsonant(info[i]))
                    {
                        // that does not have a below-base or post-base form (post-base forms have to follow below-base
                        // forms),
                        if (
                            info[i].ShaperPosition != OtPosition.BelowC
                            && (info[i].ShaperPosition != OtPosition.PostC || seenBelow)
                        )
                        {
                            baseIndex = i;
                            break;
                        }

                        if (info[i].ShaperPosition == OtPosition.BelowC)
                        {
                            seenBelow = true;
                        }

                        // or that is not a pre-base-reordering Ra (ours are marked PostC, so skipped above), or arrive
                        // at the first consonant. The consonant stopped at will be the base.
                        baseIndex = i;
                    }
                    else
                    {
                        // A ZWJ after a Halant stops the base search, and requests an explicit half form. A ZWJ before
                        // a Halant requests a subjoined form instead, and hence search continues. This is particularly
                        // important for Bengali sequence Ra,H,Ya that should form Ya-Phalaa by subjoining Ya.
                        if (
                            start < i
                            && info[i].ShaperCategory == IndicMachine.ZWJ
                            && info[i - 1].ShaperCategory == IndicMachine.H
                        )
                        {
                            break;
                        }
                    }
                } while (i > limit);
            }

            // Only for unforced Reph (not Ra,H,ZWJ): with no other consonant, Reph is not formed and Ra becomes base.
            if (hasReph && baseIndex == start && limit - baseIndex <= 2)
            {
                hasReph = false;
            }
        }

        // 2. Decompose and reorder Matras: normalization has already decomposed matras.
        // 3. Reorder marks to canonical order: normalization did this too.

        // Reorder characters.
        for (int i = start; i < baseIndex; i++)
        {
            info[i].ShaperPosition = Math.Min(OtPosition.PreC, info[i].ShaperPosition);
        }

        if (baseIndex < end)
        {
            info[baseIndex].ShaperPosition = OtPosition.BaseC;
        }

        // Handle beginning Ra.
        if (hasReph)
        {
            info[start].ShaperPosition = OtPosition.RaToBecomeReph;
        }

        // For old-style Indic script tags, move the first post-base Halant after last consonant. Reports suggest that
        // in some scripts Uniscribe does this only if there is *not* a Halant after last consonant already. We know
        // that is the case for Kannada, while it reorders unconditionally in other scripts, eg. Malayalam, Bengali,
        // and Devanagari. We don't currently know about other scripts, so we block Kannada.
        if (indicPlan.IsOldSpec)
        {
            bool disallowDoubleHalants = buffer.Script == UnicodeScript.Kannada;
            for (int i = baseIndex + 1; i < end; i++)
            {
                if (info[i].ShaperCategory == IndicMachine.H)
                {
                    int j;
                    for (j = end - 1; j > i; j--)
                    {
                        if (IsConsonant(info[j]) || (disallowDoubleHalants && info[j].ShaperCategory == IndicMachine.H))
                        {
                            break;
                        }
                    }

                    if (info[j].ShaperCategory != IndicMachine.H && j > i)
                    {
                        // Move Halant to after last consonant.
                        GlyphInfo t = info[i];
                        buffer.ConsumeOperations(1L + (j - i));
                        Array.Copy(info, i + 1, info, i, j - i);
                        info[j] = t;
                    }

                    break;
                }
            }
        }

        // Attach misc marks to previous char to move with them.
        {
            byte lastPosition = OtPosition.Start;
            for (int i = start; i < end; i++)
            {
                const uint attached =
                    JoinerFlags
                    | (1u << IndicMachine.N)
                    | (1u << IndicMachine.RS)
                    | (1u << IndicMachine.CM)
                    | (1u << IndicMachine.H);
                if ((Flag(info[i].ShaperCategory) & attached) != 0)
                {
                    info[i].ShaperPosition = lastPosition;
                    if (info[i].ShaperCategory == IndicMachine.H && info[i].ShaperPosition == OtPosition.PreM)
                    {
                        // Uniscribe doesn't move the Halant with Left Matra (TEST: U+092B,U+093F,U+094D). We follow.
                        for (int j = i; j > start; j--)
                        {
                            if (info[j - 1].ShaperPosition != OtPosition.PreM)
                            {
                                info[i].ShaperPosition = info[j - 1].ShaperPosition;
                                break;
                            }
                        }
                    }
                }
                else if (info[i].ShaperPosition != OtPosition.Smvd)
                {
                    if (info[i].ShaperCategory == IndicMachine.MPst && i > start && info[i - 1].ShaperCategory == IndicMachine.SM)
                    {
                        info[i - 1].ShaperPosition = info[i].ShaperPosition;
                    }

                    lastPosition = info[i].ShaperPosition;
                }
            }
        }

        // For post-base consonants let them own anything before them since the last consonant or matra.
        {
            int last = baseIndex;
            for (int i = baseIndex + 1; i < end; i++)
            {
                if (IsConsonant(info[i]))
                {
                    for (int j = last + 1; j < i; j++)
                    {
                        if (info[j].ShaperPosition < OtPosition.Smvd)
                        {
                            info[j].ShaperPosition = info[i].ShaperPosition;
                        }
                    }

                    last = i;
                }
                else if ((Flag(info[i].ShaperCategory) & ((1u << IndicMachine.M) | (1u << IndicMachine.MPst))) != 0)
                {
                    last = i;
                }
            }
        }

        {
            // Use syllable() for sort accounting temporarily.
            byte syllable = info[start].Syllable;
            for (int i = start; i < end; i++)
            {
                info[i].Syllable = (byte)(i - start);
            }

            StableSortByPosition(buffer, info, start, end);

            // Find base again; also flip left-matra sequence.
            int firstLeftMatra = end;
            int lastLeftMatra = end;
            baseIndex = end;
            for (int i = start; i < end; i++)
            {
                if (info[i].ShaperPosition == OtPosition.BaseC)
                {
                    baseIndex = i;
                    break;
                }
                else if (info[i].ShaperPosition == OtPosition.PreM)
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
                // No need to merge clusters, handled later.
                buffer.ReverseRange(firstLeftMatra, lastLeftMatra + 1);

                // Reverse back nuktas, etc.
                int i = firstLeftMatra;
                for (int j = i; j <= lastLeftMatra; j++)
                {
                    if ((Flag(info[j].ShaperCategory) & ((1u << IndicMachine.M) | (1u << IndicMachine.MPst))) != 0)
                    {
                        buffer.ReverseRange(i, j + 1);
                        i = j + 1;
                    }
                }
            }

            // Things are out-of-control for post base positions, they may shuffle around like crazy. In old-spec mode,
            // we move halants around, so in that case merge all clusters after base. Otherwise, check the sort order and
            // merge as needed. For pre-base stuff, we handle cluster issues in final reordering: the merges from the
            // two sides of base interlock (https://github.com/harfbuzz/harfbuzz/issues/2272).
            if (indicPlan.IsOldSpec || end - start > 127)
            {
                buffer.MergeClusters(baseIndex, end);
            }
            else
            {
                // syllable() is a one-byte field.
                for (int i = baseIndex; i < end; i++)
                {
                    if (info[i].Syllable != 255)
                    {
                        int min = i;
                        int max = i;
                        int j = start + info[i].Syllable;
                        while (j != i)
                        {
                            min = Math.Min(min, j);
                            max = Math.Max(max, j);
                            int next = start + info[j].Syllable;
                            info[j].Syllable = 255; // So we don't process j later again.
                            j = next;
                        }

                        buffer.MergeClusters(Math.Max(baseIndex, min), max + 1);
                    }
                }
            }

            // Put syllable back in.
            for (int i = start; i < end; i++)
            {
                info[i].Syllable = syllable;
            }
        }

        // Setup masks now.
        {
            // Reph
            for (int i = start; i < end && info[i].ShaperPosition == OtPosition.RaToBecomeReph; i++)
            {
                info[i].Mask |= maskArray[Rphf];
            }

            // Pre-base
            uint mask = maskArray[Half];
            if (!indicPlan.IsOldSpec && config.BlwfMode == BlwfMode.PreAndPost)
            {
                mask |= maskArray[Blwf];
            }

            for (int i = start; i < baseIndex; i++)
            {
                info[i].Mask |= mask;
            }

            // Post-base (the base itself takes no mask)
            mask = maskArray[Blwf] | maskArray[Abvf] | maskArray[Pstf];
            for (int i = baseIndex + 1; i < end; i++)
            {
                info[i].Mask |= mask;
            }
        }

        if (indicPlan.IsOldSpec && buffer.Script == UnicodeScript.Devanagari)
        {
            // Old-spec eye-lash Ra needs special handling. From the spec: "The feature 'below-base form' is applied to
            // consonants having below-base forms and following the base consonant. The exception is vattu, which may
            // appear below half forms as well as below the base glyph. The feature 'below-base form' will be applied
            // to all such occurrences of Ra as well." (Test case: U+0924,U+094D,U+0930,U+094d,U+0915 with Sanskrit
            // 2003 font.) However, Ra,Halant,ZWJ is the correct way to request eyelash form of Ra, so it is not
            // inhibited in that sequence (Test case: U+0924,U+094D,U+0930,U+094d,U+200D,U+0915).
            for (int i = start; i + 1 < baseIndex; i++)
            {
                if (
                    info[i].ShaperCategory == IndicMachine.Ra
                    && info[i + 1].ShaperCategory == IndicMachine.H
                    && (i + 2 == baseIndex || info[i + 2].ShaperCategory != IndicMachine.ZWJ)
                )
                {
                    info[i].Mask |= maskArray[Blwf];
                    info[i + 1].Mask |= maskArray[Blwf];
                }
            }
        }

        const int prefLength = 2;
        if (maskArray[Pref] != 0 && baseIndex + prefLength < end)
        {
            // Find a Halant,Ra sequence and mark it for pre-base-reordering processing.
            for (int i = baseIndex + 1; i + prefLength - 1 < end; i++)
            {
                ReadOnlySpan<int> glyphs = [info[i].Codepoint, info[i + 1].Codepoint];
                if (indicPlan.Pref.WouldSubstitute(glyphs, font, buffer))
                {
                    for (int j = 0; j < prefLength; j++)
                    {
                        info[i++].Mask |= maskArray[Pref];
                    }

                    break;
                }
            }
        }

        // Apply ZWJ/ZWNJ effects.
        for (int i = start + 1; i < end; i++)
        {
            if (IsJoiner(info[i]))
            {
                bool nonJoiner = info[i].ShaperCategory == IndicMachine.ZWNJ;
                int j = i;

                do
                {
                    j--;

                    // ZWJ/ZWNJ should disable CJCT. They do that by simply being there, since we don't skip them for
                    // the CJCT feature (ie. F_MANUAL_ZWJ). A ZWNJ disables HALF.
                    if (nonJoiner)
                    {
                        info[j].Mask &= ~maskArray[Half];
                    }
                } while (j > start && !IsConsonant(info[j]));
            }
        }
    }

    // hb_stable_sort with compare_indic_order: by position, keeping order among equals, no cluster merge.
    private static void StableSortByPosition(ShapingBuffer buffer, GlyphInfo[] info, int start, int end)
    {
        for (int i = start + 1; i < end; i++)
        {
            int j = i;
            while (j > start && info[j - 1].ShaperPosition > info[i].ShaperPosition)
            {
                j--;
            }

            // Comparisons and moves, as ShapingBuffer.Sort charges them.
            buffer.ConsumeOperations(1L + (2L * (i - j)));
            if (i != j)
            {
                GlyphInfo moved = info[i];
                Array.Copy(info, j, info, j + 1, i - j);
                info[j] = moved;
            }
        }
    }

    // final_reordering_indic.
    private static bool FinalReordering(ShapePlan plan, ShapingFont font, ShapingBuffer buffer)
    {
        if (buffer.Len == 0)
        {
            return false;
        }

        var indicPlan = (IndicPlan)plan.Data!;
        for (int start = 0, end; start < buffer.Len; start = end)
        {
            end = Syllabic.NextSyllable(buffer, start);
            FinalReorderingSyllable(plan, indicPlan, buffer, start, end);
        }

        return false;
    }

    // final_reordering_syllable_indic.
    private static void FinalReorderingSyllable(ShapePlan plan, IndicPlan indicPlan, ShapingBuffer buffer, int start, int end)
    {
        GlyphInfo[] info = buffer.Info;
        uint[] maskArray = indicPlan.MaskArray;

        // This function relies heavily on halant glyphs. Lots of ligation and possibly multiple substitutions happened
        // prior to this phase, and that might have messed up our properties. Recover from a particular case of that
        // where we're fairly sure that a class of I_Cat(H) is desired but has been lost. The virama glyph is already
        // loaded.
        int viramaGlyph = indicPlan.ViramaGlyph;
        if (viramaGlyph != 0)
        {
            for (int i = start; i < end; i++)
            {
                if (info[i].Codepoint == viramaGlyph && UnicodeProps.IsLigated(info[i]) && UnicodeProps.IsMultiplied(info[i]))
                {
                    // This will make sure that this glyph passes is_halant() test.
                    info[i].ShaperCategory = IndicMachine.H;
                    UnicodeProps.ClearLigatedAndMultiplied(ref info[i]);
                }
            }
        }

        // 4. Final reordering: after the localized forms and basic shaping forms GSUB features have been applied, the
        // shaping engine performs some final glyph reordering before applying all the remaining font features to the
        // entire syllable.
        bool tryPref = maskArray[Pref] != 0;

        // Find base again.
        int baseIndex;
        for (baseIndex = start; baseIndex < end; baseIndex++)
        {
            if (info[baseIndex].ShaperPosition >= OtPosition.BaseC)
            {
                if (tryPref && baseIndex + 1 < end)
                {
                    for (int i = baseIndex + 1; i < end; i++)
                    {
                        if ((info[i].Mask & maskArray[Pref]) != 0)
                        {
                            if (!(UnicodeProps.IsSubstituted(info[i]) && UnicodeProps.IsLigatedAndDidntMultiply(info[i])))
                            {
                                // Ok, this was a 'pref' candidate but didn't form any. Base is around here...
                                baseIndex = i;
                                while (baseIndex < end && IsHalant(info[baseIndex]))
                                {
                                    baseIndex++;
                                }

                                if (baseIndex < end)
                                {
                                    info[baseIndex].ShaperPosition = OtPosition.BaseC;
                                }

                                tryPref = false;
                            }

                            break;
                        }
                    }

                    if (baseIndex == end)
                    {
                        break;
                    }
                }

                // For Malayalam, skip over unformed below- (but NOT post-) forms.
                if (buffer.Script == UnicodeScript.Malayalam)
                {
                    for (int i = baseIndex + 1; i < end; i++)
                    {
                        while (i < end && IsJoiner(info[i]))
                        {
                            i++;
                        }

                        if (i == end || !IsHalant(info[i]))
                        {
                            break;
                        }

                        i++; // Skip halant.
                        while (i < end && IsJoiner(info[i]))
                        {
                            i++;
                        }

                        if (i < end && IsConsonant(info[i]) && info[i].ShaperPosition == OtPosition.BelowC)
                        {
                            baseIndex = i;
                            info[baseIndex].ShaperPosition = OtPosition.BaseC;
                        }
                    }
                }

                if (start < baseIndex && info[baseIndex].ShaperPosition > OtPosition.BaseC)
                {
                    baseIndex--;
                }

                break;
            }
        }

        if (baseIndex == end && start < baseIndex && IsOneOf(info[baseIndex - 1], 1u << IndicMachine.ZWJ))
        {
            baseIndex--;
        }

        if (baseIndex < end)
        {
            while (start < baseIndex && IsOneOf(info[baseIndex], (1u << IndicMachine.N) | (1u << IndicMachine.H)))
            {
                baseIndex--;
            }
        }

        // o Reorder matras: if a pre-base matra character had been reordered before applying basic features, the glyph
        // can be moved closer to the main consonant based on whether half-forms had been formed. Testing with Windows
        // 7 Uniscribe and Devanagari shows the behaviour is best described as: "If ZWJ follows this halant, matra is
        // NOT repositioned after this halant. If ZWNJ follows this halant, position is moved after it."
        // (https://github.com/harfbuzz/harfbuzz/issues/1070)
        if (start + 1 < end && start < baseIndex) // Otherwise there can't be any pre-base matra characters.
        {
            // If we lost track of base, alas, position before last thingy.
            int newPosition = baseIndex == end ? baseIndex - 2 : baseIndex - 1;

            // Malayalam / Tamil do not have "half" forms or explicit virama forms. The glyphs formed by 'half' are
            // Chillus or ligated explicit viramas. We want to position matra after them.
            if (buffer.Script != UnicodeScript.Malayalam && buffer.Script != UnicodeScript.Tamil)
            {
                while (true)
                {
                    while (
                        newPosition > start
                        && !IsOneOf(
                            info[newPosition],
                            (1u << IndicMachine.M) | (1u << IndicMachine.MPst) | (1u << IndicMachine.H)
                        )
                    )
                    {
                        newPosition--;
                    }

                    // If we found no Halant we are done. Otherwise only proceed if the Halant does not belong to the
                    // Matra itself!
                    if (IsHalant(info[newPosition]) && info[newPosition].ShaperPosition != OtPosition.PreM)
                    {
                        // If ZWJ follows this halant, matra is NOT repositioned after this halant: keep searching. A
                        // Halant,ZWNJ terminates a consonant syllable in the state machine, so the ZWNJ case cannot
                        // reach here.
                        if (
                            newPosition + 1 < end
                            && info[newPosition + 1].ShaperCategory == IndicMachine.ZWJ
                            && newPosition > start
                        )
                        {
                            newPosition--;
                            continue;
                        }
                    }
                    else
                    {
                        newPosition = start; // No move.
                    }

                    break;
                }
            }

            if (start < newPosition && info[newPosition].ShaperPosition != OtPosition.PreM)
            {
                // Now go see if there's actually any matras...
                for (int i = newPosition; i > start; i--)
                {
                    if (info[i - 1].ShaperPosition == OtPosition.PreM)
                    {
                        int oldPosition = i - 1;
                        if (oldPosition < baseIndex && baseIndex <= newPosition) // Shouldn't actually happen.
                        {
                            baseIndex--;
                        }

                        GlyphInfo tmp = info[oldPosition];
                        buffer.ConsumeOperations(1L + (newPosition - oldPosition));
                        Array.Copy(info, oldPosition + 1, info, oldPosition, newPosition - oldPosition);
                        info[newPosition] = tmp;

                        // This merge_clusters() is intentionally *after* the reordering. Indic matra reordering is
                        // special and tricky...
                        buffer.MergeClusters(newPosition, Math.Min(end, baseIndex + 1));

                        newPosition--;
                    }
                }
            }
            else
            {
                for (int i = start; i < baseIndex; i++)
                {
                    if (info[i].ShaperPosition == OtPosition.PreM)
                    {
                        buffer.MergeClusters(i, Math.Min(end, baseIndex + 1));
                        break;
                    }
                }
            }
        }

        // o Reorder reph: Reph's original position is always at the beginning of the syllable (i.e. it is not reordered
        // at the character reordering stage). However, it will be reordered according to the basic-forms shaping
        // results. If repha is encoded as a sequence of characters (Ra,H or Ra,H,ZWJ), then we should only move it if
        // the sequence ligated to the repha form. If repha is encoded separately and in the logical position, we
        // should only move it if it did NOT ligate. If it ligated, it's probably the font trying to make it work
        // without the reordering.
        if (
            start + 1 < end
            && info[start].ShaperPosition == OtPosition.RaToBecomeReph
            && (info[start].ShaperCategory == IndicMachine.Repha ^ UnicodeProps.IsLigatedAndDidntMultiply(info[start]))
        )
        {
            int newRephPosition = FindRephPosition(indicPlan, info, start, end, baseIndex);

            // Move.
            buffer.MergeClusters(start, newRephPosition + 1);
            GlyphInfo reph = info[start];
            buffer.ConsumeOperations(1L + (newRephPosition - start));
            Array.Copy(info, start + 1, info, start, newRephPosition - start);
            info[newRephPosition] = reph;

            if (start < baseIndex && baseIndex <= newRephPosition)
            {
                baseIndex--;
            }
        }

        // o Reorder pre-base-reordering consonants: if a pre-base-reordering consonant is found, reorder it according
        // to the following rules.
        if (tryPref && baseIndex + 1 < end) // Otherwise there can't be any pre-base-reordering Ra.
        {
            for (int i = baseIndex + 1; i < end; i++)
            {
                if ((info[i].Mask & maskArray[Pref]) != 0)
                {
                    // 1. Only reorder a glyph produced by substitution during application of the <pref> feature. (Note
                    // that a font may shape a Ra consonant with the feature generally but block it in certain
                    // contexts.) We just check that something got substituted: reorder pref only if it ligated.
                    if (UnicodeProps.IsLigatedAndDidntMultiply(info[i]))
                    {
                        // 2. Try to find a target position the same way as for pre-base matra. If it is found, reorder
                        // pre-base consonant glyph.
                        // 3. If position is not found, reorder immediately before main consonant.
                        int newPosition = baseIndex;

                        // Malayalam / Tamil do not have "half" forms or explicit virama forms. The glyphs formed by
                        // 'half' are Chillus or ligated explicit viramas. We want to position matra after them.
                        if (buffer.Script != UnicodeScript.Malayalam && buffer.Script != UnicodeScript.Tamil)
                        {
                            while (
                                newPosition > start
                                && !IsOneOf(
                                    info[newPosition - 1],
                                    (1u << IndicMachine.M) | (1u << IndicMachine.MPst) | (1u << IndicMachine.H)
                                )
                            )
                            {
                                newPosition--;
                            }
                        }

                        // If ZWJ or ZWNJ follow this halant, position is moved after it.
                        if (
                            newPosition > start
                            && IsHalant(info[newPosition - 1])
                            && newPosition < end
                            && IsJoiner(info[newPosition])
                        )
                        {
                            newPosition++;
                        }

                        int oldPosition = i;

                        buffer.MergeClusters(newPosition, oldPosition + 1);
                        GlyphInfo tmp = info[oldPosition];
                        buffer.ConsumeOperations(1L + (oldPosition - newPosition));
                        Array.Copy(info, newPosition, info, newPosition + 1, oldPosition - newPosition);
                        info[newPosition] = tmp;

                        if (newPosition <= baseIndex && baseIndex < oldPosition)
                        {
                            baseIndex++;
                        }
                    }

                    break;
                }
            }
        }

        // Apply 'init' to the Left Matra if it's a word start.
        if (info[start].ShaperPosition == OtPosition.PreM)
        {
            GeneralCategory category = start == 0 ? GeneralCategory.Cc : UnicodeProps.GetGeneralCategory(info[start - 1]);
            if (start == 0 || category < GeneralCategory.Cf || category > GeneralCategory.Mn)
            {
                info[start].Mask |= maskArray[Init];
            }
            else
            {
                buffer.UnsafeToBreak(start - 1, start + 1);
            }
        }
    }

    // Final reordering's reph steps: the position the reph moves to.
    private static int FindRephPosition(IndicPlan indicPlan, GlyphInfo[] info, int start, int end, int baseIndex)
    {
        byte rephPosition = indicPlan.Config.RephPosition;
        int newRephPosition;

        // 1. If reph should be positioned after post-base consonant forms, proceed to step 5.
        if (rephPosition != OtPosition.AfterPost)
        {
            // 2. If the reph repositioning class is not after post-base: target position is after the first explicit
            // halant glyph between the first post-reph consonant and last main consonant. If ZWJ or ZWNJ are following
            // this halant, position is moved after it. If such position is found, this is the target position.
            // Otherwise, proceed to the next step. (In old-implementation fonts, where classifications were fixed in
            // shaping engine, there was no case where reph position will be found on this step.)
            if (TryRephAfterHalant(info, start, baseIndex, out newRephPosition))
            {
                return newRephPosition;
            }

            // 3. If reph should be repositioned after the main consonant: find the first consonant not ligated with
            // main, or find the first consonant that is not a potential pre-base-reordering Ra.
            if (rephPosition == OtPosition.AfterMain)
            {
                newRephPosition = baseIndex;
                while (newRephPosition + 1 < end && info[newRephPosition + 1].ShaperPosition <= OtPosition.AfterMain)
                {
                    newRephPosition++;
                }

                if (newRephPosition < end)
                {
                    return newRephPosition;
                }
            }

            // 4. If reph should be positioned before post-base consonant, find first post-base classified consonant
            // not ligated with main. If no consonant is found, the target position should be before the first matra,
            // syllable modifier sign or vedic sign. (This is HarfBuzz's take on what step 4 is trying to say.)
            if (rephPosition == OtPosition.AfterSub)
            {
                const uint stop = (1u << OtPosition.PostC) | (1u << OtPosition.AfterPost) | (1u << OtPosition.Smvd);
                newRephPosition = baseIndex;
                while (newRephPosition + 1 < end && (Flag(info[newRephPosition + 1].ShaperPosition) & stop) == 0)
                {
                    newRephPosition++;
                }

                if (newRephPosition < end)
                {
                    return newRephPosition;
                }
            }
        }

        // 5. If no consonant is found in steps 3 or 4, move reph to a position immediately before the first post-base
        // matra, syllable modifier sign or vedic sign that has a reordering class after the intended reph position.
        // For example, if the reordering position for reph is post-main, it will skip above-base matras that also
        // have a post-main position. (Copied from step 2.)
        if (TryRephAfterHalant(info, start, baseIndex, out newRephPosition))
        {
            return newRephPosition;
        }

        // See https://github.com/harfbuzz/harfbuzz/issues/2298#issuecomment-615318654
        // 6. Otherwise, reorder reph to the end of the syllable.
        newRephPosition = end - 1;
        while (newRephPosition > start && info[newRephPosition].ShaperPosition == OtPosition.Smvd)
        {
            newRephPosition--;
        }

        // If the Reph is to be ending up after a Matra,Halant sequence, position it before that Halant so it can
        // interact with the Matra. However, if it's a plain Consonant,Halant we shouldn't do that. Uniscribe doesn't
        // do this. TEST: U+0930,U+094D,U+0915,U+094B,U+094D
        if (IsHalant(info[newRephPosition]))
        {
            for (int i = baseIndex + 1; i < newRephPosition; i++)
            {
                if ((Flag(info[i].ShaperCategory) & ((1u << IndicMachine.M) | (1u << IndicMachine.MPst))) != 0)
                {
                    // Ok, got it.
                    newRephPosition--;
                }
            }
        }

        return newRephPosition;
    }

    // Steps 2 and 5 of reph reordering: after the first halant between the reph and the base, and after a joiner
    // following it.
    private static bool TryRephAfterHalant(GlyphInfo[] info, int start, int baseIndex, out int newRephPosition)
    {
        newRephPosition = start + 1;
        while (newRephPosition < baseIndex && !IsHalant(info[newRephPosition]))
        {
            newRephPosition++;
        }

        if (newRephPosition < baseIndex && IsHalant(info[newRephPosition]))
        {
            // If ZWJ or ZWNJ are following this halant, position is moved after it.
            if (newRephPosition + 1 < baseIndex && IsJoiner(info[newRephPosition + 1]))
            {
                newRephPosition++;
            }

            return true;
        }

        return false;
    }

    private sealed record Config(
        UnicodeScript Script,
        bool HasOldSpec,
        int Virama,
        byte RephPosition,
        RephMode RephMode,
        BlwfMode BlwfMode
    );

    // hb_indic_would_substitute_feature_t: whether a feature's stage would substitute some glyphs.
    private sealed class WouldSubstituteFeature(FeatureMap map, uint tag, bool zeroContext)
    {
        private readonly (int Start, int End) _lookups = map.GetStageLookups(0, map.GetFeatureStage(0, tag));

        public bool WouldSubstitute(ReadOnlySpan<int> glyphs, ShapingFont font, ShapingBuffer buffer)
        {
            List<FeatureMap.LookupMap> lookups = map.Lookups[0];
            for (int i = _lookups.Start; i < _lookups.End; i++)
            {
                buffer.ConsumeOperations(1);
                if (LookupApplier.WouldSubstitute(font, lookups[i].Index, glyphs, zeroContext, buffer))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // indic_shape_plan_t.
    private sealed class IndicPlan
    {
        // -1 until loaded; 0 when the font has no virama glyph.
        private int _viramaGlyph = -1;

        public required Config Config { get; init; }

        public required bool IsOldSpec { get; init; }

        public required WouldSubstituteFeature Rphf { get; init; }

        public required WouldSubstituteFeature Pref { get; init; }

        public required WouldSubstituteFeature Blwf { get; init; }

        public required WouldSubstituteFeature Pstf { get; init; }

        public required WouldSubstituteFeature Vatu { get; init; }

        public required uint[] MaskArray { get; init; }

        public int ViramaGlyph => Volatile.Read(ref _viramaGlyph);

        // load_virama_glyph: the font's nominal virama glyph, which needs a font, so it is loaded at shaping time and
        // kept with the plan, which belongs to one font. The spec says 'locl' should apply to the virama too; it does
        // not.
        public bool LoadViramaGlyph(ShapingFont font, out int glyph)
        {
            glyph = Volatile.Read(ref _viramaGlyph);
            if (glyph == -1)
            {
                if (Config.Virama == 0 || !font.TryGetNominalGlyph(Config.Virama, out glyph))
                {
                    glyph = 0;
                }

                Volatile.Write(ref _viramaGlyph, glyph);
            }

            return glyph != 0;
        }
    }
}
