using Darkraise.Text.Unicode.Data;

namespace Darkraise.Text.Unicode;

/// <summary>The scripts of one code point's Script_Extensions.</summary>
internal readonly struct ScriptExtensions
{
    private readonly ushort start;
    private readonly ushort end;
    private readonly byte single;
    private readonly bool isSingle;

    internal ScriptExtensions(byte script)
    {
        single = script;
        isSingle = true;
    }

    internal ScriptExtensions(ushort start, ushort end)
    {
        this.start = start;
        this.end = end;
    }

    internal int Count => isSingle ? 1 : end - start;

    internal UnicodeScript this[int index]
    {
        get
        {
            if ((uint)index >= (uint)Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            int palette = isSingle ? single : ScriptData.ExtensionScripts[start + index];
            return (UnicodeScript)ScriptData.ScriptTags[palette];
        }
    }

    /// <summary>The index into ScriptData.ScriptTags of the script at <paramref name="index"/>.</summary>
    internal byte GetPaletteIndex(int index) => isSingle ? single : ScriptData.ExtensionScripts[start + index];

    internal bool Contains(UnicodeScript script)
    {
        for (int i = 0; i < Count; i++)
        {
            if (this[i] == script)
                return true;
        }
        return false;
    }
}
