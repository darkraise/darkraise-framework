namespace Darkraise.Tests.Layout.Flow;

/// <summary>
/// Pages from right to left against Chrome 150's boxes, to the unit of its layout: halves of odd widths are rounded at the start,
/// which is the right side there.
/// </summary>
[Trait("Category", "Webview")]
public sealed class RightToLeftBoxTests
{
    // Chrome's numbers have two decimals, and a layout unit is 1/64 px.
    private const float Tolerance = 0.012f;

    [Theory]
    [InlineData("block-justify", "light-1280")]
    [InlineData("block-margins", "light-1280")]
    [InlineData("fields", "light-1280")]
    [InlineData("fieldset-legend", "light-1280")]
    [InlineData("flex-column", "light-1280")]
    [InlineData("flex-justify-sides", "light-1280")]
    [InlineData("flex-row", "light-1280")]
    [InlineData("floats-logical", "light-1280")]
    [InlineData("grid-areas", "light-1280")]
    [InlineData("grid-self", "light-1280")]
    [InlineData("grid-tracks", "light-1280")]
    [InlineData("lists-inside", "light-1280")]
    [InlineData("lists-outside", "light-1280")]
    [InlineData("positioned-insets", "light-1280")]
    [InlineData("positioned-static", "light-1280")]
    [InlineData("sticky", "light-1280")]
    [InlineData("sticky", "scrolled")]
    [InlineData("table-collapsed", "light-1280")]
    [InlineData("table-separate", "light-1280")]
    [InlineData("table-spans", "light-1280")]
    public void Page_matches_Chrome(string page, string variant)
    {
        List<string> differences = WebUnitLayout.Compare($"units/bidi/{page}", variant, Tolerance);

        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }
}
