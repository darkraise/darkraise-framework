using Darkraise.Scripting.Parsing;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Tests.Scripting.Vm;

// Lines and columns of a source, against a walk over all of its text.
[Trait("Category", "Webview")]
public sealed class ScriptSourceTests
{
    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("a\r\nb\rc\n\n\u2028d\u2029")]
    [InlineData("\r\n")]
    public void A_place_is_the_same_both_ways(string text)
    {
        string many = string.Concat(Enumerable.Repeat(text, 20_000 / (text.Length + 1)));
        foreach (string whole in new[] { text, many, "a" + many, new string('x', 10_000) + text + new string('y', 10_000) })
            Check(whole);
    }

    private static void Check(string text)
    {
        var source = new ScriptSource(text);
        int line = 1;
        int start = 0;
        for (int offset = 0; offset <= text.Length; offset++)
        {
            if (offset > 0 && Lexer.IsLineTerminator(text[offset - 1]))
            {
                bool isPairs = text[offset - 1] == '\r' && offset < text.Length && text[offset] == '\n';
                if (!isPairs)
                {
                    line++;
                    start = offset;
                }
            }
            Assert.Equal((line, offset - start + 1), source.Locate(offset));
            Assert.Equal(offset, source.OffsetOf(line, offset - start + 1));
        }
        Assert.Equal(start, source.OffsetOf(line + 5, 1));
        Assert.Equal(0, source.OffsetOf(0, 1));
    }
}
