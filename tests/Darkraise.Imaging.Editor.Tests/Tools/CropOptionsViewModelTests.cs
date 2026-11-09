using System.IO;
using Darkraise.Imaging.Editor.Tools;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class CropOptionsViewModelTests
{
    [Theory]
    [InlineData(AspectPreset.Square, 1.0)]
    [InlineData(AspectPreset.FourFive, 0.8)] // 4:5 is width/height
    [InlineData(AspectPreset.SixteenNine, 16.0 / 9.0)]
    public void KnownPresets_YieldTheirRatio(AspectPreset preset, double expected)
    {
        var vm = new CropOptionsViewModel { Preset = preset };
        Assert.Equal(expected, vm.RatioFor(preset)!.Value, precision: 6);
    }

    [Fact]
    public void FreePreset_HasNoRatio() =>
        Assert.Null(new CropOptionsViewModel { Preset = AspectPreset.Free }.RatioFor(AspectPreset.Free));

    [Fact]
    public void OriginalPreset_HasNoRatio()
    {
        // The view-model has no idea which document is open, so it cannot know the document's own
        // aspect ratio. RatioFor(Original) returns null on purpose; the crop tool controller resolves
        // Original against the active document instead. Do not "fix" this to guess a ratio here.
        var vm = new CropOptionsViewModel { Preset = AspectPreset.Original };
        Assert.Null(vm.RatioFor(AspectPreset.Original));
    }

    [Fact]
    public void CustomPreset_UsesTheCustomFields()
    {
        var vm = new CropOptionsViewModel
        {
            Preset = AspectPreset.Custom,
            CustomWidth = 3,
            CustomHeight = 2,
        };
        Assert.Equal(1.5, vm.RatioFor(AspectPreset.Custom)!.Value, precision: 6);
    }

    [Fact]
    public void CustomPresetWithAZeroSide_HasNoRatio()
    {
        var vm = new CropOptionsViewModel
        {
            Preset = AspectPreset.Custom,
            CustomWidth = 3,
            CustomHeight = 0,
        };
        Assert.Null(vm.RatioFor(AspectPreset.Custom));
    }

    [Fact]
    public void DeleteCroppedPixels_DefaultsToFalse() => Assert.False(new CropOptionsViewModel().DeleteCroppedPixels);

    [Fact]
    public void StraightenMode_DefaultsToFalse() => Assert.False(new CropOptionsViewModel().StraightenMode);

    [Fact]
    public void Portrait_LoadsFromTheSavedOptions()
    {
        var vm = new CropOptionsViewModel();

        vm.Load(new ToolOptionsSettings { Crop = new CropOptions(AspectPreset.ThreeTwo, Portrait: true) });

        Assert.Equal(AspectPreset.ThreeTwo, vm.Preset);
        Assert.True(vm.Portrait);
    }
}
