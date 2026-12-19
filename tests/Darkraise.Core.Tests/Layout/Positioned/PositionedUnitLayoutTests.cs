namespace Darkraise.Tests.Layout.Positioned;

// Phase 11's unit pages (positioning, replaced elements and fields, lists) against Chrome 150's boxes.
[Trait("Category", "Webview")]
public sealed class PositionedUnitLayoutTests
{
    [Theory]
    [InlineData("positioned/positioned")]
    [InlineData("positioned/keywords")]
    [InlineData("positioned/containing")]
    [InlineData("replaced/images")]
    [InlineData("replaced/fields")]
    [InlineData("lists/lists")]
    public void Unit_page_matches_Chrome(string page)
    {
        List<string> differences = WebUnitLayout.Compare($"units/{page}", "light-1280");
        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }
}
