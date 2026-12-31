namespace Darkraise.Tests.Layout.Grid;

// Phase 15's unit pages (grid tracks, placement and item alignment) against Chrome 150's boxes.
[Trait("Category", "Webview")]
public sealed class GridUnitLayoutTests
{
    [Theory]
    [InlineData("grid/tracks")]
    [InlineData("grid/placement")]
    [InlineData("grid/items")]
    [InlineData("grid/fields")]
    public void Unit_page_matches_Chrome(string page)
    {
        List<string> differences = WebUnitLayout.Compare($"units/{page}", "light-1280");
        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }
}
