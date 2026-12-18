// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shape.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Shaping.OpenType;
using Darkraise.Text.Shaping.Shapers;
using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping;

// hb_ot_shape_planner_t: the map builder and the shaper chosen for a run's script, direction and language.
internal sealed class ShapePlanner
{
    public ShapePlanner(ShapingFont font, ShapingDirection direction, UnicodeScript script, string? language)
    {
        Font = font;
        Direction = direction;
        Script = script;
        Language = language;
        Map = new FeatureMapBuilder(font, script, language);
        Shaper = ShaperSelection.For(ShaperSelection.Categorize(script, direction, Map.ChosenScript[0]));
        ScriptZeroMarks = Shaper.ZeroWidthMarks != ZeroWidthMarks.None;
        ScriptFallbackMarkPositioning = Shaper.FallbackPosition;
    }

    public ShapingFont Font { get; }

    public ShapingDirection Direction { get; }

    public UnicodeScript Script { get; }

    public string? Language { get; }

    public FeatureMapBuilder Map { get; }

    public ComplexShaper Shaper { get; }

    public bool ScriptZeroMarks { get; }

    public bool ScriptFallbackMarkPositioning { get; }
}

// hb_ot_shape_plan_t: everything about shaping a run that does not depend on its text.
internal sealed class ShapePlan
{
    private static readonly (uint Tag, FeatureFlags Flags)[] CommonFeatures =
    [
        (Tag("abvm"), FeatureFlags.Global),
        (Tag("blwm"), FeatureFlags.Global),
        (Tag("ccmp"), FeatureFlags.Global),
        (Tag("locl"), FeatureFlags.Global),
        (Tag("mark"), FeatureFlags.GlobalManualJoiners),
        (Tag("mkmk"), FeatureFlags.GlobalManualJoiners),
        (Tag("rlig"), FeatureFlags.Global),
    ];

    private static readonly (uint Tag, FeatureFlags Flags)[] HorizontalFeatures =
    [
        (Tag("calt"), FeatureFlags.Global),
        (Tag("clig"), FeatureFlags.Global),
        (Tag("curs"), FeatureFlags.Global),
        (Tag("dist"), FeatureFlags.Global),
        (Tag("kern"), FeatureFlags.GlobalHasFallback),
        (Tag("liga"), FeatureFlags.Global),
        (Tag("rclt"), FeatureFlags.Global),
    ];

    private ShapePlan(ShapePlanner planner)
    {
        Direction = planner.Direction;
        Script = planner.Script;
        Language = planner.Language;
        Shaper = planner.Shaper;
    }

    public ShapingDirection Direction { get; }

    public UnicodeScript Script { get; }

    public string? Language { get; }

    public ComplexShaper Shaper { get; }

    public FeatureMap Map { get; } = new();

    public object? Data { get; private set; }

    public uint FracMask { get; private set; }

    public uint NumrMask { get; private set; }

    public uint DnomMask { get; private set; }

    public uint RtlmMask { get; private set; }

    public uint KernMask { get; private set; }

    public bool RequestedKerning { get; private set; }

    public bool HasFrac { get; private set; }

    public bool HasVert { get; private set; }

    public bool HasGposMark { get; private set; }

    public bool ZeroMarks { get; private set; }

    public bool FallbackGlyphClasses { get; private set; }

    public bool FallbackMarkPositioning { get; private set; }

    public bool AdjustMarkPositioningWhenZeroing { get; private set; }

    public bool ApplyGpos { get; private set; }

    public bool ApplyKern { get; private set; }

    public bool ApplyFallbackKern { get; private set; }

    // hb_ot_shape_plan_t::init0: collect the features, compile the map and let the shaper make its data.
    public static ShapePlan Create(
        ShapingFont font,
        ShapingDirection direction,
        UnicodeScript script,
        string? language,
        IReadOnlyList<FontFeature> userFeatures,
        ShapingBuffer budget
    )
    {
        var planner = new ShapePlanner(font, direction, script, language);
        CollectFeatures(planner, userFeatures);
        var plan = new ShapePlan(planner);
        Span<int> variationsIndex = [font.GsubVariations, font.GposVariations];
        plan.Compile(planner, variationsIndex, budget);
        plan.Data = plan.Shaper.CreateData(plan);
        return plan;
    }

    public static uint Tag(string tag) => OpenTypeTags.FromString(tag);

    // hb_ot_shape_collect_features.
    private static void CollectFeatures(ShapePlanner planner, IReadOnlyList<FontFeature> userFeatures)
    {
        FeatureMapBuilder map = planner.Map;
        map.IsSimple = true;

        map.EnableFeature(Tag("rvrn"));
        map.AddGsubPause(null);

        switch (planner.Direction)
        {
            case ShapingDirection.LeftToRight:
                map.EnableFeature(Tag("ltra"));
                map.EnableFeature(Tag("ltrm"));
                break;
            case ShapingDirection.RightToLeft:
                map.EnableFeature(Tag("rtla"));
                map.AddFeature(Tag("rtlm"));
                break;
        }

        // Automatic fractions.
        map.AddFeature(Tag("frac"));
        map.AddFeature(Tag("numr"));
        map.AddFeature(Tag("dnom"));

        map.EnableFeature(Tag("rand"), FeatureFlags.Random, FeatureMap.MaxValue);

        // 'Harf' is taken as required, 'HARF' as discretionary.
        map.EnableFeature(Tag("Harf"));
        map.EnableFeature(Tag("HARF"));

        if (planner.Shaper.HasCollectFeatures)
        {
            map.IsSimple = false;
            planner.Shaper.CollectFeatures(planner);
        }

        map.EnableFeature(Tag("Buzz"));
        map.EnableFeature(Tag("BUZZ"));

        foreach ((uint tag, FeatureFlags flags) in CommonFeatures)
        {
            map.AddFeature(tag, flags);
        }

        if (Directions.IsHorizontal(planner.Direction))
        {
            foreach ((uint tag, FeatureFlags flags) in HorizontalFeatures)
            {
                map.AddFeature(tag, flags);
            }
        }
        else
        {
            // Only 'vert' applies vertically, wherever in the font it is listed.
            map.EnableFeature(Tag("vert"), FeatureFlags.GlobalSearch);
        }

        if (userFeatures.Count > 0)
        {
            map.IsSimple = false;
        }

        foreach (FontFeature feature in userFeatures)
        {
            map.AddFeature(feature.TagValue, feature.IsGlobal ? FeatureFlags.Global : FeatureFlags.None, feature.Value);
        }

        planner.Shaper.OverrideFeatures(planner);
    }

    // hb_ot_shape_planner_t::compile.
    private void Compile(ShapePlanner planner, ReadOnlySpan<int> variationsIndex, ShapingBuffer budget)
    {
        planner.Map.Compile(Map, variationsIndex, budget);
        ShapingFont font = planner.Font;

        FracMask = Map.Get1Mask(Tag("frac"));
        NumrMask = Map.Get1Mask(Tag("numr"));
        DnomMask = Map.Get1Mask(Tag("dnom"));
        HasFrac = FracMask != 0 || (NumrMask != 0 && DnomMask != 0);

        RtlmMask = Map.Get1Mask(Tag("rtlm"));
        HasVert = Map.Get1Mask(Tag("vert")) != 0;

        uint kernTag = Directions.IsHorizontal(Direction) ? Tag("kern") : Tag("vkrn");
        KernMask = Map.GetMask(kernTag);
        RequestedKerning = KernMask != 0;

        bool hasGposKern = Map.GetFeatureIndex(1, kernTag) != LayoutTable.NotFound;
        bool disableGpos = Shaper.GposTag != 0 && Shaper.GposTag != Map.ChosenScript[1];

        // GDEF or Unicode gives the glyph classes.
        FallbackGlyphClasses = !font.Gdef.HasGlyphClasses;

        // GPOS, kern or the fallback positions; morx, kerx and trak are not read (shaping plan D10).
        bool hasGpos = !disableGpos && font.Gpos.HasData;
        ApplyGpos = hasGpos;
        if (!hasGposKern || !ApplyGpos)
        {
            ApplyKern = font.HasKerning;
        }

        ApplyFallbackKern = !(ApplyGpos || ApplyKern);

        // HarfBuzz keeps marks unzeroed and unadjusted for a kern table with a state machine or cross-stream
        // subtables, which are skipped here (D10), so the font shapes as if it had none.
        ZeroMarks = planner.ScriptZeroMarks;
        HasGposMark = Map.Get1Mask(Tag("mark")) != 0;

        AdjustMarkPositioningWhenZeroing = !ApplyGpos;
        FallbackMarkPositioning = AdjustMarkPositioningWhenZeroing && planner.ScriptFallbackMarkPositioning;
    }
}
