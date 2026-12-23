using Darkraise.Layout.Painting;

namespace Darkraise.Tests.Layout.Painting;

[Trait("Category", "Webview")]
public sealed class ControlFrameTests
{
    // As Chrome 150 paints them: under a shadow a drop-down list has the border and background of the browser's sheet, whose
    // corners are square, while a button and a colour field keep the browser's own frame.
    [Theory]
    [InlineData("<select id=c style='box-shadow:0 0 0 3px red'><option>a</select>", "light", 239, 118, 0)]
    [InlineData("<select id=c style='box-shadow:inset 0 0 0 0 red'><option>a</select>", "light", 239, 118, 0)]
    [InlineData("<select id=c style='box-shadow:0 0 0 3px red'><option>a</select>", "dark", 107, 133, 0)]
    [InlineData("<button id=c style='box-shadow:0 0 0 3px red'></button>", "light", 239, 118, 2.5f)]
    [InlineData("<input id=c type=color style='box-shadow:0 0 0 3px red'>", "light", 239, 118, 2.5f)]
    public void A_shadow_ends_the_frame_of_a_drop_down_list_and_not_of_a_button(
        string control,
        string scheme,
        int fill,
        int line,
        float radius
    )
    {
        (_, DisplayList list) = Paint.Load($"<style>:root {{ color-scheme: {scheme} }}</style>{control}");

        FillItem inside = Paint.Single<FillItem>(list, "c");
        BorderItem frame = Paint.Single<BorderItem>(list, "c");
        Assert.Equal(fill / 255f, inside.Color.R, 0.003f);
        Assert.Equal(line / 255f, frame.Top.Color.R, 0.003f);
        Assert.Equal(new CornerRadius(radius, radius), frame.Radii.TopLeft);
        Assert.Equal(frame.Radii, inside.Radii);
    }
}
