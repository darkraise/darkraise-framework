using Darkraise.Data.Sql;
using Xunit;

namespace Darkraise.Tests.Data.Sql;

public sealed class RawSqlTextTests
{
    [Theory]
    [InlineData("a {0} b {1} {0}", 2, "T(a )|H0|T( b )|H1|T( )|H0")]
    [InlineData("x {{y}} $1 '--{{'", 0, "T(x {y} $1 '--{')")]
    [InlineData("{0}{1}", 2, "H0|H1")]
    [InlineData("", 0, "")]
    [InlineData("{1}{0}{2}{3}{4}{5}{6}{7}{8}{9}{10}", 11, "H1|H0|H2|H3|H4|H5|H6|H7|H8|H9|H10")]
    public void Parses_holes_and_braces(string format, int argumentCount, string expected)
    {
        RawSqlText text = RawSqlText.Parse(format, argumentCount);

        Assert.Equal(expected, Render(text.Segments));
    }

    [Theory]
    [InlineData("{0,5}", 1, "The SQL text has a hole with an alignment or format at position 0; write {0} only.")]
    [InlineData("x {0:N}", 1, "The SQL text has a hole with an alignment or format at position 2; write {0} only.")]
    [InlineData("a {2}", 1, "The SQL text refers to argument 2 at position 2, but 1 were given.")]
    [InlineData("{0} }", 1, "The SQL text has an unmatched '}' at position 4; write }} for a literal brace.")]
    [InlineData("{ 0", 1, "The SQL text has an unmatched '{' at position 0; write {{ for a literal brace.")]
    [InlineData("ab {0", 1, "The SQL text has an unmatched '{' at position 3; write {{ for a literal brace.")]
    [InlineData(
        "{0}",
        2,
        "Argument 1 is used by no hole of the SQL text; remove it. A string[] passed alone is spread over the holes by C#: pass (object)tags to send it as one array."
    )]
    public void Refusals(string format, int argumentCount, string message)
    {
        ArgumentException error = Assert.Throws<ArgumentException>(() => RawSqlText.Parse(format, argumentCount));

        Assert.Equal(message, error.Message);
    }

    private static string Render(IReadOnlyList<RawSegment> segments) =>
        string.Join(
            "|",
            segments.Select(segment =>
                segment switch
                {
                    RawText text => "T(" + text.Text + ")",
                    RawHole hole => "H" + hole.Index,
                    _ => throw new InvalidOperationException(),
                }
            )
        );
}
