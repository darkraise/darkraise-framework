namespace Darkraise.Tests.Text;

using Darkraise.Text.Matching;

public class FuzzyMatcherTests
{
    [Fact]
    public void EmptyQueryMatchesWithZeroScoreAndNoSpans()
    {
        var match = FuzzyMatcher.Match("", "Save");

        Assert.NotNull(match);
        Assert.Equal(0, match.Score);
        Assert.Empty(match.Spans);
    }

    [Fact]
    public void UnmatchedCharacterReturnsNull()
    {
        Assert.Null(FuzzyMatcher.Match("xyz", "Save"));
        Assert.Null(FuzzyMatcher.Match("saves", "Save"));
    }

    [Fact]
    public void OutOfOrderCharactersReturnNull_AndCaseDoesNotBreakASubsequence()
    {
        Assert.Null(FuzzyMatcher.Match("evas", "Save"));
        Assert.NotNull(FuzzyMatcher.Match("SV", "save"));
    }

    [Fact]
    public void ExactBeatsPrefixBeatsBoundaryBeatsMidWord()
    {
        int exact = FuzzyMatcher.Match("save", "Save")!.Score;
        int prefix = FuzzyMatcher.Match("save", "Save As")!.Score;
        int boundary = FuzzyMatcher.Match("save", "Quick Save")!.Score;
        int midWord = FuzzyMatcher.Match("save", "Unsaved")!.Score;

        Assert.True(exact > prefix, $"{exact} > {prefix}");
        Assert.True(prefix > boundary, $"{prefix} > {boundary}");
        Assert.True(boundary > midWord, $"{boundary} > {midWord}");
    }

    [Fact]
    public void CamelCaseHumpsAreBoundaries()
    {
        // "gtd" also fits "getToDo" as g, t, D (0, 2, 5); only the hump bonus moves it onto T and D. In
        // "goToDefinition" 0, 2, 4 is the only alignment, so that candidate could not tell the two apart.
        var match = FuzzyMatcher.Match("gtd", "getToDo");

        Assert.NotNull(match);
        Assert.Equal([new MatchSpan(0, 1), new MatchSpan(3, 1), new MatchSpan(5, 1)], match.Spans);
    }

    [Fact]
    public void BestAlignmentBeatsTheGreedyOne()
    {
        var match = FuzzyMatcher.Match("ab", "axxxxxxxxx ab");

        Assert.NotNull(match);
        Assert.Equal([new MatchSpan(11, 2)], match.Spans);
    }

    [Fact]
    public void ConsecutiveCharactersMergeIntoOneSpan()
    {
        var match = FuzzyMatcher.Match("save", "Quick Save");

        Assert.NotNull(match);
        Assert.Equal([new MatchSpan(6, 4)], match.Spans);
    }

    [Fact]
    public void MatchingIgnoresCase()
    {
        Assert.NotNull(FuzzyMatcher.Match("SAVE", "save"));
    }

    [Fact]
    public void ASurrogatePairMatchesAsItsTwoUnits()
    {
        var match = FuzzyMatcher.Match("😀", "a😀b");

        Assert.NotNull(match);
        Assert.Equal([new MatchSpan(1, 2)], match.Spans);
        Assert.Null(FuzzyMatcher.Match("😀", "a😁b"));
    }

    [Fact]
    public void SameInputsGiveTheSameResult()
    {
        var first = FuzzyMatcher.Match("ofl", "Open folder listing")!;
        var second = FuzzyMatcher.Match("ofl", "Open folder listing")!;

        Assert.Equal(first.Score, second.Score);
        Assert.Equal(first.Spans, second.Spans);
    }

    [Fact]
    public void NullArgumentsThrow()
    {
        Assert.Throws<ArgumentNullException>(() => FuzzyMatcher.Match(null!, "a"));
        Assert.Throws<ArgumentNullException>(() => FuzzyMatcher.Match("a", null!));
    }
}
