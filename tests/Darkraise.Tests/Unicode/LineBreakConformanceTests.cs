using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Unicode;

/// <summary>
/// Every line of LineBreakTest.txt 16.0.0 (conformance/unicode) gives its break opportunities under UAX #14's default
/// rules, and the cases the file leaves out (mandatory breaks, code-unit offsets of surrogates, SA text, empty text,
/// cancellation) give theirs.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class LineBreakConformanceTests
{
    private const string File = "cases/LineBreakTest.txt";

    // The data lines of the pinned file (source.json's SHA-256).
    private const int Lines = 16_672;

    private static readonly Lazy<List<BreakCase>> Cases = new(() => BreakTestFile.Load(File));

    public static IEnumerable<TheoryDataRow<int>> Rows() => BreakTestFile.Rows(Lines);

    [Fact]
    public void The_rows_cover_every_line_of_the_file()
    {
        BreakTestFile.Require(File);
        Assert.Equal(Lines, Cases.Value.Count);
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void Lines_give_their_break_opportunities(int row)
    {
        BreakTestFile.Require(File);
        var failures = new List<string>();
        foreach (BreakCase line in BreakTestFile.Slice(Cases.Value, row))
        {
            int[] actual = [.. Opportunities(line.Text).Select(opportunity => opportunity.Index)];
            if (!actual.SequenceEqual(line.Breaks))
                failures.Add(
                    $"line {line.Number} ({line.Line}): breaks {string.Join(' ', actual)}, expected {string.Join(' ', line.Breaks)}"
                );
        }
        BreakTestFile.Report(failures);
    }

    [Fact]
    public void Hard_line_breaks_and_the_end_are_mandatory()
    {
        // CR LF (LB5), LF, U+2028 (BK, LB4), U+0085 (NL, LB5), and the end of the text (LB3); the space gives an
        // optional break (LB18).
        Assert.Equal(
            [new(3, true), new(5, true), new(7, true), new(9, true), new(11, false), new(12, true)],
            Opportunities("a\r\nb\nc\u2028d\u0085e f")
        );
    }

    [Fact]
    public void Offsets_count_code_units()
    {
        // U+1E900 (Adlam, AL) is two code units; a lone surrogate is AL (LB1), so it joins the letters around it (LB28).
        Assert.Equal([new(2, false), new(6, false), new(10, true)], Opportunities("a \U0001E900b \uD800c\uDC00d"));
    }

    [Fact]
    public void Text_of_class_SA_has_no_opportunity_inside_a_word()
    {
        // Thai letters are SA, resolved to AL, and their marks to CM (LB1): no dictionary breaking (owner decision 4).
        Assert.Equal(
            [new(8, false), new(13, true)],
            Opportunities("\u0E20\u0E32\u0E29\u0E32\u0E44\u0E17\u0E22 \u0E14\u0E35\u0E21\u0E32\u0E01")
        );
    }

    [Fact]
    public void Empty_text_has_no_opportunity() => Assert.Empty(Opportunities(""));

    [Fact]
    public void A_cancelled_token_stops_the_enumeration()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() => LineBreaks.Enumerate("a b", source.Token));

        using var later = new CancellationTokenSource();
        string text = string.Concat(Enumerable.Repeat("a ", 5_000));
        Assert.Throws<OperationCanceledException>(() =>
        {
            int count = 0;
            foreach (LineBreakOpportunity _ in LineBreaks.Enumerate(text, later.Token))
            {
                if (++count == 1)
                    later.Cancel();
            }
            Assert.Fail($"{count} opportunities were enumerated after the cancellation");
        });
    }

    private static List<LineBreakOpportunity> Opportunities(string text)
    {
        var opportunities = new List<LineBreakOpportunity>();
        foreach (LineBreakOpportunity opportunity in LineBreaks.Enumerate(text))
            opportunities.Add(opportunity);
        return opportunities;
    }
}
