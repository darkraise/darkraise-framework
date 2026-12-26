using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Unicode;

/// <summary>
/// Every code point's properties, read back through <see cref="UnicodeProperties"/>, equal what the committed Unicode
/// 16.0 files say, read here by name; HarfBuzz's derived USE and Indic categories, checked against HarfBuzz 11.4.5's
/// generated tables over every code point when the generator was written, are pinned at a few code points.
/// </summary>
public sealed class UnicodePropertyTests
{
    private static readonly Lazy<string[]?[]> Data = new(UcdFiles.UnicodeData);

    [Fact]
    public void General_category_and_combining_class_follow_UnicodeData()
    {
        var faults = new Faults();
        for (int c = 0; c < UcdFiles.CodePoints; c++)
        {
            string[]? row = Data.Value[c];
            faults.Check(c, row?[2] ?? "Cn", UnicodeProperties.GetGeneralCategory(c).ToString());
            faults.Check(
                c,
                row?[3] ?? "0",
                UnicodeProperties.GetCombiningClass(c).ToString(System.Globalization.CultureInfo.InvariantCulture)
            );
        }
        faults.Assert();
    }

    [Fact]
    public void Bidi_properties_follow_their_files()
    {
        string[] classes = UcdFiles.Enumerated("extracted/DerivedBidiClass.txt", UcdFiles.Aliases("bc"));
        var brackets = UcdFiles
            .Lines("BidiBrackets.txt")
            .ToDictionary(fields => UcdFiles.Hex(fields[0]), fields => (Pair: UcdFiles.Hex(fields[1]), Type: fields[2]));
        var mirrors = UcdFiles.Lines("BidiMirroring.txt").ToDictionary(f => UcdFiles.Hex(f[0]), f => UcdFiles.Hex(f[1]));
        Assert.Equal(128, brackets.Count);
        Assert.Equal(428, mirrors.Count);

        var faults = new Faults();
        for (int c = 0; c < UcdFiles.CodePoints; c++)
        {
            faults.Check(c, classes[c], UnicodeProperties.GetBidiClass(c).ToString());
            string type = brackets.TryGetValue(c, out var bracket) ? (bracket.Type == "o" ? "Open" : "Close") : "None";
            faults.Check(c, type, UnicodeProperties.GetBracketType(c).ToString());
            faults.Check(c, Data.Value[c]?[9] == "Y", UnicodeProperties.IsBidiMirrored(c));
            bool paired = UnicodeProperties.TryGetPairedBracket(c, out int pair);
            faults.Check(c, brackets.ContainsKey(c) ? bracket.Pair : -1, paired ? pair : -1);
            bool mirrored = UnicodeProperties.TryGetMirror(c, out int mirror);
            faults.Check(c, mirrors.TryGetValue(c, out int expected) ? expected : -1, mirrored ? mirror : -1);
        }
        faults.Assert();
    }

    [Fact]
    public void Line_break_properties_follow_their_files()
    {
        string[] classes = UcdFiles.Enumerated("LineBreak.txt", UcdFiles.Aliases("lb"));
        string[] widths = UcdFiles.Enumerated("EastAsianWidth.txt", UcdFiles.Aliases("ea"));
        bool[] pictographic = UcdFiles.Binary("emoji/emoji-data.txt", "Extended_Pictographic");

        var faults = new Faults();
        for (int c = 0; c < UcdFiles.CodePoints; c++)
        {
            faults.Check(c, classes[c], UnicodeProperties.GetLineBreakClass(c).ToString());
            faults.Check(c, widths[c] is "F" or "W" or "H", UnicodeProperties.IsEastAsianWide(c));
            faults.Check(c, pictographic[c] && Data.Value[c] is null, UnicodeProperties.IsUnassignedPictographic(c));
        }
        faults.Assert();
    }

    [Fact]
    public void Grapheme_properties_follow_their_files()
    {
        string[] breaks = UcdFiles.Enumerated("auxiliary/GraphemeBreakProperty.txt", null);
        string[] conjuncts = UcdFiles.Enumerated("DerivedCoreProperties.txt", null, "InCB");
        bool[] pictographic = UcdFiles.Binary("emoji/emoji-data.txt", "Extended_Pictographic");

        var faults = new Faults();
        for (int c = 0; c < UcdFiles.CodePoints; c++)
        {
            faults.Check(
                c,
                breaks[c].Replace("_", "", StringComparison.Ordinal),
                UnicodeProperties.GetGraphemeClusterBreak(c).ToString()
            );
            faults.Check(c, conjuncts[c], UnicodeProperties.GetIndicConjunctBreak(c).ToString());
            faults.Check(c, pictographic[c], UnicodeProperties.IsExtendedPictographic(c));
        }
        faults.Assert();
    }

    [Fact]
    public void Scripts_and_their_extensions_follow_their_files()
    {
        Dictionary<string, string> aliases = UcdFiles.Aliases("sc");
        string[] scripts = UcdFiles.Enumerated("Scripts.txt", aliases);
        var extensions = new string[]?[UcdFiles.CodePoints];
        foreach (string[] fields in UcdFiles.Lines("ScriptExtensions.txt"))
        {
            (int start, int end) = UcdFiles.Range(fields[0]);
            for (int c = start; c <= end; c++)
                extensions[c] = [.. fields[1].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(name => aliases[name])];
        }

        var faults = new Faults();
        for (int c = 0; c < UcdFiles.CodePoints; c++)
        {
            faults.Check(c, Tag(scripts[c]), UnicodeProperties.GetScript(c));
            ScriptExtensions actual = UnicodeProperties.GetScriptExtensions(c);
            string expected = string.Join(' ', (extensions[c] ?? [scripts[c]]).Select(Tag));
            faults.Check(c, expected, string.Join(' ', Enumerable.Range(0, actual.Count).Select(i => actual[i])));
        }
        faults.Assert();
        Assert.True(UnicodeProperties.GetScriptExtensions(0x0640).Contains(UnicodeScript.Syriac));
        Assert.False(UnicodeProperties.GetScriptExtensions(0x0041).Contains(UnicodeScript.Greek));
    }

    [Fact]
    public void Each_script_is_named_and_tagged_as_the_aliases_say()
    {
        string[][] lines = [.. UcdFiles.Lines("PropertyValueAliases.txt").Where(fields => fields[0] == "sc")];
        Assert.Equal(lines.Length + 1, Enum.GetValues<UnicodeScript>().Length);
        foreach (string[] fields in lines)
        {
            UnicodeScript script = Tag(fields[1]);
            Assert.Equal(fields[2].Replace("_", "", StringComparison.Ordinal), script.ToString());
        }
        Assert.Equal(0x5A7A7A7A, (int)UnicodeScript.Unknown);
        Assert.Equal(UnicodeScript.Unknown, UnicodeProperties.GetScript(0x0378));
        Assert.Equal(UnicodeScript.Unknown, UnicodeProperties.GetScript(0x110000));
    }

    [Fact]
    public void Decompositions_are_UnicodeData_s_canonical_mappings_one_step_deep()
    {
        var faults = new Faults();
        for (int c = 0; c < UcdFiles.CodePoints; c++)
        {
            if (c is >= 0xAC00 and <= 0xD7A3)
                continue;
            string mapping = Data.Value[c]?[5] ?? "";
            string expected =
                mapping.Length == 0 || mapping.StartsWith('<')
                    ? "none"
                    : string.Join(' ', mapping.Split(' ').Select(UcdFiles.Hex).Append(0).Take(2));
            bool held = UnicodeProperties.TryDecompose(c, out int first, out int second);
            faults.Check(c, expected, held ? $"{first} {second}" : "none");
        }
        faults.Assert();
    }

    [Fact]
    public void Hangul_syllables_decompose_and_compose_back()
    {
        Assert.True(UnicodeProperties.TryDecompose(0xAC00, out int lead, out int vowel));
        Assert.Equal((0x1100, 0x1161), (lead, vowel));
        Assert.True(UnicodeProperties.TryDecompose(0xAC01, out int syllable, out int trail));
        Assert.Equal((0xAC00, 0x11A8), (syllable, trail));
        Assert.True(UnicodeProperties.TryDecompose(0xD7A3, out syllable, out trail));
        Assert.Equal((0xD788, 0x11C2), (syllable, trail));
        for (int c = 0xAC00; c <= 0xD7A3; c++)
        {
            Assert.True(UnicodeProperties.TryDecompose(c, out int a, out int b));
            Assert.True(UnicodeProperties.TryCompose(a, b, out int composed));
            Assert.Equal(c, composed);
        }
        Assert.False(UnicodeProperties.TryCompose(0xAC00, 0x11A7, out _));
        Assert.False(UnicodeProperties.TryCompose(0xAC01, 0x11A8, out _));
    }

    [Fact]
    public void Compositions_leave_out_full_composition_exclusions()
    {
        var excluded = new HashSet<int>();
        foreach (string[] fields in UcdFiles.Lines("CompositionExclusions.txt"))
        {
            (int start, int end) = UcdFiles.Range(fields[0]);
            for (int c = start; c <= end; c++)
                excluded.Add(c);
        }

        var faults = new Faults();
        int composable = 0;
        for (int c = 0; c < UcdFiles.CodePoints; c++)
        {
            string[]? row = Data.Value[c];
            if (row is null || row[5].Length == 0 || row[5].StartsWith('<') || c is >= 0xAC00 and <= 0xD7A3)
                continue;
            int[] parts = [.. row[5].Split(' ').Select(UcdFiles.Hex)];
            if (parts.Length != 2)
                continue;
            bool starter = row[3] == "0" && Data.Value[parts[0]]?[3] is null or "0";
            bool expected = starter && !excluded.Contains(c);
            composable += expected ? 1 : 0;
            bool held = UnicodeProperties.TryCompose(parts[0], parts[1], out int composed);
            faults.Check(c, expected ? c : -1, held ? composed : -1);
        }
        faults.Assert();
        Assert.Equal(961, composable);
        Assert.False(UnicodeProperties.TryCompose(0x0041, 0x0041, out _));
    }

    [Theory]
    [InlineData(0x0041, 0, 3584)]
    [InlineData(0x0915, 1, 1025)]
    [InlineData(0x093F, 22, 519)]
    [InlineData(0x0941, 34, 2311)]
    [InlineData(0x0902, 37, 3336)]
    [InlineData(0x094D, 12, 2052)]
    [InlineData(0x200C, 14, 3589)]
    [InlineData(0x25CC, 1, 1035)]
    [InlineData(0x1A60, 48, 3584)]
    [InlineData(0x0DCA, 53, 3584)]
    [InlineData(0x11301, 37, 3336)]
    public void HarfBuzz_categories_are_pinned(int codePoint, int use, int indic)
    {
        Assert.Equal(use, UnicodeProperties.GetUseCategory(codePoint));
        Assert.Equal(indic, UnicodeProperties.GetIndicCategories(codePoint));
    }

    [Fact]
    public void Vowel_constraints_are_listed_per_script()
    {
        ReadOnlySpan<int> devanagari = UnicodeProperties.GetVowelConstraints(UnicodeScript.Devanagari);
        Assert.Equal([2, 0x0905, 0x093A], devanagari[..3].ToArray());
        Assert.True(UnicodeProperties.GetVowelConstraints(UnicodeScript.Latin).IsEmpty);
    }

    private static UnicodeScript Tag(string code) =>
        (UnicodeScript)((code[0] << 24) | (code[1] << 16) | (code[2] << 8) | code[3]);

    private sealed class Faults
    {
        private readonly List<string> lines = [];
        private int count;

        internal void Check<T>(int codePoint, T expected, T actual)
        {
            if (EqualityComparer<T>.Default.Equals(expected, actual))
                return;
            if (++count <= 20)
                lines.Add($"U+{codePoint:X4}: expected {expected}, got {actual}");
        }

        internal void Assert() => Xunit.Assert.True(count == 0, $"{count} differences:\n" + string.Join('\n', lines));
    }
}
