using Darkraise.Documents.Rendering;
using Darkraise.Layout.Text;

namespace Darkraise.Tests.Documents.Rendering;

/// <summary>
/// Where the line breaker of pages differs from UAX #14: behind Hebrew letters and in front of small kana, as measured in Chrome 150.
/// </summary>
public sealed class UnicodeLineBreakerTests
{
    [Theory]
    [InlineData("\u05D0\u05D1\u00ADab", true)]
    [InlineData("\u05D0\u05D1\u00AD12", true)]
    [InlineData("\u05D0\u05D1\u00AD\u05D2", true)]
    [InlineData("\u05D0\u05D1\u00AD\u0633", true)]
    [InlineData("\u05D0\u05B8\u00ADab", true)]
    [InlineData("\u05D0\u05D1\u00AD)", false)]
    [InlineData("\u05D0\u05D1\tab", true)]
    [InlineData("\u05D0\u05D1-ab", true)]
    [InlineData("\u05D0\u05D1-12", false)]
    [InlineData("\u05D0\u05D1-\u05D2", true)]
    [InlineData("\u05D0\u05D1\u2010ab", false)]
    [InlineData("\u05D0\u05D1\u2010\u05D2", true)]
    public void A_hyphen_behind_a_Hebrew_letter_ends_a_line_as_in_Chrome(string text, bool breaks)
    {
        var found = new LineBreakKind[text.Length];

        UnicodeLineBreaker.Instance.FindBreaks(text, found);

        Assert.Equal(breaks ? LineBreakKind.Allowed : LineBreakKind.None, found[2]);
    }

    [Theory]
    [InlineData("\u05D0-(ab)", 1, true)]
    [InlineData("\u05D0-\"ab", 1, true)]
    [InlineData("\u05D0-/ab", 1, false)]
    [InlineData("\u05D0-$ab", 1, false)]
    [InlineData("\u05D0- ab", 1, false)]
    [InlineData("\u05D0-\u00E9", 1, false)]
    [InlineData("\u05D0\t(ab", 1, true)]
    [InlineData("\u05D0\t)ab", 1, true)]
    [InlineData("\u05D0\t\u00A0ab", 1, true)]
    [InlineData("\u05D0\t ab", 1, false)]
    [InlineData("\u05D0\u200E\t13", 2, true)]
    [InlineData("-\u05D0\u05D1", 0, false)]
    [InlineData("ab -\u05D0\u05D1", 3, false)]
    [InlineData("ab\t-\u05D0\u05D1", 3, false)]
    [InlineData("ab\u00A0-\u05D0\u05D1", 3, false)]
    [InlineData("\uFFFC-\u05D0\u05D1", 1, false)]
    [InlineData("ab -\u200F\u05D0", 4, false)]
    [InlineData("ab \u2010\u05D0", 3, false)]
    [InlineData("ab-\u05D0\u05D1", 2, true)]
    [InlineData("\u05D0-", 1, false)]
    [InlineData("\u05D0\u05D1", 0, false)]
    public void Lines_end_beside_Hebrew_as_in_Chrome(string text, int behind, bool breaks)
    {
        var found = new LineBreakKind[text.Length];

        UnicodeLineBreaker.Instance.FindBreaks(text, found);

        Assert.Equal(breaks ? LineBreakKind.Allowed : LineBreakKind.None, found[behind]);
    }

    // UAX #14 itself has the strict rule, by which none of them starts a line.
    [Theory]
    [InlineData("\u6F22\u3063", true)]
    [InlineData("\u6F22\u30FC", true)]
    [InlineData("\u6F22\u30E7", true)]
    [InlineData("\u6F22\u3005", false)]
    [InlineData("\u6F22\u3002", false)]
    [InlineData("\u300C\u3063", false)]
    public void Small_kana_start_a_line_as_in_Chrome(string text, bool breaks)
    {
        var found = new LineBreakKind[text.Length];

        UnicodeLineBreaker.Instance.FindBreaks(text, found);

        Assert.Equal(breaks ? LineBreakKind.Allowed : LineBreakKind.None, found[0]);
    }
}
