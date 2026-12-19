// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-map.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Text.Shaping.OpenType;
using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping;

// hb_ot_map_feature_flags_t.
[Flags]
internal enum FeatureFlags
{
    None = 0,

    // Applies to every character, so no mask bit is allocated for it.
    Global = 0x01,

    // Has a fallback implementation, so it keeps its mask bit when the font lacks it.
    HasFallback = 0x02,

    // Does not skip ZWNJ when matching context, or ZWJ when matching input.
    ManualZwnj = 0x04,
    ManualZwj = 0x08,
    ManualJoiners = ManualZwnj | ManualZwj,
    GlobalManualJoiners = Global | ManualJoiners,
    GlobalHasFallback = Global | HasFallback,

    // Not found in the language system: take one from the whole feature list.
    GlobalSearch = 0x10,

    // Picks an AlternateSubst alternate at random.
    Random = 0x20,

    // Lookups stay inside one syllable.
    PerSyllable = 0x40,
}

// A pause between stages: true when it may have added glyphs.
internal delegate bool PauseFunc(ShapePlan plan, ShapingFont font, ShapingBuffer buffer);

// hb_ot_map_t: the features a plan turns on, their mask bits, and the lookups each stage of GSUB and GPOS applies.
internal sealed class FeatureMap
{
    public const int MaxBits = 8;
    public const int MaxValue = (1 << MaxBits) - 1;

    public readonly uint[] ChosenScript = new uint[2];
    public readonly bool[] FoundScript = new bool[2];
    public readonly List<LookupMap>[] Lookups =
    [
        [],
        [],
    ];
    public readonly List<StageMap>[] Stages =
    [
        [],
        [],
    ];

    public uint GlobalMask { get; set; }

    // Sorted by tag.
    public List<FeatureEntry> Features { get; } = [];

    public uint GetMask(uint tag, out int shift)
    {
        int index = Find(tag);
        shift = index >= 0 ? Features[index].Shift : 0;
        return index >= 0 ? Features[index].Mask : 0;
    }

    public uint GetMask(uint tag) => GetMask(tag, out _);

    public uint Get1Mask(uint tag)
    {
        int index = Find(tag);
        return index >= 0 ? Features[index].OneMask : 0;
    }

    public bool NeedsFallback(uint tag)
    {
        int index = Find(tag);
        return index >= 0 && Features[index].NeedsFallback;
    }

    public int GetFeatureIndex(int table, uint tag)
    {
        int index = Find(tag);
        return index >= 0 ? Features[index].Index[table] : LayoutTable.NotFound;
    }

    // get_feature_stage: the stage a feature's lookups are in, past every stage (no lookups) for a feature not mapped.
    public int GetFeatureStage(int table, uint tag)
    {
        int index = Find(tag);
        return index >= 0 ? Features[index].Stage[table] : int.MaxValue;
    }

    // The lookups of one stage: from the previous stage's last lookup to this one's.
    public (int Start, int End) GetStageLookups(int table, int stage)
    {
        List<StageMap> stages = Stages[table];
        if (stage > stages.Count)
        {
            return (0, 0);
        }

        int start = stage > 0 ? stages[stage - 1].LastLookup : 0;
        int end = stage < stages.Count ? stages[stage].LastLookup : Lookups[table].Count;
        return (start, end);
    }

    private int Find(uint tag)
    {
        int low = 0;
        int high = Features.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) >>> 1;
            uint found = Features[middle].Tag;
            if (tag < found)
            {
                high = middle - 1;
            }
            else if (tag > found)
            {
                low = middle + 1;
            }
            else
            {
                return middle;
            }
        }

        return -1;
    }

    // feature_map_t.
    internal sealed class FeatureEntry
    {
        public uint Tag;
        public readonly int[] Index = new int[2];
        public readonly int[] Stage = new int[2];
        public int Shift;
        public uint Mask;
        public uint OneMask;
        public bool NeedsFallback;
        public bool AutoZwnj;
        public bool AutoZwj;
        public bool Random;
        public bool PerSyllable;
    }

    // lookup_map_t.
    internal struct LookupMap
    {
        public int Index;
        public bool AutoZwnj;
        public bool AutoZwj;
        public bool Random;
        public bool PerSyllable;
        public uint Mask;
        public uint FeatureTag;
    }

    // stage_map_t.
    internal struct StageMap
    {
        public int LastLookup;
        public PauseFunc? Pause;
    }
}

// hb_ot_map_builder_t.
internal sealed class FeatureMapBuilder
{
    private const int GsubIndex = 0;
    private const int GposIndex = 1;

    private readonly LayoutTable[] _tables;
    private readonly int[] _scriptIndex = new int[2];
    private readonly int[] _languageIndex = new int[2];
    private readonly int[] _currentStage = new int[2];
    private readonly List<FeatureInfo> _featureInfos = [];
    private readonly List<StageInfo>[] _stages =
    [
        [],
        [],
    ];

    public FeatureMapBuilder(ShapingFont font, UnicodeScript script, string? language)
    {
        _tables = [font.Gsub, font.Gpos];

        // The script and language system of GSUB and GPOS, so features neither has waste no mask bits.
        Span<uint> scriptTags = stackalloc uint[OpenTypeTags.MaxTagsPerScript];
        Span<uint> languageTags = stackalloc uint[OpenTypeTags.MaxTagsPerLanguage];
        OpenTypeTags.FromScriptAndLanguage(
            script,
            language,
            scriptTags,
            out int scriptCount,
            languageTags,
            out int languageCount
        );
        for (int table = 0; table < 2; table++)
        {
            FoundScript[table] = SelectScript(
                _tables[table],
                scriptTags[..scriptCount],
                out _scriptIndex[table],
                out ChosenScript[table]
            );
            SelectLanguage(_tables[table], _scriptIndex[table], languageTags[..languageCount], out _languageIndex[table]);
        }
    }

    public bool IsSimple { get; set; }

    public uint[] ChosenScript { get; } = new uint[2];

    public bool[] FoundScript { get; } = new bool[2];

    public void AddFeature(uint tag, FeatureFlags flags = FeatureFlags.None, uint value = 1)
    {
        if (tag == 0)
        {
            return;
        }

        _featureInfos.Add(
            new FeatureInfo
            {
                Tag = tag,
                Seq = _featureInfos.Count + 1,
                MaxValue = value,
                Flags = flags,
                DefaultValue = (flags & FeatureFlags.Global) != 0 ? value : 0,
                Stage0 = _currentStage[0],
                Stage1 = _currentStage[1],
            }
        );
    }

    public void EnableFeature(uint tag, FeatureFlags flags = FeatureFlags.None, uint value = 1) =>
        AddFeature(tag, FeatureFlags.Global | flags, value);

    public void DisableFeature(uint tag) => AddFeature(tag, FeatureFlags.Global, 0);

    public void AddGsubPause(PauseFunc? pause) => AddPause(GsubIndex, pause);

    public void AddGposPause(PauseFunc? pause) => AddPause(GposIndex, pause);

    public bool HasFeature(uint tag)
    {
        for (int table = 0; table < 2; table++)
        {
            int langSys = _tables[table].LangSysOffset(_scriptIndex[table], _languageIndex[table]);
            if (FindLanguageFeature(_tables[table], langSys, tag) != LayoutTable.NotFound)
            {
                return true;
            }
        }

        return false;
    }

    public void Compile(FeatureMap map, ReadOnlySpan<int> variationsIndex, ShapingBuffer budget)
    {
        const int globalBitShift = 31;
        const uint globalBitMask = 1u << globalBitShift;
        map.GlobalMask = globalBitMask;

        // The required feature applies in stage 0, or in the stage of its tag when the shaper knows the tag.
        Span<int> requiredFeatureIndex = stackalloc int[2];
        Span<uint> requiredFeatureTag = stackalloc uint[2];
        Span<int> requiredFeatureStage = stackalloc int[2];
        for (int table = 0; table < 2; table++)
        {
            map.ChosenScript[table] = ChosenScript[table];
            map.FoundScript[table] = FoundScript[table];
            int langSys = _tables[table].LangSysOffset(_scriptIndex[table], _languageIndex[table]);
            requiredFeatureIndex[table] = _tables[table].GetRequiredFeatureIndex(langSys);
            requiredFeatureTag[table] = _tables[table].GetFeatureTag(requiredFeatureIndex[table]);
        }

        // Sort the features and merge duplicates.
        if (_featureInfos.Count > 0)
        {
            if (!IsSimple)
            {
                _featureInfos.Sort(static (a, b) => a.Tag != b.Tag ? a.Tag.CompareTo(b.Tag) : a.Seq.CompareTo(b.Seq));
            }

            int j = 0;
            for (int i = 1; i < _featureInfos.Count; i++)
            {
                FeatureInfo next = _featureInfos[i];
                if (next.Tag != _featureInfos[j].Tag)
                {
                    _featureInfos[++j] = next;
                    continue;
                }

                FeatureInfo kept = _featureInfos[j];
                if ((next.Flags & FeatureFlags.Global) != 0)
                {
                    kept.Flags |= FeatureFlags.Global;
                    kept.MaxValue = next.MaxValue;
                    kept.DefaultValue = next.DefaultValue;
                }
                else
                {
                    kept.Flags &= ~FeatureFlags.Global;
                    kept.MaxValue = Math.Max(kept.MaxValue, next.MaxValue);
                }

                kept.Flags |= next.Flags & FeatureFlags.HasFallback;
                kept.Stage0 = Math.Min(kept.Stage0, next.Stage0);
                kept.Stage1 = Math.Min(kept.Stage1, next.Stage1);
                _featureInfos[j] = kept;
            }

            _featureInfos.RemoveRange(j + 1, _featureInfos.Count - j - 1);
        }

        Dictionary<uint, int>[] featureIndices = [CollectFeaturesMap(GsubIndex, budget), CollectFeaturesMap(GposIndex, budget)];

        // Allocate the mask bits; the glyph flags take the lowest.
        int nextBit = BitOperations.PopCount(GlyphFlag.Defined) + 1;
        Span<int> featureIndex = stackalloc int[2];
        foreach (FeatureInfo info in _featureInfos)
        {
            bool usesGlobalBit = (info.Flags & FeatureFlags.Global) != 0 && info.MaxValue == 1;
            int bitsNeeded = usesGlobalBit ? 0 : Math.Min(FeatureMap.MaxBits, BitStorage(info.MaxValue));
            if (info.MaxValue == 0 || nextBit + bitsNeeded >= globalBitShift)
            {
                // Disabled, or no bits left.
                continue;
            }

            bool found = false;
            for (int table = 0; table < 2; table++)
            {
                if (requiredFeatureTag[table] == info.Tag)
                {
                    requiredFeatureStage[table] = table == 0 ? info.Stage0 : info.Stage1;
                }

                if (featureIndices[table].TryGetValue(info.Tag, out int index))
                {
                    featureIndex[table] = index;
                    found = true;
                }
                else
                {
                    featureIndex[table] = LayoutTable.NotFound;
                }
            }

            if (!found && (info.Flags & FeatureFlags.GlobalSearch) != 0)
            {
                for (int table = 0; table < 2; table++)
                {
                    featureIndex[table] = FindTableFeature(_tables[table], info.Tag, budget);
                    found |= featureIndex[table] != LayoutTable.NotFound;
                }
            }

            if (!found && (info.Flags & FeatureFlags.HasFallback) == 0)
            {
                continue;
            }

            var entry = new FeatureMap.FeatureEntry
            {
                Tag = info.Tag,
                AutoZwnj = (info.Flags & FeatureFlags.ManualZwnj) == 0,
                AutoZwj = (info.Flags & FeatureFlags.ManualZwj) == 0,
                Random = (info.Flags & FeatureFlags.Random) != 0,
                PerSyllable = (info.Flags & FeatureFlags.PerSyllable) != 0,
                NeedsFallback = !found,
            };
            entry.Index[0] = featureIndex[0];
            entry.Index[1] = featureIndex[1];
            entry.Stage[0] = info.Stage0;
            entry.Stage[1] = info.Stage1;
            if (usesGlobalBit)
            {
                entry.Shift = globalBitShift;
                entry.Mask = globalBitMask;
            }
            else
            {
                entry.Shift = nextBit;
                entry.Mask = (uint)((1L << (nextBit + bitsNeeded)) - (1L << nextBit));
                nextBit += bitsNeeded;
                map.GlobalMask |= (info.DefaultValue << entry.Shift) & entry.Mask;
            }

            entry.OneMask = (1u << entry.Shift) & entry.Mask;
            map.Features.Add(entry);
        }

        if (IsSimple)
        {
            map.Features.Sort(static (a, b) => a.Tag.CompareTo(b.Tag));
        }

        AddGsubPause(null);
        AddGposPause(null);

        for (int table = 0; table < 2; table++)
        {
            // The lookups of each stage's features, sorted and merged.
            List<FeatureMap.LookupMap> lookups = map.Lookups[table];
            int stageIndex = 0;
            int lastNumLookups = 0;
            for (int stage = 0; stage < _currentStage[table]; stage++)
            {
                if (requiredFeatureIndex[table] != LayoutTable.NotFound && requiredFeatureStage[table] == stage)
                {
                    AddLookups(
                        map,
                        table,
                        requiredFeatureIndex[table],
                        variationsIndex[table],
                        globalBitMask,
                        true,
                        true,
                        false,
                        false,
                        0x20202020,
                        budget
                    );
                }

                foreach (FeatureMap.FeatureEntry feature in map.Features)
                {
                    if (feature.Stage[table] == stage)
                    {
                        AddLookups(
                            map,
                            table,
                            feature.Index[table],
                            variationsIndex[table],
                            feature.Mask,
                            feature.AutoZwnj,
                            feature.AutoZwj,
                            feature.Random,
                            feature.PerSyllable,
                            feature.Tag,
                            budget
                        );
                    }
                }

                if (lastNumLookups + 1 < lookups.Count)
                {
                    // List.Sort is not stable: order equal indices by their position so the merge below keeps
                    // HarfBuzz's first entry.
                    var stageLookups = lookups.GetRange(lastNumLookups, lookups.Count - lastNumLookups);
                    var order = new int[stageLookups.Count];
                    for (int k = 0; k < order.Length; k++)
                    {
                        order[k] = k;
                    }

                    Array.Sort(
                        order,
                        (x, y) =>
                            stageLookups[x].Index != stageLookups[y].Index
                                ? stageLookups[x].Index.CompareTo(stageLookups[y].Index)
                                : x.CompareTo(y)
                    );
                    for (int k = 0; k < order.Length; k++)
                    {
                        lookups[lastNumLookups + k] = stageLookups[order[k]];
                    }

                    int j = lastNumLookups;
                    for (int i = j + 1; i < lookups.Count; i++)
                    {
                        if (lookups[i].Index != lookups[j].Index)
                        {
                            lookups[++j] = lookups[i];
                        }
                        else
                        {
                            FeatureMap.LookupMap merged = lookups[j];
                            merged.Mask |= lookups[i].Mask;
                            merged.AutoZwnj &= lookups[i].AutoZwnj;
                            merged.AutoZwj &= lookups[i].AutoZwj;
                            lookups[j] = merged;
                        }
                    }

                    lookups.RemoveRange(j + 1, lookups.Count - j - 1);
                }

                lastNumLookups = lookups.Count;
                if (stageIndex < _stages[table].Count && _stages[table][stageIndex].Index == stage)
                {
                    map.Stages[table]
                        .Add(new FeatureMap.StageMap { LastLookup = lastNumLookups, Pause = _stages[table][stageIndex].Pause });
                    stageIndex++;
                }
            }
        }
    }

    // hb_ot_layout_table_select_script: the first tag the table has, else 'DFLT', 'dflt' or 'latn' (not counted as
    // found), else none.
    private static bool SelectScript(LayoutTable table, ReadOnlySpan<uint> tags, out int index, out uint chosen)
    {
        foreach (uint tag in tags)
        {
            if (table.FindScriptIndex(tag, out index))
            {
                chosen = tag;
                return true;
            }
        }

        foreach (
            uint fallback in (ReadOnlySpan<uint>)
                [OpenTypeTags.DefaultScript, OpenTypeTags.DefaultLanguage, OpenTypeTags.LatinScript]
        )
        {
            if (table.FindScriptIndex(fallback, out index))
            {
                chosen = fallback;
                return false;
            }
        }

        index = LayoutTable.NotFound;
        chosen = 0;
        return false;
    }

    // hb_ot_layout_script_select_language: the first tag the script has, else 'dflt', else the default language system.
    private static void SelectLanguage(LayoutTable table, int script, ReadOnlySpan<uint> tags, out int index)
    {
        foreach (uint tag in tags)
        {
            if (table.FindLangSysIndex(script, tag, out index))
            {
                return;
            }
        }

        if (!table.FindLangSysIndex(script, OpenTypeTags.DefaultLanguage, out index))
        {
            index = LayoutTable.NotFound;
        }
    }

    private static int FindLanguageFeature(LayoutTable table, int langSys, uint tag)
    {
        int count = table.GetLangSysFeatureCount(langSys);
        for (int i = 0; i < count; i++)
        {
            int featureIndex = table.GetLangSysFeatureIndex(langSys, i);
            if (tag == table.GetFeatureTag(featureIndex))
            {
                return featureIndex;
            }
        }

        return LayoutTable.NotFound;
    }

    // hb_ot_layout_table_find_feature: the first feature of the whole list with the tag.
    private static int FindTableFeature(LayoutTable table, uint tag, ShapingBuffer budget)
    {
        int count = table.FeatureCount;
        budget.ConsumeOperations(count);
        for (int i = 0; i < count; i++)
        {
            if (table.GetFeatureTag(i) == tag)
            {
                return i;
            }
        }

        return LayoutTable.NotFound;
    }

    private static int BitStorage(uint value) => 32 - BitOperations.LeadingZeroCount(value);

    // hb_ot_layout_collect_features_map: each tag's feature index in the language system, earlier entries winning.
    private Dictionary<uint, int> CollectFeaturesMap(int table, ShapingBuffer budget)
    {
        LayoutTable layout = _tables[table];
        int langSys = layout.LangSysOffset(_scriptIndex[table], _languageIndex[table]);
        int count = layout.GetLangSysFeatureCount(langSys);
        budget.ConsumeOperations(count);
        var map = new Dictionary<uint, int>(count);
        for (int i = count; i > 0; i--)
        {
            int featureIndex = layout.GetLangSysFeatureIndex(langSys, i - 1);
            map[layout.GetFeatureTag(featureIndex)] = featureIndex;
        }

        map.Remove(0);
        return map;
    }

    private void AddLookups(
        FeatureMap map,
        int table,
        int featureIndex,
        int variationsIndex,
        uint mask,
        bool autoZwnj,
        bool autoZwj,
        bool random,
        bool perSyllable,
        uint featureTag,
        ShapingBuffer budget
    )
    {
        LayoutTable layout = _tables[table];
        int lookupCount = layout.LookupCount;
        int feature = layout.FeatureOffset(featureIndex, variationsIndex, budget);
        int count = layout.GetFeatureLookupCount(feature);
        budget.ConsumeOperations(count);
        for (int i = 0; i < count; i++)
        {
            int lookupIndex = layout.GetFeatureLookupIndex(feature, i);
            if (lookupIndex >= lookupCount)
            {
                continue;
            }

            map.Lookups[table]
                .Add(
                    new FeatureMap.LookupMap
                    {
                        Mask = mask,
                        Index = lookupIndex,
                        AutoZwnj = autoZwnj,
                        AutoZwj = autoZwj,
                        Random = random,
                        PerSyllable = perSyllable,
                        FeatureTag = featureTag,
                    }
                );
        }
    }

    private void AddPause(int table, PauseFunc? pause)
    {
        _stages[table].Add(new StageInfo(_currentStage[table], pause));
        _currentStage[table]++;
    }

    private struct FeatureInfo
    {
        public uint Tag;
        public int Seq;
        public uint MaxValue;
        public FeatureFlags Flags;
        public uint DefaultValue;
        public int Stage0;
        public int Stage1;
    }

    private readonly record struct StageInfo(int Index, PauseFunc? Pause);
}
