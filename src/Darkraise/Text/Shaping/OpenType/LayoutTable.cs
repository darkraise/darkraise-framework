// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-layout-common.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;

namespace Darkraise.Text.Shaping.OpenType;

// Returns the coverage entries it visited.
internal delegate int CoverageCollector(TableReader table, int type, int subtable, ref SetDigest digest);

// The script, language system, feature and lookup lists of GSUB or GPOS (GSUBGPOS version 1), read after HarfBuzz's
// sanitizer. Indices follow HarfBuzz: NotFound (0xFFFF) names the Null script or the default language system, and a
// Null offset reads as an empty structure. Version 2 (24-bit offsets) needs HarfBuzz's experimental API and reads as
// no table, as there.
internal sealed class LayoutTable
{
    public const int NotFound = 0xFFFF;

    // FeatureVariations::NOT_FOUND_INDEX.
    public const int NoVariations = -1;

    // LookupFlag.
    public const int RightToLeft = 0x0001;
    public const int IgnoreFlags = 0x000E;
    public const int UseMarkFilteringSet = 0x0010;
    public const int MarkAttachmentType = 0xFF00;

    // The deepest chain of FeatureVariations conditions checked; HarfBuzz's recursion has no bound, and a deeper chain
    // fails as a bad offset here instead of reaching the stack's end.
    private const int MaxConditionDepth = 256;

    private readonly TableReader _table;
    private readonly int _scriptList;
    private readonly int _featureList;
    private readonly int _lookupList;

    private LayoutTable(TableReader table, int scriptList, int featureList, int lookupList, int featureVariations)
    {
        _table = table;
        _scriptList = scriptList;
        _featureList = featureList;
        _lookupList = lookupList;
        FeatureVariationsOffset = featureVariations;
    }

    public static LayoutTable Empty { get; } = new(default, 0, 0, 0, 0);

    // hb_ot_layout_lookup_accelerator_t's digests, by lookup index, built on first use; shared across threads.
    private StrongBox<SetDigest>?[]? _lookupDigests;

    // GSUBGPOS 1.1's FeatureVariations, 0 when there is none.
    public int FeatureVariationsOffset { get; }

    public bool HasData => _table.Length != 0;

    public TableReader Reader => _table;

    public int ScriptCount => _scriptList == 0 ? 0 : _table.UInt16(_scriptList);

    public int FeatureCount => _featureList == 0 ? 0 : _table.UInt16(_featureList);

    public int LookupCount => _lookupList == 0 ? 0 : _table.UInt16(_lookupList);

    public int LookupListOffset => _lookupList;

    // A sanitized table's lists.
    public static LayoutTable Create(TableReader table)
    {
        if (table.Length == 0 || table.UInt16(0) != 1)
        {
            return Empty;
        }

        int featureVariations = table.UInt32(0) >= 0x00010001 ? (int)table.UInt32(10) : 0;
        return new LayoutTable(table, table.UInt16(4), table.UInt16(6), table.UInt16(8), featureVariations);
    }

    public uint GetScriptTag(int index) => _table.UInt32(_scriptList + 2 + (6 * index));

    // RecordListOf<Script>::find_index: a binary search over the tags, as HarfBuzz's bfind.
    public bool FindScriptIndex(uint tag, out int index) => FindRecord(_scriptList, ScriptCount, tag, out index);

    public int GetLangSysCount(int script)
    {
        int offset = ScriptOffset(script);
        return offset == 0 ? 0 : _table.UInt16(offset + 2);
    }

    public bool FindLangSysIndex(int script, uint tag, out int index)
    {
        int offset = ScriptOffset(script);
        return FindRecord(offset == 0 ? 0 : offset + 2, GetLangSysCount(script), tag, out index);
    }

    // The LangSys of a script: the default one for NotFound; 0 for the Null LangSys.
    public int LangSysOffset(int script, int language)
    {
        int offset = ScriptOffset(script);
        if (offset == 0)
        {
            return 0;
        }

        if (language == NotFound)
        {
            int defaultOffset = _table.UInt16(offset);
            return defaultOffset == 0 ? 0 : offset + defaultOffset;
        }

        int langSys = _table.UInt16(offset + 4 + (6 * language) + 4);
        return langSys == 0 ? 0 : offset + langSys;
    }

    // The Null LangSys has no required feature (its reqFeatureIndex is 0xFFFF).
    public int GetRequiredFeatureIndex(int langSys) => langSys == 0 ? NotFound : _table.UInt16(langSys + 2);

    public int GetLangSysFeatureCount(int langSys) => langSys == 0 ? 0 : _table.UInt16(langSys + 4);

    public int GetLangSysFeatureIndex(int langSys, int i) => _table.UInt16(langSys + 6 + (2 * i));

    // The Null record's tag, 0, for NotFound or an index past the list.
    public uint GetFeatureTag(int feature) =>
        feature == NotFound || feature >= FeatureCount ? 0 : _table.UInt32(_featureList + 2 + (6 * feature));

    // GSUBGPOS::get_feature_variation: the feature a FeatureVariations record substitutes, else the listed one; the
    // substitutions scanned are charged to the plan's budget.
    public int FeatureOffset(int feature, int variationsIndex, ShapingBuffer budget)
    {
        if (variationsIndex != NoVariations && FeatureVariationsOffset != 0)
        {
            int record = FeatureVariationsOffset + 8 + (8 * variationsIndex);
            int substitutions = (int)_table.UInt32(record + 4);
            if (substitutions != 0)
            {
                int table = FeatureVariationsOffset + substitutions;
                int count = _table.UInt16(table + 4);
                for (int i = 0; i < count; i++)
                {
                    int substitution = table + 6 + (6 * i);
                    if (_table.UInt16(substitution) == feature)
                    {
                        budget.ConsumeOperations(i + 1);
                        int alternate = (int)_table.UInt32(substitution + 2);
                        return alternate == 0 ? 0 : table + alternate;
                    }
                }

                budget.ConsumeOperations(count);
            }
        }

        return FeatureOffset(feature);
    }

    // FeatureVariations::find_index: the first record whose condition set holds at the font's coordinates, or
    // NoVariations. A Null condition set holds everywhere. The conditions were sanitized with their depth bounded, and
    // evaluating them reaches no condition the sanitizer did not, so the sanitize budget bounds this work too. A
    // ConditionValue's delta is read once per index: each store row costs its regions once, so the store's own size
    // bounds that work.
    public int FindVariationsIndex(VariationDeltas deltas, CancellationToken cancellationToken)
    {
        if (FeatureVariationsOffset == 0)
        {
            return NoVariations;
        }

        var walk = new ConditionWalk(deltas, cancellationToken);
        uint count = _table.UInt32(FeatureVariationsOffset + 4);
        for (int i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int set = (int)_table.UInt32(FeatureVariationsOffset + 8 + (8 * i));
            if (set == 0 || EvaluateConditionSet(FeatureVariationsOffset + set, walk))
            {
                return i;
            }
        }

        return NoVariations;
    }

    public int FeatureOffset(int feature)
    {
        if (feature == NotFound || _featureList == 0 || feature >= FeatureCount)
        {
            return 0;
        }

        int offset = _table.UInt16(_featureList + 2 + (6 * feature) + 4);
        return offset == 0 ? 0 : _featureList + offset;
    }

    public int GetFeatureLookupCount(int featureOffset) => featureOffset == 0 ? 0 : _table.UInt16(featureOffset + 2);

    public int GetFeatureLookupIndex(int featureOffset, int i) => _table.UInt16(featureOffset + 4 + (2 * i));

    // ConditionSet::evaluate: every condition holds; a Null condition is the Null Condition, of format 0, which fails.
    private bool EvaluateConditionSet(int set, ConditionWalk walk)
    {
        int count = _table.UInt16(set);
        for (int i = 0; i < count; i++)
        {
            int condition = (int)_table.UInt32(set + 2 + (4 * i));
            if (!EvaluateCondition(condition == 0 ? 0 : set + condition, walk))
            {
                return false;
            }
        }

        return true;
    }

    // Condition::evaluate: an axis range (format 1), a value from the GDEF store (2), and, or (3, 4) and not (5); any other
    // format, and the Null condition at 0, is false.
    private bool EvaluateCondition(int condition, ConditionWalk walk)
    {
        if (condition == 0)
        {
            return false;
        }

        walk.Step();
        VariationDeltas deltas = walk.Deltas;

        switch (_table.UInt16(condition))
        {
            case 1:
            {
                int axis = _table.UInt16(condition + 2);
                int coordinate = axis < deltas.Coords.Length ? deltas.Coords[axis] : 0;
                return _table.Int16(condition + 4) <= coordinate && coordinate <= _table.Int16(condition + 6);
            }
            case 2:
            {
                // C++ adds the float delta to an int: truncation toward zero.
                int value = (int)(_table.Int16(condition + 2) + walk.GetDelta(_table.UInt32(condition + 4)));
                return value > 0;
            }
            case 3:
            case 4:
            {
                bool any = _table.UInt16(condition) == 4;
                int count = _table.UInt8(condition + 2);
                for (int i = 0; i < count; i++)
                {
                    if (EvaluateCondition(Offset24(condition, condition + 3 + (3 * i)), walk) == any)
                    {
                        return any;
                    }
                }

                return !any;
            }
            case 5:
                return !EvaluateCondition(Offset24(condition, condition + 2), walk);
            default:
                return false;
        }
    }

    private int Offset24(int from, int at)
    {
        int offset = (_table.UInt16(at) << 8) | _table.UInt8(at + 2);
        return offset == 0 ? 0 : from + offset;
    }

    private int ScriptOffset(int script)
    {
        if (script == NotFound || _scriptList == 0 || script >= ScriptCount)
        {
            return 0;
        }

        int offset = _table.UInt16(_scriptList + 2 + (6 * script) + 4);
        return offset == 0 ? 0 : _scriptList + offset;
    }

    private bool FindRecord(int list, int count, uint tag, out int index)
    {
        int low = 0;
        int high = count - 1;
        while (low <= high)
        {
            int middle = (low + high) >>> 1;
            uint found = _table.UInt32(list + 2 + (6 * middle));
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
                index = middle;
                return true;
            }
        }

        index = NotFound;
        return false;
    }

    // Lookup::get_props and the lookup list: the lookup's offset in the table, 0 for an index past the list or a Null
    // lookup (no subtables).
    public int LookupOffset(int index)
    {
        if (_lookupList == 0 || (uint)index >= (uint)LookupCount)
        {
            return 0;
        }

        int offset = _table.UInt16(_lookupList + 2 + (2 * index));
        return offset == 0 ? 0 : _lookupList + offset;
    }

    // The union of the coverage digests of a lookup's subtables, collected once per lookup by the table's own collector,
    // the entries visited charged to the call that collects it.
    public SetDigest GetLookupDigest(int lookupIndex, CoverageCollector collect, ShapingBuffer budget)
    {
        StrongBox<SetDigest>?[] digests =
            Volatile.Read(ref _lookupDigests)
            ?? Interlocked.CompareExchange(ref _lookupDigests, new StrongBox<SetDigest>?[LookupCount], null)
            ?? _lookupDigests;
        StrongBox<SetDigest>? cached = Volatile.Read(ref digests[lookupIndex]);
        if (cached is not null)
        {
            return cached.Value;
        }

        var digest = default(SetDigest);
        int lookup = LookupOffset(lookupIndex);
        int type = GetLookupType(lookup);
        for (int i = 0; i < GetSubtableCount(lookup); i++)
        {
            budget.ConsumeOperations(1 + collect(_table, type, GetSubtableOffset(lookup, i), ref digest));
        }

        Volatile.Write(ref digests[lookupIndex], new StrongBox<SetDigest>(digest));
        return digest;
    }

    public int GetLookupType(int lookup) => lookup == 0 ? 0 : _table.UInt16(lookup);

    // The LookupFlag in the low 16 bits and, with UseMarkFilteringSet, the set's index in the high 16.
    public int GetLookupProps(int lookup)
    {
        if (lookup == 0)
        {
            return 0;
        }

        int flag = _table.UInt16(lookup + 2);
        if ((flag & UseMarkFilteringSet) != 0)
        {
            flag += _table.UInt16(lookup + 6 + (2 * GetSubtableCount(lookup))) << 16;
        }

        return flag;
    }

    public int GetSubtableCount(int lookup) => lookup == 0 ? 0 : _table.UInt16(lookup + 4);

    // The subtable's offset in the table, 0 for a Null one.
    public int GetSubtableOffset(int lookup, int index)
    {
        int offset = _table.UInt16(lookup + 6 + (2 * index));
        return offset == 0 ? 0 : lookup + offset;
    }

    // GSUBGPOS::sanitize with the lookup subtables' own checks; another major version is accepted and reads as no table.
    public static bool Sanitize(Sanitizer s, int position, SanitizeFunc<int> subtable, int extensionType)
    {
        if (!s.CheckStruct(position, 4))
        {
            return false;
        }

        if (s.UInt16(position) != 1)
        {
            return true;
        }

        var lookups = new LookupSanitizer(subtable, extensionType);
        return s.Offset16(position + 4, position, static (s, list) => SanitizeRecordList(s, list, SanitizeScript))
            && s.Offset16(position + 6, position, static (s, list) => SanitizeRecordList(s, list, SanitizeFeature))
            && s.Offset16(
                position + 8,
                position,
                static (s, list, lookups) => s.Offset16Array(list, list, lookups.Sanitize, 0),
                lookups
            )
            && (s.UInt32(position) < 0x00010001 || s.Offset32(position + 10, position, SanitizeFeatureVariations));
    }

    // Feature::sanitize; the tag picks the FeatureParams check, and a 'size' feature whose params fail is tried again
    // with the offset from the feature list, as early Adobe tools wrote it.
    public static bool SanitizeFeature(Sanitizer s, int position, uint tag, int listBase)
    {
        if (!s.CheckStruct(position, 4) || !s.CheckArray16(position + 2, 2))
        {
            return false;
        }

        int original = s.UInt16(position);
        if (original == 0)
        {
            return true;
        }

        if (!s.Offset16(position, position, SanitizeFeatureParams, tag))
        {
            return false;
        }

        if (s.UInt16(position) == 0 && tag == SizeTag && listBase != 0 && listBase < position)
        {
            uint corrected = unchecked((uint)original - (uint)(position - listBase));
            if (
                corrected <= ushort.MaxValue
                && s.TrySet16(position, (int)corrected)
                && !s.Offset16(position, position, SanitizeFeatureParams, tag)
            )
            {
                return false;
            }
        }

        return true;
    }

    private const uint SizeTag = 0x73697A65;

    private static bool SanitizeFeatureParams(Sanitizer s, int position, uint tag)
    {
        if (tag == SizeTag)
        {
            if (!s.CheckStruct(position, 10))
            {
                return false;
            }

            int designSize = s.UInt16(position);
            int subfamilyId = s.UInt16(position + 2);
            int subfamilyNameId = s.UInt16(position + 4);
            int rangeStart = s.UInt16(position + 6);
            int rangeEnd = s.UInt16(position + 8);
            if (designSize == 0)
            {
                return false;
            }

            if (subfamilyId == 0 && subfamilyNameId == 0 && rangeStart == 0 && rangeEnd == 0)
            {
                return true;
            }

            return !(designSize < rangeStart || designSize > rangeEnd || subfamilyNameId < 256 || subfamilyNameId > 32767);
        }

        if ((tag & 0xFFFF0000u) == 0x73730000u)
        {
            return s.CheckStruct(position, 4);
        }

        if ((tag & 0xFFFF0000u) == 0x63760000u)
        {
            return s.CheckStruct(position, 14) && s.CheckArray16(position + 12, 3);
        }

        return true;
    }

    // RecordListOf<T>::sanitize: the records, each a tag and an offset from the list.
    private static bool SanitizeRecordList(Sanitizer s, int list, SanitizeFunc<(uint Tag, int Base)> target)
    {
        if (!s.CheckArray16(list, 6))
        {
            return false;
        }

        int count = s.UInt16(list);
        for (int i = 0; i < count; i++)
        {
            int record = list + 2 + (6 * i);
            if (!s.CheckStruct(record, 6) || !s.Offset16(record + 4, list, target, (s.UInt32(record), list)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SanitizeScript(Sanitizer s, int position, (uint Tag, int Base) record)
    {
        if (!s.Offset16(position, position, SanitizeLangSys) || !s.CheckArray16(position + 2, 6))
        {
            return false;
        }

        int count = s.UInt16(position + 2);
        for (int i = 0; i < count; i++)
        {
            int langSys = position + 4 + (6 * i);
            if (!s.CheckStruct(langSys, 6) || !s.Offset16(langSys + 4, position, SanitizeLangSys))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SanitizeLangSys(Sanitizer s, int position) =>
        s.CheckStruct(position, 6) && s.CheckArray16(position + 4, 2);

    private static bool SanitizeFeature(Sanitizer s, int position, (uint Tag, int Base) record) =>
        SanitizeFeature(s, position, record.Tag, record.Base);

    private static bool SanitizeFeatureVariations(Sanitizer s, int position)
    {
        if (!s.CheckStruct(position, 4) || s.UInt16(position) != 1)
        {
            return false;
        }

        if (!s.CheckStruct(position + 4, 4))
        {
            return false;
        }

        uint count = s.UInt32(position + 4);
        if (!s.CheckArray(position + 8, count, 8))
        {
            return false;
        }

        for (int i = 0; i < count; i++)
        {
            int record = position + 8 + (8 * i);
            if (
                !s.Offset32(record, position, static (s, set) => SanitizeConditionSet(s, set))
                || !s.Offset32(record + 4, position, SanitizeFeatureSubstitution)
            )
            {
                return false;
            }
        }

        return true;
    }

    private static bool SanitizeConditionSet(Sanitizer s, int position)
    {
        if (!s.CheckArray16(position, 4))
        {
            return false;
        }

        int count = s.UInt16(position);
        for (int i = 0; i < count; i++)
        {
            if (!s.Offset32(position + 2 + (4 * i), position, static (s, condition) => SanitizeCondition(s, condition, 1)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SanitizeCondition(Sanitizer s, int position, int depth)
    {
        if (!s.CheckStruct(position, 2) || depth > MaxConditionDepth)
        {
            return false;
        }

        switch (s.UInt16(position))
        {
            case 1:
            case 2:
                return s.CheckStruct(position, 8);
            case 3:
            case 4:
            {
                if (!s.CheckStruct(position + 2, 1))
                {
                    return false;
                }

                int count = s.UInt8(position + 2);
                if (!s.CheckArray(position + 3, count, 3))
                {
                    return false;
                }

                for (int i = 0; i < count; i++)
                {
                    if (!s.Offset24(position + 3 + (3 * i), position, (s, child) => SanitizeCondition(s, child, depth + 1)))
                    {
                        return false;
                    }
                }

                return true;
            }
            case 5:
                return s.Offset24(position + 2, position, (s, child) => SanitizeCondition(s, child, depth + 1));
            default:
                return true;
        }
    }

    private static bool SanitizeFeatureSubstitution(Sanitizer s, int position)
    {
        if (!s.CheckStruct(position, 4) || s.UInt16(position) != 1 || !s.CheckArray16(position + 4, 6))
        {
            return false;
        }

        int count = s.UInt16(position + 4);
        for (int i = 0; i < count; i++)
        {
            int record = position + 6 + (6 * i);
            if (
                !s.CheckStruct(record, 6)
                || !s.Offset32(record + 2, position, static (s, feature) => SanitizeFeature(s, feature, 0, 0))
            )
            {
                return false;
            }
        }

        return true;
    }

    // Lookup::sanitize: the subtable count goes toward HB_SANITIZE_MAX_SUBTABLES, and when nothing was edited, every
    // subtable of an Extension lookup must extend to the same type.
    private sealed class LookupSanitizer(SanitizeFunc<int> subtable, int extensionType)
    {
        public bool Sanitize(Sanitizer s, int lookup, int unused)
        {
            if (!s.CheckStruct(lookup, 6) || !s.CheckArray16(lookup + 4, 2))
            {
                return false;
            }

            int count = s.UInt16(lookup + 4);
            if (!s.VisitSubtables(count))
            {
                return false;
            }

            int flag = s.UInt16(lookup + 2);
            if ((flag & UseMarkFilteringSet) != 0 && !s.CheckStruct(lookup + 6 + (2 * count), 2))
            {
                return false;
            }

            int type = s.UInt16(lookup);
            if (!s.Offset16Array(lookup + 4, lookup, subtable, type))
            {
                return false;
            }

            if (type == extensionType && s.EditCount == 0 && count > 1)
            {
                int first = ExtensionType(s, lookup, 0);
                for (int i = 1; i < count; i++)
                {
                    if (ExtensionType(s, lookup, i) != first)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static int ExtensionType(Sanitizer s, int lookup, int index)
        {
            int offset = s.UInt16(lookup + 6 + (2 * index));
            return offset != 0 && s.UInt16(lookup + offset) == 1 ? s.UInt16(lookup + offset + 2) : 0;
        }
    }

    // The state of one FeatureVariations evaluation: the deltas read so far and a token check per 4,096 conditions.
    private sealed class ConditionWalk(VariationDeltas deltas, CancellationToken cancellationToken)
    {
        private readonly Dictionary<uint, float> _read = [];
        private int _steps;

        public VariationDeltas Deltas => deltas;

        public void Step()
        {
            if ((++_steps & 4_095) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        public float GetDelta(uint varIdx)
        {
            if (!_read.TryGetValue(varIdx, out float delta))
            {
                delta = deltas.GetDelta(varIdx, null);
                _read.Add(varIdx, delta);
            }

            return delta;
        }
    }
}
