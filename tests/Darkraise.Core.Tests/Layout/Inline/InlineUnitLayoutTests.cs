namespace Darkraise.Tests.Layout.Inline;

// The inline unit pages against Chrome 150's boxes.
[Trait("Category", "Webview")]
public sealed class InlineUnitLayoutTests
{
    [Theory]
    [InlineData("lines")]
    [InlineData("white-space")]
    [InlineData("balance")]
    [InlineData("pretty")]
    [InlineData("first-letter")]
    [InlineData("inline-block")]
    [InlineData("clamp")]
    [InlineData("justify-ideographs")]
    [InlineData("ruby")]
    public void Unit_page_matches_Chrome(string page)
    {
        List<string> differences = WebUnitLayout.Compare($"units/inline/{page}", "light-1280");
        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }
}
