namespace Darkraise.Tests.Layout.Flex;

// Phase 14's unit pages (flex rows, columns, wrapping and baselines) against Chrome 150's boxes.
[Trait("Category", "Webview")]
public sealed class FlexUnitLayoutTests
{
    [Theory]
    [InlineData("flex/row")]
    [InlineData("flex/column")]
    [InlineData("flex/wrap")]
    [InlineData("flex/replaced")]
    public void Unit_page_matches_Chrome(string page)
    {
        List<string> differences = WebUnitLayout.Compare($"units/{page}", "light-1280");
        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }
}
