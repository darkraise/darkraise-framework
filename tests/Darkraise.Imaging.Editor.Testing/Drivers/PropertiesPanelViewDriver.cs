using Darkraise.Imaging.Editor.Panels;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Testing;

/// <summary>The Properties panel's internal control lookups (D-ED9).</summary>
public static class PropertiesPanelViewDriver
{
    public static IEnumerable<Slider> SlidersForTest(Panel host) =>
        PropertiesPanelView.SlidersForTest(host);

    public static IEnumerable<Label> LabelsForTest(Panel host) =>
        PropertiesPanelView.LabelsForTest(host);
}
