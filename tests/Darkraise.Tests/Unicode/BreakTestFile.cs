using System.Globalization;
using System.Text;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Tests.Unicode;

// Reads GraphemeBreakTest.txt and LineBreakTest.txt (conformance/unicode): each data line is code points in hex
// separated by ÷ (a break) or × (none), starting with the rule at the start of the text and ending with the one at its
// end. Rows are groups of 1,000 lines; a failing row names its first 20 failing lines.
internal static class BreakTestFile
{
    internal const int RowSize = 1000;
    private const int MaxReported = 20;

    internal static IEnumerable<TheoryDataRow<int>> Rows(int lines) =>
        Enumerable.Range(0, (lines + RowSize - 1) / RowSize).Select(row => new TheoryDataRow<int>(row));

    internal static IEnumerable<BreakCase> Slice(IReadOnlyList<BreakCase> cases, int row) =>
        cases.Skip(row * RowSize).Take(RowSize);

    internal static void Require(string file)
    {
        switch (MetadataCorpus.SourceAvailability($"unicode/{file}"))
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }
    }

    internal static void Report(List<string> failures)
    {
        if (failures.Count > 0)
            Assert.Fail(
                $"{failures.Count} failing lines; the first {Math.Min(failures.Count, MaxReported)}:\n"
                    + string.Join('\n', failures.Take(MaxReported))
            );
    }

    internal static List<BreakCase> Load(string file)
    {
        var cases = new List<BreakCase>();
        int number = 0;
        foreach (string raw in File.ReadLines(MetadataCorpus.ConformancePath(Path.Combine("unicode", file))))
        {
            number++;
            string line = raw.Split('#', 2)[0].Trim();
            if (line.Length == 0)
                continue;
            var text = new StringBuilder();
            var breaks = new List<int>();
            foreach (string token in line.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (token == "÷")
                    breaks.Add(text.Length);
                else if (token != "×")
                    text.Append(char.ConvertFromUtf32(int.Parse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture)));
            }
            cases.Add(new BreakCase(number, line, text.ToString(), [.. breaks.Where(index => index > 0)]));
        }
        return cases;
    }
}

// One line: its text and the code-unit indices of its breaks after the start of the text, its end included.
internal sealed record BreakCase(int Number, string Line, string Text, int[] Breaks);
