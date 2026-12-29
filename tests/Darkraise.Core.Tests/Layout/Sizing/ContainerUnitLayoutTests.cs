namespace Darkraise.Tests.Layout.Sizing;

// Container queries, container units and the containment of containers against Chrome 150's boxes.
[Trait("Category", "Webview")]
public sealed class ContainerUnitLayoutTests
{
    [Theory]
    [InlineData("cards")]
    [InlineData("units")]
    [InlineData("nested")]
    [InlineData("chain")]
    [InlineData("bfc")]
    [InlineData("size")]
    [InlineData("ratio")]
    [InlineData("shrink")]
    [InlineData("flex")]
    [InlineData("grid")]
    [InlineData("own-grid")]
    [InlineData("table")]
    [InlineData("noeligible")]
    [InlineData("positioned")]
    [InlineData("padding")]
    [InlineData("pseudo")]
    [InlineData("logic")]
    [InlineData("em")]
    [InlineData("style")]
    [InlineData("layers")]
    [InlineData("heights")]
    [InlineData("fields")]
    [InlineData("sidebar")]
    [InlineData("grow")]
    [InlineData("counted")]
    [InlineData("aligned")]
    public void Unit_page_matches_Chrome(string page)
    {
        List<string> differences = WebUnitLayout.Compare($"units/container/{page}", "light-1280");
        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }
}
