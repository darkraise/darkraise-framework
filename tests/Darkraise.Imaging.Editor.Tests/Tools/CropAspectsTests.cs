using Darkraise.Imaging.Editor.Tools;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class CropAspectsTests
{
    [Fact]
    public void BothCropsOfferTheSameList()
    {
        Assert.Equal(["Original", "Free", "1:1", "4:5", "3:2", "16:9", "Custom"], CropAspects.Order.Select(CropAspects.Label));
    }

    [Theory]
    [InlineData(AspectPreset.Square, 1.0)]
    [InlineData(AspectPreset.FourFive, 0.8)]
    [InlineData(AspectPreset.ThreeTwo, 1.5)]
    [InlineData(AspectPreset.SixteenNine, 16.0 / 9.0)]
    public void ARatioReadsAsItsLabel_WidthOverHeight(AspectPreset preset, double ratio) =>
        Assert.Equal(ratio, CropAspects.FixedRatio(preset)!.Value, 9);

    [Fact]
    public void Swap_InvertsTheEditorCropsRatio()
    {
        var options = new CropOptionsViewModel { Preset = AspectPreset.ThreeTwo };
        options.Portrait = true;
        Assert.Equal(2.0 / 3.0, options.RatioFor(options.Preset)!.Value, 9);
    }
}
