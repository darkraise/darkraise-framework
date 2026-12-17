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

    // A fieldset's background and border start at the middle of a legend taller than its block-start border.
    [Fact]
    public void A_fieldset_paints_from_the_middle_of_its_legend()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0;font-size:16px;line-height:20px'><fieldset id=f style='margin:0;border:2px solid;background:yellow'>"
                + "<legend style='padding:0'>L</legend>x</fieldset>"
        );
        Assert.Equal(9, Paint.Single<FillItem>(list, "f").Bounds.Y);
        Assert.Equal(9, Paint.Single<BorderItem>(list, "f").Bounds.Y);
    }
}
