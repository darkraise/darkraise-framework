using Darkraise.Imaging.Editor.Panels;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Testing;

/// <summary>The Layers panel's internal control lookups (D-ED9).</summary>
public static class LayersPanelViewDriver
{
    public static (Slider Opacity, ComboBox Blend) StripFor(Panel host) =>
        LayersPanelView.StripFor(host);
}
