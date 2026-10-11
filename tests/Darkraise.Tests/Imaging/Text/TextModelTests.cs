using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;
using Xunit;

namespace Darkraise.Imaging.Tests.Text;

public sealed class TextModelTests
{
    [Fact]
    public void TextContent_Defaults_RunsInitialized_And_TransformIdentity()
    {
        var tc = new TextContent
        {
            Kind = TextKind.Paragraph,
            Text = "body",
            Style = new TextStyle { FontFamily = "Segoe UI", SizePt = 14 },
        };
        Assert.False(tc.Runs.IsDefault);
        Assert.Empty(tc.Runs);
        Assert.Equal(Matrix3x2D.Identity, tc.Transform);
    }

    [Fact]
    public void StyleRun_Records_HaveValueEquality()
    {
        var overrides = new RunStyleOverrides(
            FontFamily: "Arial",
            Weight: new FontWeight(700),
            Style: FontStyle.Italic,
            SizePt: 18,
            Color: new ColorRgba(1, 2, 3, 255),
            TrackingPerMille: 10,
            BaselineShiftPt: 2
        );
        var a = new StyleRun(0, 4, overrides);
        var b = new StyleRun(0, 4, overrides);
        Assert.Equal(a, b);

        var c = new StyleRun(0, 5, overrides);
        Assert.NotEqual(a, c);
    }
}
