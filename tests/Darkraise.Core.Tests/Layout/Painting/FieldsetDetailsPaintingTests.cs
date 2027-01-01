using Darkraise.Layout.Painting;

namespace Darkraise.Tests.Layout.Painting;

[Trait("Category", "Webview")]
public sealed class FieldsetDetailsPaintingTests
{
    // A closed details element's content has boxes but paints nothing and is not hit, positioned content included.
    [Fact]
    public void A_closed_details_element_paints_only_its_summary()
    {
        (_, DisplayList list) = Paint.Load(
            """
            <body style='margin:0'><details id=d style='background:gray'><summary id=s style='background:blue'>S</summary>
            <p id=p style='background:red;height:40px'>x</p><div id=abs style='position:absolute;top:0;background:red'>a</div>
            </details>
            """
        );
        string?[] fills = [.. list.Items.OfType<FillItem>().Select(Paint.Id)];
        Assert.Equal([null, "d", "s"], fills);
        Assert.DoesNotContain(list.Items.OfType<TextRunItem>(), run => run.Text is "x" or "a");
        Assert.NotEqual("p", list.HitTest(10, 60)?.Id);
    }

    [Fact]
    public void Hidden_content_is_not_painted_and_not_hit()
    {
        (_, DisplayList list) = Paint.Load(
            """
            <body style='margin:0'><div id=d style='content-visibility:hidden;height:60px;background:gray'>y
            <p id=p style='background:red;height:40px'>x</p><div id=abs style='position:absolute;top:0;background:red'>a</div>
            </div>
            """
        );
        string?[] fills = [.. list.Items.OfType<FillItem>().Select(Paint.Id)];
        Assert.Equal([null, "d"], fills);
        Assert.Empty(list.Items.OfType<TextRunItem>());
        Assert.Equal("d", list.HitTest(10, 40)?.Id);
    }

    // Chrome's disclosure triangle: a 0.66 em box standing on the baseline, 0.4 em before the text, or 8 px before the
    // item's content when the marker is outside.
    [Theory]
    [InlineData("disclosure-closed", "inside", MarkerShape.DisclosureClosed, 80, 80 + 26.390625f + 16)]
    [InlineData("disclosure-open", "inside", MarkerShape.DisclosureOpen, 80, 80 + 26.390625f + 16)]
    [InlineData("disclosure-closed", "outside", MarkerShape.DisclosureClosed, 80 - 26.390625f - 8, 80)]
    public void A_disclosure_triangle_is_as_large_and_as_far_from_the_text_as_chromes(
        string type,
        string position,
        MarkerShape shape,
        float markerX,
        float textX
    )
    {
        (_, DisplayList list) = Paint.Load(
            $"<body style='margin:0;font-size:40px'><ul style='margin:0;padding-left:80px'><li style='list-style:{type} {position}'>H</li></ul>"
        );
        MarkerItem marker = Assert.Single(list.Items.OfType<MarkerItem>());
        TextRunItem text = Assert.Single(list.Items.OfType<TextRunItem>());
        Assert.Equal(shape, marker.Shape);
        Assert.Equal(markerX, marker.Bounds.X);
        Assert.Equal(26.390625f, marker.Bounds.Width);
        Assert.Equal(26.390625f, marker.Bounds.Height);
        Assert.Equal(text.Baseline, marker.Bounds.Bottom, 0.02f);
        Assert.Equal(textX, text.X);
    }

    // A fieldset's background and border start at the middle of a legend taller than its block-start border.
    [Fact]
    public void A_fieldset_paints_from_the_middle_of_its_legend()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0;font-size:16px;line-height:20px'><fieldset id=f style='margin:0;border:2px solid;background:yellow'>"
                + "<legend style='padding:0'>L</legend>x</fieldset>"
        );
        Assert.Equal(9, Paint.Single<FillItem>(list, "f").Bounds.Y);
        Assert.All(list.Items.OfType<BorderItem>(), border => Assert.Equal(9, border.Bounds.Y));
    }

    // The legend covers the border's top edge from 12 to 52 and down to 20: the border is drawn left, right and below.
    [Fact]
    public void A_fieldsets_border_is_not_drawn_behind_its_legend()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0;font-size:16px;line-height:20px'><fieldset id=f style='margin:0;border:2px solid;padding:10px;width:300px'>"
                + "<legend style='padding:0;width:40px'>L</legend>x</fieldset>"
        );
        DisplayRect[] parts =
        [
            .. Enumerable
                .Range(0, list.Items.Count)
                .Where(i => list.Items[i] is BorderItem)
                .Select(i => Assert.IsType<PushClipItem>(list.Items[i - 1]).Bounds),
        ];
        Assert.Equal([new DisplayRect(0, 9, 12, 53), new DisplayRect(52, 9, 272, 53), new DisplayRect(12, 20, 40, 42)], parts);
        Assert.True(list.Items.OfType<BorderItem>().All(border => border.Bounds == new DisplayRect(0, 9, 324, 53)));
        Paint.AssertBalanced(list);
    }
}
