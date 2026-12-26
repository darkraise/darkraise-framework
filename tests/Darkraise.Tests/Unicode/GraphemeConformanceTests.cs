using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Unicode;

/// <summary>
/// Every line of GraphemeBreakTest.txt 16.0.0 (conformance/unicode) gives its extended grapheme cluster boundaries,
/// and the cases the file leaves out (code-unit offsets of surrogates, empty text, cancellation) give theirs.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class GraphemeConformanceTests
{
    private const string File = "cases/GraphemeBreakTest.txt";

    // The data lines of the pinned file (source.json's SHA-256).
    private const int Lines = 1_093;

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
    public void Lines_give_their_cluster_boundaries(int row)
    {
        BreakTestFile.Require(File);
        var failures = new List<string>();
        foreach (BreakCase line in BreakTestFile.Slice(Cases.Value, row))
        {
            int[] actual = Ends(line.Text);
            if (!actual.SequenceEqual(line.Breaks))
                failures.Add(
                    $"line {line.Number} ({line.Line}): ends {string.Join(' ', actual)}, expected {string.Join(' ', line.Breaks)}"
                );
        }
        BreakTestFile.Report(failures);
    }

    [Fact]
    public void Surrogate_pairs_stay_whole_and_lone_surrogates_stand_alone()
    {
        // U+1F1EB U+1F1F7 (a flag) and U+1F468 U+200D U+1F469 (an emoji ZWJ sequence) are one cluster each, of four
        // and five code units; each lone surrogate is a control (GB4, GB5), a cluster of one unit.
        Assert.Equal([4, 9, 10, 11, 12], Ends("\U0001F1EB\U0001F1F7\U0001F468\u200D\U0001F469\uD800a\uDC00"));
    }

    [Fact]
    public void Clusters_join_marks_conjuncts_and_hangul()
    {
        // e + U+0301 (GB9); क ् ष, a conjunct (GB9c); the jamo L V T (GB6, GB7); then a space.
        Assert.Equal([2, 5, 8, 9], Ends("e\u0301\u0915\u094D\u0937\u1100\u1161\u11A8 "));
    }

    [Fact]
    public void Empty_text_has_no_cluster() => Assert.Empty(Ends(""));

    [Fact]
    public void A_cancelled_token_stops_the_enumeration()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() => Graphemes.Enumerate("abc", source.Token));

        using var later = new CancellationTokenSource();
        string text = new('a', 10_000);
        Assert.Throws<OperationCanceledException>(() =>
        {
            int count = 0;
            foreach (TextRange _ in Graphemes.Enumerate(text, later.Token))
            {
                if (++count == 1)
                    later.Cancel();
            }
            Assert.Fail($"{count} clusters were enumerated after the cancellation");
        });
    }

    private static int[] Ends(string text)
    {
        var ends = new List<int>();
        int expectedStart = 0;
        foreach (TextRange cluster in Graphemes.Enumerate(text))
        {
            Assert.Equal(expectedStart, cluster.Start);
            Assert.True(cluster.Length > 0);
            ends.Add(cluster.End);
            expectedStart = cluster.End;
        }
        return [.. ends];
    }
}
