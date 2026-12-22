namespace Darkraise.Tests.Layout.Block;

// The block unit pages against Chrome 150's boxes.
[Trait("Category", "Webview")]
public sealed class BlockUnitLayoutTests
{
    [Theory]
    [InlineData("widths")]
    [InlineData("margins")]
    [InlineData("heights")]
    [InlineData("anonymous")]
    [InlineData("inline-margins")]
    public void Unit_page_matches_Chrome(string page)
    {
        List<string> differences = WebUnitLayout.Compare($"units/block/{page}", "light-1280");
        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }
}
