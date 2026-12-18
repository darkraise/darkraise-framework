// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-layout-common.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Shaping.OpenType;

// The script, language system, feature and lookup lists of GSUB or GPOS (GSUBGPOS version 1). Indices follow
// HarfBuzz: NotFound (0xFFFF) names the Null script or the default language system, and a Null offset reads as an
// empty structure.
internal sealed class LayoutTable
{
    public const int NotFound = 0xFFFF;

    private readonly TableReader _table;
    private readonly int _scriptList;
    private readonly int _featureList;
    private readonly int _lookupList;

    private LayoutTable(TableReader table, int scriptList, int featureList, int lookupList)
    {
        _table = table;
        _scriptList = scriptList;
        _featureList = featureList;
        _lookupList = lookupList;
    }

    public static LayoutTable Empty { get; } = new(default, 0, 0, 0);

    public bool HasData => _table.Length != 0;

    public TableReader Reader => _table;

    public int ScriptCount => _scriptList == 0 ? 0 : _table.UInt16(_scriptList);

    public int FeatureCount => _featureList == 0 ? 0 : _table.UInt16(_featureList);

    public int LookupCount => _lookupList == 0 ? 0 : _table.UInt16(_lookupList);

    public int LookupListOffset => _lookupList;

    // Reads the header and checks every list, script, language system and feature it names lies in the table; a
    // damaged one throws MalformedFileException, which ShapingFont turns into the table's drop warning.
    public static LayoutTable Read(TableReader table, ShapingFontBudget budget)
    {
        if (table.UInt16(0) != 1)
        {
            return Empty;
        }

        var layout = new LayoutTable(table, table.UInt16(4), table.UInt16(6), table.UInt16(8));
        layout.Check(budget);
        return layout;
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

    private void Check(ShapingFontBudget budget)
    {
        if (_scriptList != 0)
        {
            _table.Require(_scriptList + 2, ScriptCount, 6);
            for (int script = 0; script < ScriptCount; script++)
            {
                budget.Step();
                int offset = ScriptOffset(script);
                if (offset == 0)
                {
                    continue;
                }

                _table.Require(offset + 4, _table.UInt16(offset + 2), 6);
                CheckLangSys(LangSysOffset(script, NotFound));
                for (int language = 0; language < GetLangSysCount(script); language++)
                {
                    budget.Step();
                    CheckLangSys(LangSysOffset(script, language));
                }
            }
        }

        if (_featureList != 0)
        {
            _table.Require(_featureList + 2, FeatureCount, 6);
            for (int feature = 0; feature < FeatureCount; feature++)
            {
                budget.Step();
                int offset = FeatureOffset(feature);
                if (offset != 0)
                {
                    _table.Require(offset + 4, _table.UInt16(offset + 2), 2);
                }
            }
        }

        if (_lookupList != 0)
        {
            _table.Require(_lookupList + 2, LookupCount, 2);
        }
    }

    private void CheckLangSys(int offset)
    {
        if (offset != 0)
        {
            _table.Require(offset + 6, _table.UInt16(offset + 4), 2);
        }
    }
}
