using Darkraise.IO;

namespace Darkraise.Tests.Layout.Flow;

/// <summary>A page from right to left is the mirror image of the same page from left to right.</summary>
[Trait("Category", "Webview")]
public sealed class MirroredLayoutTests
{
    [Theory]
    [InlineData("block/anonymous")]
    [InlineData("block/heights")]
    [InlineData("block/inline-margins")]
    [InlineData("block/margins")]
    [InlineData("block/widths")]
    [InlineData("flex/column")]
    [InlineData("flex/replaced")]
    [InlineData("flex/row")]
    [InlineData("flex/wrap")]
    [InlineData("grid/fields")]
    [InlineData("grid/items")]
    [InlineData("grid/placement")]
    [InlineData("grid/tracks")]
    [InlineData("lists/lists")]
    [InlineData("positioned/containing")]
    [InlineData("positioned/keywords")]
    [InlineData("positioned/positioned")]
    [InlineData("scroll/containers")]
    [InlineData("scroll/sticky")]
    [InlineData("sizing/percent-heights")]
    [InlineData("table/columns")]
    [InlineData("table/fixed")]
    public void A_measured_page_is_mirrored(string page)
    {
        string file = RepositoryFiles.Path($"tests/assets/verification/webview/units/{page}.html");

        AssertMirrored(File.ReadAllText(file), Path.GetDirectoryName(file));
    }

    private static void AssertMirrored(string html, string? directory = null)
    {
        List<string> differences = MirroredPage.Differences(html, directory: directory);

        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }
}
