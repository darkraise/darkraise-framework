using Darkraise.Text.Unicode;
using Darkraise.Text.Unicode.Data;

namespace Darkraise.AotTests.Modules;

internal static class UnicodeChecks
{
    internal static void Register(List<Check> checks)
    {
        checks.Add(
            new(
                "Text/Unicode",
                "characters give their scripts, classes, decompositions, bidi runs, clusters, line breaks and script runs",
                Properties
            )
        );
        checks.Add(new("Text/Unicode/Data", "every table gives the generator's values at the sampled code points", Tables));
    }

    private static void Properties(CheckContext context)
    {
        context.Require(UnicodeProperties.GetScript(0x0627) == UnicodeScript.Arabic, "U+0627 is not Arabic");
        context.Require(UnicodeProperties.GetScript(0x0378) == UnicodeScript.Unknown, "U+0378 is not Unknown");
        context.Require(UnicodeProperties.GetScriptExtensions(0x0640).Contains(UnicodeScript.Syriac), "U+0640 lacks Syriac");
        context.Require(UnicodeProperties.GetBidiClass(0x05D0) == BidiClass.R, "U+05D0 is not R");
        context.Require(UnicodeProperties.TryGetMirror(0x0028, out int mirror) && mirror == 0x0029, "U+0028 does not mirror");
        context.Require(UnicodeProperties.GetLineBreakClass(0x4E00) == LineBreakClass.ID, "U+4E00 is not ID");
        context.Require(UnicodeProperties.GetGraphemeClusterBreak(0x1F1E6) == GraphemeClusterBreak.RegionalIndicator, "U+1F1E6");
        context.Require(UnicodeProperties.GetGeneralCategory(0x00E9) == GeneralCategory.Ll, "U+00E9 is not Ll");
        bool decomposed = UnicodeProperties.TryDecompose(0x00E9, out int first, out int second);
        context.Require(decomposed && (first, second) == (0x0065, 0x0301), $"U+00E9 decomposes to {first:X4} {second:X4}");
        bool composed = UnicodeProperties.TryCompose(0x1100, 0x1161, out int syllable);
        context.Require(composed && syllable == 0xAC00, $"U+1100 U+1161 compose to {syllable:X4}");

        // "ab sp Alef Bet sp 12": the letters' level 1, the space before the digits R (N1), the digits 2 (I1); L2
        // shows the digits left of the Hebrew.
        BidiParagraph paragraph = BidiParagraph.Create("ab \u05D0\u05D1 12", BidiDirection.Auto);
        BidiRun[] runs = paragraph.GetVisualRuns(0, paragraph.Length);
        bool ordered =
            runs is [{ Start: 0, Length: 3, Level: 0 }, { Start: 6, Length: 2, Level: 2 }, { Start: 3, Length: 3, Level: 1 }];
        context.Require(paragraph.ParagraphLevel == 0 && ordered, $"bidi runs {string.Join(", ", runs)}");

        // "e + U+0301, a flag, a space": three clusters; the space gives the only optional break; "gamma (γ) is"
        // keeps its parentheses in the Latin text.
        int clusters = 0;
        foreach (TextRange _ in Graphemes.Enumerate("e\u0301\U0001F1EB\U0001F1F7 "))
            clusters++;
        context.Require(clusters == 3, $"{clusters} grapheme clusters");
        var breaks = new List<LineBreakOpportunity>();
        foreach (LineBreakOpportunity opportunity in LineBreaks.Enumerate("ab cd\n"))
            breaks.Add(opportunity);
        context.Require(
            breaks is [{ Index: 3, Mandatory: false }, { Index: 6, Mandatory: true }],
            $"line breaks {string.Join(", ", breaks)}"
        );
        var scripts = new List<ScriptRun>();
        foreach (ScriptRun run in ScriptRuns.Enumerate("gamma (\u03B3) is"))
            scripts.Add(run);
        bool latinBrackets =
            scripts
            is [
                { Start: 0, Length: 7, Script: UnicodeScript.Latin },
                { Length: 1, Script: UnicodeScript.Greek },
                { Start: 8, Script: UnicodeScript.Latin },
            ];
        context.Require(latinBrackets, $"script runs {string.Join(", ", scripts)}");
    }

    private static void Tables(CheckContext context)
    {
        ReadOnlySpan<int> points = UnicodeSamples.CodePoints;
        int differences = 0;
        for (int i = 0; i < points.Length; i++)
        {
            int c = points[i];
            differences += Differs(UnicodeSamples.GeneralCategory[i], GeneralCategoryTable.Get(c));
            differences += Differs(UnicodeSamples.CombiningClass[i], CombiningClassTable.Get(c));
            differences += Differs(UnicodeSamples.Bidi[i], BidiTable.Get(c));
            differences += Differs(UnicodeSamples.LineBreak[i], LineBreakTable.Get(c));
            differences += Differs(UnicodeSamples.VerticalOrientation[i], VerticalOrientationTable.Get(c));
            differences += Differs(UnicodeSamples.Grapheme[i], GraphemeTable.Get(c));
            differences += Differs(UnicodeSamples.Script[i], ScriptTable.Get(c));
            differences += Differs(UnicodeSamples.ScriptExtension[i], ScriptExtensionTable.Get(c));
            differences += Differs(UnicodeSamples.UseCategory[i], UseCategoryTable.Get(c));
            differences += Differs(UnicodeSamples.IndicCategory[i], IndicCategoryTable.Get(c));
            differences += Differs(UnicodeSamples.ArabicJoining[i], ArabicJoiningTable.Get(c));
        }
        context.Require(differences == 0, $"{differences} sampled values differ from the generator's");
        context.Require(points.Length > 300, $"only {points.Length} code points are sampled");
    }

    private static int Differs(byte expected, byte actual) => expected == actual ? 0 : 1;
}
