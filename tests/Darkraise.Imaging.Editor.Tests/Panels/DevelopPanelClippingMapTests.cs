using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

/// <summary>Spec §7.4: Alt held on Exposure, Whites or Blacks shows the clipping map for that press only.</summary>
public sealed class DevelopPanelClippingMapTests
{
    private static readonly string[] MapSliders = ["Exposure", "Whites", "Blacks"];

    private static DevelopPresetsViewModel NoPresets(DevelopPanelViewModel model) =>
        new(
            new DevelopPresetStore(Path.Combine(Path.GetTempPath(), "df-develop-clipping-" + Path.GetRandomFileName())),
            model,
            DevelopPresetSourceKind.Any,
            _ => { }
        );

    private static (Panel Host, IDisposable Attachment, List<bool> Map) Attach(bool altHeld)
    {
        var host = new Panel();
        var model = new DevelopPanelViewModel(new FakeDevelopPort());
        var map = new List<bool>();
        var attachment = DevelopPanelView.Attach(
            host,
            model,
            NoPresets(model),
            _ => false,
            (_, _) => { },
            altHeld ? () => KeyModifiers.Alt : () => KeyModifiers.None,
            map.Add
        );
        return (host, attachment, map);
    }

    [Theory]
    [InlineData("Exposure")]
    [InlineData("Whites")]
    [InlineData("Blacks")]
    public void AnAltPressOnAToneEndSlider_ShowsTheMapForThatPress(string label)
    {
        var (host, attachment, map) = Attach(altHeld: true);
        using var _ = attachment;
        var slider = DevelopPanelView.SliderForTest(host, label);

        slider.BeginPress(MouseButton.Left);
        slider.EndPress(MouseButton.Left);

        Assert.Equal([true, false], map);
    }

    [Fact]
    public void APressWithoutAlt_ShowsNoMap()
    {
        var (host, attachment, map) = Attach(altHeld: false);
        using var _ = attachment;

        var slider = DevelopPanelView.SliderForTest(host, "Whites");
        slider.BeginPress(MouseButton.Left);
        slider.EndPress(MouseButton.Left);

        Assert.Empty(map);
    }

    [Fact]
    public void ARightPress_ShowsNoMap()
    {
        var (host, attachment, map) = Attach(altHeld: true);
        using var _ = attachment;
        var slider = DevelopPanelView.SliderForTest(host, "Exposure");

        slider.BeginPress(MouseButton.Right);
        slider.EndPress(MouseButton.Right);

        Assert.Empty(map);
    }

    [Fact]
    public void APressOnADisabledSlider_ShowsNoMap()
    {
        var (host, attachment, map) = Attach(altHeld: true);
        using var _ = attachment;
        var slider = DevelopPanelView.SliderForTest(host, "Exposure");
        slider.Enabled = false;

        slider.BeginPress(MouseButton.Left);
        slider.EndPress(MouseButton.Left);

        Assert.Empty(map);
    }

    [Fact]
    public void OnlyExposureWhitesAndBlacks_CarryTheMap()
    {
        var (host, attachment, map) = Attach(altHeld: true);
        using var _ = attachment;

        var carriers = DevelopPanelView.SlidersForTest(host).Where(s => s.ShowsClippingMap).Select(s => s.Name).Order();
        DevelopPanelView.SliderForTest(host, "Contrast").BeginPress(MouseButton.Left);

        Assert.Equal(MapSliders.Order(), carriers);
        Assert.Empty(map);
    }

    [Fact]
    public void ACancelledPress_EndsTheMapOnce_EvenWhenTheReleaseStillArrives()
    {
        var (host, attachment, map) = Attach(altHeld: true);
        using var _ = attachment;
        var slider = DevelopPanelView.SliderForTest(host, "Blacks");

        slider.BeginPress(MouseButton.Left);
        slider.CancelDragForTest();
        slider.EndPress(MouseButton.Left);

        Assert.Equal([true, false], map);
    }

    [Fact]
    public void ThePanelGoingAwayMidPress_EndsTheMap()
    {
        var (host, attachment, map) = Attach(altHeld: true);
        DevelopPanelView.SliderForTest(host, "Exposure").BeginPress(MouseButton.Left);

        attachment.Dispose();

        Assert.Equal([true, false], map);
    }

    [Fact]
    public void WithNoMapCallback_NoSliderOffersTheMap()
    {
        var host = new Panel();
        var model = new DevelopPanelViewModel(new FakeDevelopPort());
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), _ => false, (_, _) => { });

        Assert.DoesNotContain(DevelopPanelView.SlidersForTest(host), s => s.ShowsClippingMap);
    }
}
