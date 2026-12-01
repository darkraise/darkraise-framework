using System.Text;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class LogTextTests
{
    [Theory]
    [InlineData("a\\b", @"a\\b")]
    [InlineData("a\rb", @"a\rb")]
    [InlineData("a\nb", @"a\nb")]
    [InlineData("a\tb", @"a\tb")]
    [InlineData("\u0001", @"\u0001")]
    [InlineData("\u007f", @"\u007F")]
    [InlineData("\u0085", @"\u0085")]
    [InlineData("\u2028", @"\u2028")]
    [InlineData("\u2029", @"\u2029")]
    [InlineData("\u202A", @"\u202A")]
    [InlineData("\u202E", @"\u202E")]
    [InlineData("\u2066", @"\u2066")]
    [InlineData("\u2069", @"\u2069")]
    [InlineData("\u061C", @"\u061C")]
    [InlineData("\u200B", @"\u200B")]
    [InlineData("\u200D", @"\u200D")]
    [InlineData("\u200E", @"\u200E")]
    [InlineData("\u200F", @"\u200F")]
    [InlineData("\u2060", @"\u2060")]
    [InlineData("\uFEFF", @"\uFEFF")]
    [InlineData("it's", "it's")]
    [InlineData("café 中", "café 中")]
    public void Escapes_line_breaks_controls_and_bidi_marks(string value, string expected)
    {
        var line = new StringBuilder("> ");

        LogText.Append(line, value, 100);

        Assert.Equal("> " + expected, line.ToString());
    }

    [Fact]
    public void Caps_without_splitting_a_surrogate_pair()
    {
        var line = new StringBuilder();
        LogText.Append(line, new string('x', 10_000), 256);
        Assert.Equal(new string('x', 256) + "…(+9744 chars)", line.ToString());

        line.Clear();
        LogText.Append(line, new string('x', 255) + "😀", 256);
        Assert.Equal(new string('x', 255) + "…(+2 chars)", line.ToString());

        line.Clear();
        LogText.Append(line, new string('x', 254) + "😀", 256);
        Assert.Equal(new string('x', 254) + "😀", line.ToString());

        line.Clear();
        LogText.Append(line, "a\nbcd", 2);
        Assert.Equal(@"a\n…(+3 chars)", line.ToString());
    }

    [Fact]
    public void Quoted_values_double_their_quotes()
    {
        var line = new StringBuilder();
        LogText.AppendQuoted(line, "it's\n", 100);
        Assert.Equal(@"'it''s\n'", line.ToString());

        line.Clear();
        LogText.Append(line, "SELECT 'it''s'", 100);
        Assert.Equal("SELECT 'it''s'", line.ToString());

        line.Clear();
        LogText.AppendQuoted(line, "abc'def", 4);
        Assert.Equal("'abc'''…(+3 chars)", line.ToString());
    }
}
