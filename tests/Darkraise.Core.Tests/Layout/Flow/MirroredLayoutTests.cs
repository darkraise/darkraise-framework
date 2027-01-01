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

    [Fact]
    public void Collapsed_borders_are_mirrored() =>
        AssertMirrored(
            """
            <style>table { border-collapse: collapse; border: solid; border-width: 2px 20px 4px 6px } p { width: 30px; height: 9px }</style>
            <table style="width: 301px"><tr><td style="border-left: 8px solid; border-right: 2px solid"><p></p></td>
              <td style="border: 10px solid; border-right-style: hidden"><p></p></td><td rowspan="2"><p></p></td></tr>
              <tr style="border-left: 24px solid"><td colspan="2" style="border-right: 14px dashed"><p></p></td></tr></table>
            """
        );

    private static void AssertMirrored(string html, string? directory = null)
    {
        List<string> differences = MirroredPage.Differences(html, directory: directory);

        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }
}
