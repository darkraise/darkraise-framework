using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Develop;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class DevelopPanelCropSectionTests
{
    private static (
        Panel Host,
        DevelopPanelViewModel Model,
        FakeDevelopPort Port,
        IDisposable View
    ) Attach()
    {
        var host = new Panel();
        var port = new FakeDevelopPort();
        var model = new DevelopPanelViewModel(port);
        var presets = new DevelopPresetsViewModel(
            new DevelopPresetStore(
                Path.Combine(Path.GetTempPath(), "df-develop-crop-" + Path.GetRandomFileName())
            ),
            model,
            DevelopPresetSourceKind.Any,
            _ => { }
        );
        var view = DevelopPanelView.Attach(host, model, presets, _ => false, (_, _) => { });
        return (host, model, port, view);
    }

    [Fact]
    public void CropIsTheFirstSection_AndEffectsFollowsDetail()
    {
        var (host, _, _, view) = Attach();
        using var attached = view;
        var captions = DevelopPanelView.SectionCaptionsForTest(host);
        Assert.Equal("Crop", captions[0]);
        Assert.Equal(captions.IndexOf("Detail") + 1, captions.IndexOf("Effects"));
    }

    [Fact]
    public void TheAngleSlider_DrivesTheCrop()
    {
        var (host, model, port, view) = Attach();
        using var attached = view;
        DevelopPanelView.SliderInSectionForTest(host, "Crop", "Angle").Value = 3.5;
        Assert.Equal(3.5, port.CropPosts[^1].Crop.AngleDegrees, 9);
        Assert.True(model.CropMode);
    }

    [Fact]
    public void TheCropModeBox_TogglesCropMode()
    {
        var (host, model, _, view) = Attach();
        using var attached = view;
        var box = DevelopPanelView.CheckBoxForTest(host, "Crop Mode");
        box.IsChecked = true;
        Assert.True(model.CropMode);
        box.IsChecked = false;
        Assert.False(model.CropMode);
    }

    [Fact]
    public void TheVignetteAmount_IsTheEffectsSectionsSlider()
    {
        var (host, _, port, view) = Attach();
        using var attached = view;
        DevelopPanelView.SliderInSectionForTest(host, "Effects", "Vignette Amount").Value = -40;
        Assert.Equal(-40, port.Current.Effects.Vignette.Amount);
    }

    [Fact]
    public void Effects_CanBeCapturedInAPreset()
    {
        Assert.Contains(
            DevelopPanelView.CaptureOptionsForTest(false),
            o => o.Label == "Effects" && o.Group == DevelopPresetGroups.Effects
        );
    }
}
