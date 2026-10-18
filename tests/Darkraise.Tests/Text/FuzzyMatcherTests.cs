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
        var match = FuzzyMatcher.Match("gtd", "goToDefinition");

        Assert.NotNull(match);
        Assert.Equal([new MatchSpan(0, 1), new MatchSpan(2, 1), new MatchSpan(4, 1)], match.Spans);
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
