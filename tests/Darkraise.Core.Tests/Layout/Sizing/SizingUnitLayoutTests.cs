namespace Darkraise.Tests.Layout.Sizing;

// Sizing keywords, percentage heights and compressible widths, which block, flex and grid layout share, against Chrome
// 150's boxes.
[Trait("Category", "Webview")]
public sealed class SizingUnitLayoutTests
{
    [Theory]
    [InlineData("sizing/keywords")]
    [InlineData("sizing/percent-heights")]
    [InlineData("sizing/fluid")]
    public void Unit_page_matches_Chrome(string page)
    {
        List<string> differences = WebUnitLayout.Compare($"units/{page}", "light-1280");
        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }
}
