using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class ScrubFieldBuilderTests
{
    public ScrubFieldBuilderTests() => ThemeManager.Initialize();

    [Fact]
    public void ViewScrubField_ChainsEveryMember()
    {
        var field = View.ScrubField("Exposure")
            .Range(-5, 5)
            .Value(1.5)
            .Step(0.1)
            .Unit("EV")
            .FillFrom(0)
            .Size(ScrubFieldSize.Sm)
            .Width(200)
            .Build();

        Assert.Equal("Exposure", field.Label);
        Assert.Equal(-5d, field.Min);
        Assert.Equal(5d, field.Max);
        Assert.Equal(1.5, field.Value);
        Assert.Equal(0.1, field.Step1);
        Assert.Equal("EV", field.Unit);
        Assert.Equal(0d, field.FillOrigin);
        Assert.Equal(ScrubFieldSize.Sm, field.Size);
        Assert.Equal(200, field.Width);
    }

    [Fact]
    public void Plain_SetsIsPlain_AndDefaultsToTrue()
    {
        Assert.False(View.ScrubField("Size").Build().IsPlain);
        Assert.True(View.ScrubField("Size").Plain().Build().IsPlain);
        Assert.False(View.ScrubField("Size").Plain().Plain(false).Build().IsPlain);
    }
}
