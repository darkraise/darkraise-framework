using Darkraise.Imaging.Editor.Panels;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Testing;

/// <summary>The Develop panel's internal control lookups (D-ED9).</summary>
public static class DevelopPanelViewDriver
{
    public static IEnumerable<Slider> SlidersForTest(Panel host) =>
        DevelopPanelView.SlidersForTest(host);

    public static Slider SliderForTest(Panel host, string label) =>
        DevelopPanelView.SliderForTest(host, label);

    public static ListBox PresetListForTest(Panel host) => DevelopPanelView.PresetListForTest(host);
}
