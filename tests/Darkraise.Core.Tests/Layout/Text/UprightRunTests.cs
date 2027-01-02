using Darkraise.Layout.Text;

namespace Darkraise.Tests.Layout.Text;

[Trait("Category", "Webview")]
public sealed class UprightRunTests
{
    // A font without vertical metrics, as Chrome 150 sets it: both halves of the height are rounded, and a
    // character of two units takes one place.
    [Fact]
    public void Upright_characters_are_as_far_apart_as_the_font_is_high()
    {
        FontFileTextMeasurer measurer = WebUnitLayout.Measurer();
        FontHandle font = measurer.ResolveFont(new FontQuery(["WebBox"], 15.3f));
        FontLineMetrics metrics = measurer.GetMetrics(font);
        float advance = MathF.Round(metrics.Ascent) + MathF.Round(metrics.Descent);
        float[] carets = new float[5];

        measurer.MeasureRun(font, "a\U00020000b", TextRunContext.Upright, carets, out FontLineMetrics upright);

        Assert.Equal([0, advance, advance, 2 * advance, 3 * advance], carets);
        Assert.Equal(metrics, upright);
        measurer.MeasureRun(font, "a\U00020000b", carets, out _);
        Assert.NotEqual(3 * advance, carets[4]);
    }
}
