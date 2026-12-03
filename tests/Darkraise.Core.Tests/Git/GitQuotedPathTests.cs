using System.Text;
using Darkraise.Git.Diff;

namespace Darkraise.Tests.Git;

public sealed class GitQuotedPathTests
{
    [Theory]
    [InlineData("\"a\\tb\"", "a\tb", 6)]
    [InlineData("\"quo\\\"te\" rest", "quo\"te", 9)]
    [InlineData("\"back\\\\slash\"", "back\\slash", 13)]
    [InlineData("\"t\\303\\240i\"", "tài", 12)]
    public void Quoted_paths_are_c_unquoted(string quoted, string expected, int consumed)
    {
        Assert.True(GitQuotedPath.TryUnquote(Encoding.UTF8.GetBytes(quoted), out var value, out var used));
        Assert.Equal(expected, value);
        Assert.Equal(consumed, used);
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("\"unterminated")]
    [InlineData("\"bad \\q escape\"")]
    [InlineData("\"short \\30\"")]
    public void Malformed_quoted_paths_are_rejected(string quoted)
    {
        Assert.False(GitQuotedPath.TryUnquote(Encoding.UTF8.GetBytes(quoted), out _, out _));
    }

    [Fact]
    public void Read_unquotes_a_quoted_path_and_passes_a_plain_one_through()
    {
        Assert.Equal("a\tb", GitQuotedPath.Read("\"a\\tb\""u8));
        Assert.Equal("tài liệu/ghi chú.md", GitQuotedPath.Read(Encoding.UTF8.GetBytes("tài liệu/ghi chú.md")));
    }

    [Theory]
    [InlineData("\"unterminated")]
    [InlineData("\"bad \\q escape\"")]
    [InlineData("\"short \\30\"")]
    public void Read_returns_a_malformed_quoted_path_as_it_is(string text)
    {
        Assert.Equal(text, GitQuotedPath.Read(Encoding.UTF8.GetBytes(text)));
    }
}
