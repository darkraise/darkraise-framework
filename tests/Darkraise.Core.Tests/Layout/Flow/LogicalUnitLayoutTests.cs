namespace Darkraise.Tests.Layout.Flow;

// Logical properties, dir=auto and inherit in both directions, against Chrome 150's boxes. Blocks of fixed places show the
// sides, so the pages say nothing of the order of text.
[Trait("Category", "Webview")]
public sealed class LogicalUnitLayoutTests
{
    [Theory]
    [InlineData("logical-sides")]
    [InlineData("logical-order")]
    [InlineData("dir-auto")]
    [InlineData("inherit-logical")]
    public void Unit_page_matches_Chrome(string page)
    {
        List<string> differences = WebUnitLayout.Compare($"units/logical/{page}", "light-1280");
        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }
}
