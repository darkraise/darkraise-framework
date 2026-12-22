using System.Globalization;
using System.Text;
using Darkraise.Imaging.Testing;
using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Unicode;

/// <summary>
/// Every line of BidiTest.txt and BidiCharacterTest.txt 16.0.0 (conformance/unicode) gives its levels after rule L1
/// and its visual order after rule L2, the paragraph taken as one line. Rows are groups of 1,000 lines; a failing row
/// names its first 20 failing lines.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class BidiConformanceTests
{
    private const int RowSize = 1000;
    private const int MaxReported = 20;
    private const string BidiTestFile = "cases/BidiTest.txt";
    private const string CharacterTestFile = "cases/BidiCharacterTest.txt";

    // The data lines of the pinned files (source.json's SHA-256).
    private const int BidiTestLines = 490_846;
    private const int CharacterTestLines = 91_707;

    private static readonly Lazy<List<ClassCase>> ClassCases = new(LoadClassCases);
    private static readonly Lazy<List<CharacterCase>> CharacterCases = new(LoadCharacterCases);

    public static IEnumerable<TheoryDataRow<int>> BidiTestRows() => Rows(BidiTestLines);

    public static IEnumerable<TheoryDataRow<int>> CharacterTestRows() => Rows(CharacterTestLines);

    [Fact]
    public void The_rows_cover_every_line_of_both_files()
    {
        Require(BidiTestFile);
        Require(CharacterTestFile);
        Assert.Equal(BidiTestLines, ClassCases.Value.Count);
        Assert.Equal(CharacterTestLines, CharacterCases.Value.Count);
    }

    [Theory]
    [MemberData(nameof(BidiTestRows))]
    public void BidiTest_lines_give_their_levels_and_order(int row)
    {
        Require(BidiTestFile);
        var failures = new List<string>();
        foreach (ClassCase line in Slice(ClassCases.Value, row))
        {
            foreach (
                (int bit, BidiDirection direction) in (ReadOnlySpan<(int, BidiDirection)>)
                    [(1, BidiDirection.Auto), (2, BidiDirection.LeftToRight), (4, BidiDirection.RightToLeft)]
            )
            {
                if ((line.Directions & bit) == 0)
                    continue;
                BidiParagraph paragraph = BidiParagraph.FromClasses(line.Classes, direction);
                if (Compare(paragraph, line.Levels, line.Order) is { } fault)
                    failures.Add($"line {line.Number} ({line.Text}), {direction}: {fault}");
            }
        }
        Report(failures);
    }

    [Theory]
    [MemberData(nameof(CharacterTestRows))]
    public void BidiCharacterTest_lines_give_their_levels_and_order(int row)
    {
        Require(CharacterTestFile);
        var failures = new List<string>();
        foreach (CharacterCase line in Slice(CharacterCases.Value, row))
        {
            BidiParagraph paragraph = BidiParagraph.Create(line.Text, line.Direction);
            string? fault =
                paragraph.ParagraphLevel != line.ParagraphLevel
                    ? $"paragraph level {paragraph.ParagraphLevel}, expected {line.ParagraphLevel}"
                    : Compare(paragraph, line.Levels, line.Order);
            if (fault is not null)
                failures.Add($"line {line.Number}, {line.Direction}: {fault}");
        }
        Report(failures);
    }

    // The levels after L1 and the visual order of the whole paragraph as one line; null when both are as expected.
    // An expected level of -1 is the file's x: the character is left out of the comparison and of the order.
    internal static string? Compare(BidiParagraph paragraph, IReadOnlyList<int> expectedLevels, IReadOnlyList<int> expectedOrder)
    {
        (int[] levels, List<int> order) = Display(paragraph, 0, paragraph.Length);
        var actualLevels = new List<int>();
        for (int i = 0; i < levels.Length; i++)
            actualLevels.Add(expectedLevels[i] < 0 ? -1 : levels[i]);
        order.RemoveAll(index => expectedLevels[index] < 0);
        if (!actualLevels.SequenceEqual(expectedLevels))
            return $"levels {Format(actualLevels)}, expected {Format(expectedLevels)}";
        if (!order.SequenceEqual(expectedOrder))
            return $"order {string.Join(' ', order)}, expected {string.Join(' ', expectedOrder)}";
        return null;
    }

    // Each code unit's level on the line [start, start + length), and the units' indices in display order.
    internal static (int[] Levels, List<int> Order) Display(BidiParagraph paragraph, int start, int length)
    {
        var levels = new int[length];
        var order = new List<int>(length);
        foreach (BidiRun run in paragraph.GetVisualRuns(start, length))
        {
            for (int i = 0; i < run.Length; i++)
            {
                int index = run.IsRightToLeft ? run.Start + run.Length - 1 - i : run.Start + i;
                levels[index - start] = run.Level;
                order.Add(index);
            }
        }
        return (levels, order);
    }

    private static string Format(IEnumerable<int> levels) =>
        string.Join(' ', levels.Select(level => level < 0 ? "x" : level.ToString(CultureInfo.InvariantCulture)));

    private static IEnumerable<TheoryDataRow<int>> Rows(int lines) =>
        Enumerable.Range(0, (lines + RowSize - 1) / RowSize).Select(row => new TheoryDataRow<int>(row));

    private static IEnumerable<T> Slice<T>(IReadOnlyList<T> cases, int row) => cases.Skip(row * RowSize).Take(RowSize);

    private static void Report(List<string> failures)
    {
        if (failures.Count > 0)
            Assert.Fail(
                $"{failures.Count} failing lines; the first {Math.Min(failures.Count, MaxReported)}:\n"
                    + string.Join('\n', failures.Take(MaxReported))
            );
    }

    private static void Require(string file)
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

    private static string PathOf(string file) => MetadataCorpus.ConformancePath(Path.Combine("unicode", file));

    private static List<ClassCase> LoadClassCases()
    {
        var cases = new List<ClassCase>();
        int[] levels = [];
        int[] order = [];
        int number = 0;
        foreach (string raw in File.ReadLines(PathOf(BidiTestFile)))
        {
            number++;
            string line = raw.Split('#', 2)[0].Trim();
            if (line.Length == 0)
                continue;
            if (line.StartsWith("@Levels:", StringComparison.Ordinal))
                levels = [.. Numbers(line["@Levels:".Length..])];
            else if (line.StartsWith("@Reorder:", StringComparison.Ordinal))
                order = [.. Numbers(line["@Reorder:".Length..])];
            else if (line[0] != '@')
            {
                string[] fields = line.Split(';');
                string text = fields[0].Trim();
                BidiClass[] classes =
                [
                    .. text.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(Enum.Parse<BidiClass>),
                ];
                int directions = int.Parse(fields[1].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                cases.Add(new ClassCase(number, text, classes, directions, levels, order));
            }
        }
        return cases;
    }

    private static List<CharacterCase> LoadCharacterCases()
    {
        var cases = new List<CharacterCase>();
        int number = 0;
        foreach (string raw in File.ReadLines(PathOf(CharacterTestFile)))
        {
            number++;
            string line = raw.Split('#', 2)[0].Trim();
            if (line.Length == 0)
                continue;
            string[] fields = line.Split(';');
            var text = new StringBuilder();
            foreach (string hex in fields[0].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                int codePoint = int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                // The file holds nothing above U+FFFF, so its indices are code-unit indices.
                Assert.True(codePoint <= 0xFFFF, $"line {number}: U+{codePoint:X} is outside the BMP");
                text.Append((char)codePoint);
            }
            BidiDirection direction = fields[1].Trim() switch
            {
                "0" => BidiDirection.LeftToRight,
                "1" => BidiDirection.RightToLeft,
                _ => BidiDirection.Auto,
            };
            cases.Add(
                new CharacterCase(
                    number,
                    text.ToString(),
                    direction,
                    int.Parse(fields[2].Trim(), CultureInfo.InvariantCulture),
                    [.. Numbers(fields[3])],
                    [.. Numbers(fields[4])]
                )
            );
        }
        return cases;
    }

    private static IEnumerable<int> Numbers(string text) =>
        text.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(token => token == "x" ? -1 : int.Parse(token, CultureInfo.InvariantCulture));

    private sealed record ClassCase(int Number, string Text, BidiClass[] Classes, int Directions, int[] Levels, int[] Order);

    private sealed record CharacterCase(
        int Number,
        string Text,
        BidiDirection Direction,
        int ParagraphLevel,
        int[] Levels,
        int[] Order
    );
}
