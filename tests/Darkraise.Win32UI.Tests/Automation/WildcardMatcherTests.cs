using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation;

public class WildcardMatcherTests
{
    [Theory]
    [InlineData("Hello World", "Hello World", true)]
    [InlineData("Hello World", "hello world", true)] // case insensitive default
    [InlineData("Hello World", "Hello*", true)]
    [InlineData("Hello World", "*World", true)]
    [InlineData("Hello World", "*llo Wor*", true)]
    [InlineData("Hello World", "H?llo World", true)]
    [InlineData("Hello World", "H*d", true)]
    [InlineData("Hello World", "Goodbye", false)]
    [InlineData("Hello World", "Hello", false)] // must match entire string
    [InlineData("Hello World", "*", true)]
    [InlineData("", "*", true)]
    [InlineData("abc", "???", true)]
    [InlineData("ab", "???", false)]
    [InlineData("abcd", "a*c?", true)]
    public void WildcardMatch_DefaultFlags(string input, string pattern, bool expected)
    {
        Assert.Equal(expected, WildcardMatcher.IsMatch(input, pattern));
    }

    [Fact]
    public void NullPattern_AlwaysMatches()
    {
        Assert.True(WildcardMatcher.IsMatch("anything", null));
    }

    [Fact]
    public void NullInput_NeverMatches()
    {
        Assert.False(WildcardMatcher.IsMatch(null, "pattern"));
    }

    [Fact]
    public void CaseSensitive()
    {
        Assert.False(WildcardMatcher.IsMatch("Hello", "hello", FindWindowOptions.CaseSensitive));
        Assert.True(WildcardMatcher.IsMatch("Hello", "Hello", FindWindowOptions.CaseSensitive));
    }

    [Fact]
    public void ExactMatch()
    {
        Assert.True(WildcardMatcher.IsMatch("Hello", "Hello", FindWindowOptions.Exact));
        Assert.False(WildcardMatcher.IsMatch("Hello World", "Hello*", FindWindowOptions.Exact));
    }

    [Fact]
    public void RegexFlag()
    {
        Assert.True(WildcardMatcher.IsMatch("Hello 123", "Hello \\d+", FindWindowOptions.Regex));
        Assert.False(WildcardMatcher.IsMatch("Hello abc", "Hello \\d+", FindWindowOptions.Regex));
    }

    [Fact]
    public void RegexPrefix()
    {
        Assert.True(WildcardMatcher.IsMatch("Hello 123", "**r Hello \\d+"));
        Assert.False(WildcardMatcher.IsMatch("Hello abc", "**r Hello \\d+"));
    }

    [Theory]
    [InlineData("Notepad", "*notepad*", true)]
    [InlineData("Untitled - Notepad", "*Notepad", true)]
    [InlineData("Chrome - Google", "*Chrome*", true)]
    [InlineData("Visual Studio Code", "Visual*Code", true)]
    public void RealWorldWindowNames(string input, string pattern, bool expected)
    {
        Assert.Equal(expected, WildcardMatcher.IsMatch(input, pattern));
    }
}
