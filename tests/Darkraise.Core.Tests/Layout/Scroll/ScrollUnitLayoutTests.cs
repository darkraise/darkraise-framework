namespace Darkraise.Tests.Layout.Scroll;

// Phase 12's unit pages (scroll containers and sticky positioning) against Chrome 150's boxes, scroll steps replayed.
[Trait("Category", "Webview")]
public sealed class ScrollUnitLayoutTests
{
    [Theory]
    [InlineData("containers", "light-1280")]
    [InlineData("containers", "scrolled")]
    [InlineData("sticky", "light-1280")]
    [InlineData("sticky", "scrolled-300")]
    [InlineData("sticky", "scrolled-end")]
    public void Unit_page_matches_Chrome(string page, string variant)
    {
        List<string> differences = WebUnitLayout.Compare($"units/scroll/{page}", variant);
        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }
}
