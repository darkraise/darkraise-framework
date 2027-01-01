using Darkraise.Documents.Rendering;
using Darkraise.Layout.Text;

namespace Darkraise.Tests.Documents.Rendering;

/// <summary>Where the line breaker of pages differs from UAX #14: behind Hebrew letters, as measured in Chrome 150.</summary>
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
}
