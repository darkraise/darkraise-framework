using Darkraise.Imaging.Testing;
using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Unicode;

/// <summary>The samples of the module's README compile, run and are the ones below.</summary>
public sealed class ReadmeUnicodeTests
{
    [Fact]
    public void Line_breaks_sample()
    {
        Readme.AssertShows("Unicode", "## Segmentation", "ReadmeUnicodeTests.cs", "line-breaks");
        // README:line-breaks
        string text = "Hello, world.\nNext line";
        var breaks = new List<string>();
        foreach (LineBreakOpportunity opportunity in LineBreaks.Enumerate(text))
            breaks.Add(opportunity.Mandatory ? $"{opportunity.Index}!" : $"{opportunity.Index}");

        int clusters = 0;
        foreach (TextRange cluster in Graphemes.Enumerate("e\u0301\U0001F1EB\U0001F1F7"))
            clusters++;
        // README:end

        Assert.Equal(["7", "14!", "19", "23!"], breaks);
        Assert.Equal(2, clusters);
    }

    [Fact]
    public void Bidi_sample()
    {
        Readme.AssertShows("Unicode", "## Bidi", "ReadmeUnicodeTests.cs", "bidi");
        // README:bidi
        string text = "The word \u05E9\u05DC\u05D5\u05DD means peace.";
        var runs = new List<string>();
        foreach (TextRange range in BidiParagraph.Split(text))
        {
            BidiParagraph paragraph = BidiParagraph.Create(text.AsSpan(range.Start, range.Length), BidiDirection.Auto);
            foreach (BidiRun run in paragraph.GetVisualRuns(0, paragraph.Length))
                runs.Add($"{run.Start}+{run.Length} at level {run.Level}");
        }
        // README:end

        Assert.Equal(["0+9 at level 0", "9+4 at level 1", "13+13 at level 0"], runs);
    }
}

// The first C# block after a README's heading equals the lines between a test file's marker and "// README:end", each
// without its indentation.
internal static class Readme
{
    private static string Root => Path.GetFullPath(Path.Combine(VerificationAssets.Locate().Root, "..", "..", ".."));

    public static void AssertShows(string module, string heading, string test, string marker)
    {
        string[] readme = File.ReadAllLines(Path.Combine(Root, "src", "Darkraise", "Text", module, "README.md"));
        string folder = module == "Unicode" ? "Unicode" : "Shaping";
        string[] source = File.ReadAllLines(Path.Combine(Root, "tests", "Darkraise.Tests", folder, test));

        Assert.Equal(
            Between(source, 0, $"// README:{marker}", "// README:end"),
            Between(readme, Array.IndexOf(readme, heading), "```csharp", "```")
        );

        static string[] Between(string[] lines, int from, string first, string last)
        {
            Assert.True(from >= 0, "the README has no such heading");
            int start = Array.FindIndex(lines, from, line => line.Trim() == first) + 1;
            Assert.True(start > 0, $"there is no {first}");
            return [.. lines[start..Array.FindIndex(lines, start, line => line.Trim() == last)].Select(line => line.Trim())];
        }
    }
}
