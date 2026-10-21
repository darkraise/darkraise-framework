using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

/// <summary>
/// The surface the Develop panel's sliders rest on. The slider paints its track from its host surface, so this
/// is what decides whether a track can vanish into the panel behind it.
/// </summary>
[Collection("ThemeManager")]
public sealed class DevelopPanelSurfaceTests
{
    [Fact]
    public void TheDevelopSlidersRestOnTheSidebarSurface()
    {
        var region = PanelRegionView.Build();
        var model = new DevelopPanelViewModel(new FakeDevelopPort());
        var presets = new DevelopPresetsViewModel(
            new DevelopPresetStore(Path.Combine(Path.GetTempPath(), "df-develop-surface-" + Path.GetRandomFileName())),
            model,
            DevelopPresetSourceKind.Any,
            _ => { }
        );
        using var view = DevelopPanelView.Attach(region.DevelopHost, model, presets, _ => false, (_, _) => { });

        var slider = DevelopPanelView.SlidersForTest(region.DevelopHost).First();

        Assert.Equal(SurfaceLevel.Sidebar, slider.HostSurface);
    }
}
