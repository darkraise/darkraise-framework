using System.Collections.Concurrent;
using System.Numerics;
using Darkraise.Text.Unicode;
using Darkraise.Text.Unicode.Data;

namespace Darkraise.Scripting.Runtime;

/// <summary>
/// The code points of each Unicode property a pattern can name (<c>\p{…}</c>), as sorted ranges that stand apart: general
/// categories, <c>Script</c>, <c>Script_Extensions</c> and the binary properties of ECMA-262. The properties of strings and
/// <c>Changes_When_NFKC_Casefolded</c> are not known.
/// </summary>
internal static class RegExpProperties
{
    private const int CodePoints = 0x110000;

    // The names below for each category, in the order of GeneralCategory.
    private const string CategoryNames =
        "Cc,Control,cntrl Cf,Format Cn,Unassigned Co,Private_Use Cs,Surrogate Ll,Lowercase_Letter Lm,Modifier_Letter "
        + "Lo,Other_Letter Lt,Titlecase_Letter Lu,Uppercase_Letter Mc,Spacing_Mark Me,Enclosing_Mark Mn,Nonspacing_Mark "
        + "Nd,Decimal_Number,digit Nl,Letter_Number No,Other_Number Pc,Connector_Punctuation Pd,Dash_Punctuation "
        + "Pe,Close_Punctuation Pf,Final_Punctuation Pi,Initial_Punctuation Po,Other_Punctuation Ps,Open_Punctuation "
        + "Sc,Currency_Symbol Sk,Modifier_Symbol Sm,Math_Symbol So,Other_Symbol Zl,Line_Separator Zp,Paragraph_Separator "
        + "Zs,Space_Separator";

    private static readonly Dictionary<string, uint> s_categories = ReadCategories();
    private static readonly Dictionary<string, int> s_scripts = ReadNames(ScriptData.Names);
    private static readonly Dictionary<string, int> s_binary = ReadNames(BinaryPropertyData.Names);

    // Each set is made once in a process: a pattern can name no more than the tables have.
    private static readonly ConcurrentDictionary<(char Kind, long Which), (int Low, int High)[]> s_sets = [];

    /// <summary>The set a property escape names, without its braces, or null when there is none.</summary>
    public static (int Low, int High)[]? Find(string name)
    {
        int equals = name.IndexOf('=', StringComparison.Ordinal);
        string value = name[(equals + 1)..];
        (char Kind, long Which) key;
        switch (equals < 0 ? null : name[..equals])
        {
            case null or "General_Category" or "gc" when s_categories.TryGetValue(value, out uint categories):
                key = ('c', categories);
                break;
            case "Script" or "sc" when s_scripts.TryGetValue(value, out int script):
                key = ('s', script);
                break;
            case "Script_Extensions" or "scx" when s_scripts.TryGetValue(value, out int script):
                key = ('x', script);
                break;
            case null when s_binary.TryGetValue(value, out int property):
                key = ('b', property);
                break;
            case null when value is "Any" or "ASCII" or "Assigned" or "Bidi_Mirrored" or "Bidi_M":
                key = (
                    value[..2] switch
                    {
                        "An" => '*',
                        "AS" => '7',
                        "As" => 'a',
                        _ => 'm',
                    },
                    0
                );
                break;
            default:
                return null;
        }
        if (s_sets.TryGetValue(key, out (int, int)[]? known))
            return known;
        Heap.Step(CodePoints >> 6);
        return s_sets.GetOrAdd(
            key,
            static key =>
                key.Kind switch
                {
                    'c' => OfCategories((uint)key.Which),
                    's' => Collect(code => ScriptTable.Get(code) == key.Which),
                    'x' => Collect(code => HasScript(UnicodeProperties.GetScriptExtensions(code), key.Which)),
                    'b' => Unpack((int)key.Which),
                    '*' => [(0, CodePoints - 1)],
                    '7' => [(0, 0x7F)],
                    'm' => Collect(UnicodeProperties.IsBidiMirrored),
                    'a' => OfCategories(~(1u << (int)GeneralCategory.Cn)),
                    _ => throw new InvalidOperationException("A set of no known kind."),
                }
        );
    }

    /// <summary>Every code point that sorted ranges do not have.</summary>
    public static (int Low, int High)[] Except(IReadOnlyList<(int Low, int High)> ranges)
    {
        var rest = new List<(int, int)>(ranges.Count + 1);
        int next = 0;
        for (int i = 0; i < ranges.Count; i++)
        {
            if (ranges[i].Low > next)
                rest.Add((next, ranges[i].Low - 1));
            next = ranges[i].High + 1;
        }
        if (next < CodePoints)
            rest.Add((next, CodePoints - 1));
        return [.. rest];
    }

    private static bool HasScript(ScriptExtensions scripts, long script)
    {
        for (int i = 0; i < scripts.Count; i++)
        {
            if (scripts.GetPaletteIndex(i) == script)
                return true;
        }
        return false;
    }

    private static (int, int)[] Collect(Func<int, bool> isMember)
    {
        var ranges = new List<(int, int)>();
        int start = -1;
        for (int code = 0; code <= CodePoints; code++)
        {
            bool member = code < CodePoints && isMember(code);
            if (member && start < 0)
                start = code;
            else if (!member && start >= 0)
            {
                ranges.Add((start, code - 1));
                start = -1;
            }
        }
        return [.. ranges];
    }

    // Read from the table once in a process: a pattern often names several categories, and each code point is asked for its own.
    private static class CategoryRuns
    {
        internal static readonly (int Start, GeneralCategory Category)[] All = Read();

        private static (int, GeneralCategory)[] Read()
        {
            var runs = new List<(int Start, GeneralCategory Category)>();
            for (int code = 0; code < CodePoints; code++)
            {
                GeneralCategory category = UnicodeProperties.GetGeneralCategory(code);
                if (runs.Count == 0 || runs[^1].Category != category)
                    runs.Add((code, category));
            }
            return [.. runs];
        }
    }

    private static (int, int)[] OfCategories(uint categories)
    {
        (int Start, GeneralCategory Category)[] runs = CategoryRuns.All;
        var ranges = new List<(int Low, int High)>();
        for (int i = 0; i < runs.Length; i++)
        {
            if ((categories >> (int)runs[i].Category & 1) == 0)
                continue;
            int low = runs[i].Start;
            int high = (i + 1 < runs.Length ? runs[i + 1].Start : CodePoints) - 1;
            if (ranges.Count > 0 && ranges[^1].High == low - 1)
                ranges[^1] = (ranges[^1].Low, high);
            else
                ranges.Add((low, high));
        }
        return [.. ranges];
    }

    private static (int, int)[] Unpack(int property)
    {
        ReadOnlySpan<byte> packed = BinaryPropertyData.Ranges[
            BinaryPropertyData.Offsets[property]..BinaryPropertyData.Offsets[property + 1]
        ];
        var ranges = new List<(int, int)>();
        int next = 0;
        while (packed.Length > 0)
        {
            int low = next + Read(ref packed);
            int high = low + Read(ref packed);
            ranges.Add((low, high));
            next = high + 1;
        }
        return [.. ranges];
    }

    private static int Read(ref ReadOnlySpan<byte> packed)
    {
        int number = 0;
        int shift = 0;
        while (true)
        {
            byte next = packed[0];
            packed = packed[1..];
            number |= (next & 0x7F) << shift;
            if (next < 0x80)
                return number;
            shift += 7;
        }
    }

    private static Dictionary<string, int> ReadNames(string names)
    {
        var read = new Dictionary<string, int>(StringComparer.Ordinal);
        string[] entries = names.Split(' ');
        for (int i = 0; i < entries.Length; i++)
        {
            // A script no character has, as Katakana_Or_Hiragana, is no name of ECMA-262's.
            if (entries[i].StartsWith("Hrkt,", StringComparison.Ordinal))
                continue;
            foreach (string name in entries[i].Split(','))
                read[name] = i;
        }
        return read;
    }

    private static Dictionary<string, uint> ReadCategories()
    {
        var read = new Dictionary<string, uint>(StringComparer.Ordinal);
        string[] entries = CategoryNames.Split(' ');
        for (int i = 0; i < entries.Length; i++)
        {
            foreach (string name in entries[i].Split(','))
                read[name] = 1u << i;
        }
        foreach (
            (string letter, string name) in new[]
            {
                ("C", "Other"),
                ("L", "Letter"),
                ("M", "Mark"),
                ("N", "Number"),
                ("P", "Punctuation"),
                ("S", "Symbol"),
                ("Z", "Separator"),
            }
        )
        {
            uint members = 0;
            foreach (GeneralCategory category in Enum.GetValues<GeneralCategory>())
            {
                if (category.ToString()[0] == letter[0])
                    members |= 1u << (int)category;
            }
            read[letter] = read[name] = members;
        }
        read["Combining_Mark"] = read["M"];
        read["punct"] = read["P"];
        read["LC"] = read["Cased_Letter"] = read["Lu"] | read["Ll"] | read["Lt"];
        return read;
    }

    /// <summary>
    /// The one name of .NET's for a general category, or null for a set that is no category or one .NET's classes give
    /// wrongly: <c>C</c>, <c>Cn</c> and <c>Cs</c> hold the halves of surrogate pairs there.
    /// </summary>
    public static string? DotNetCategory(string name)
    {
        int equals = name.IndexOf('=', StringComparison.Ordinal);
        if (equals >= 0 && name[..equals] is not ("General_Category" or "gc"))
            return null;
        if (!s_categories.TryGetValue(name[(equals + 1)..], out uint categories))
            return null;
        if (BitOperations.PopCount(categories) == 1)
        {
            var category = (GeneralCategory)BitOperations.TrailingZeroCount(categories);
            return category is GeneralCategory.Cn or GeneralCategory.Cs ? null : category.ToString();
        }
        foreach (string group in new[] { "L", "M", "N", "P", "S", "Z" })
        {
            if (s_categories[group] == categories)
                return group;
        }
        return null;
    }
}
