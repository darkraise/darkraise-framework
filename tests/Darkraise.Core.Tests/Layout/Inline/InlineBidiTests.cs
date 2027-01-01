namespace Darkraise.Tests.Layout.Inline;

// The pages with words of both directions against Chrome 150's boxes.
[Trait("Category", "Webview")]
public sealed class InlineBidiTests
{
    [Theory]
    [InlineData("base-direction")]
    [InlineData("mixed-words")]
    [InlineData("numbers")]
    [InlineData("brackets-ends")]
    [InlineData("isolates")]
    [InlineData("nested-inline")]
    [InlineData("breaks-mixed")]
    [InlineData("exact-fit")]
    [InlineData("align")]
    [InlineData("indent")]
    [InlineData("long-word")]
    [InlineData("pre-tabs")]
    [InlineData("atomics")]
    [InlineData("hyphens")]
    [InlineData("spacing")]
    [InlineData("ellipsis")]
    [InlineData("beside-floats")]
    [InlineData("out-of-flow-inline")]
    [InlineData("empty-boxes")]
    [InlineData("floats-mixed")]
    [InlineData("space-edges")]
    [InlineData("content-widths")]
    [InlineData("nested-blocks")]
    [InlineData("lists-text")]
    [InlineData("tables-text")]
    public void Unit_page_matches_Chrome(string page)
    {
        List<string> differences = WebUnitLayout.Compare($"units/bidi/{page}", "light-1280");
        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }
}
