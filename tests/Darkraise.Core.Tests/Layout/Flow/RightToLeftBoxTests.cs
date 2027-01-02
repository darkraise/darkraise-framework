using Darkraise.Layout;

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

    // The place a box would have in a line that floats wider than the container leave no room. The container is 40 px wide.
    [Theory]
    [InlineData("left", "", 54)]
    [InlineData("right", "", -10)]
    [InlineData("left", "text-align: center", 54)]
    [InlineData("right", "text-indent: 7px", -17)]
    public void A_line_without_room_begins_where_the_floats_end(string side, string style, float expected)
    {
        LayoutBox root = WebUnitLayout
            .Load(
                $"<body style='margin: 0'><div dir=rtl style='width: 40px; margin-right: 760px; {style}'>"
                    + $"<i style='float: {side}; width: 64px; height: 9px'></i>"
                    + "<b style='position: absolute; display: inline-block; width: 10px; height: 5px'></b></div>"
            )
            .Layout.Root!;

        // The containing block is the viewport, so the box is laid out in its coordinates.
        LayoutBox body = root.Children.Single(box => box.Element?.LocalName == "body");
        LayoutBox placed = body.Children[0].Children.Single(box => box.IsOutOfFlow);
        Assert.Equal(expected, body.X + body.Children[0].X + placed.X, Tolerance);
    }
}
