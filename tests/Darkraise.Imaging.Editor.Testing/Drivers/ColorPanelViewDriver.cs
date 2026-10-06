using Darkraise.Imaging.Editor.Panels;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Testing;

/// <summary>The Color panel's internal hex entry and control lookup (D-ED9).</summary>
public static class ColorPanelViewDriver
{
    public static void SetHexForTest(IDisposable attachment, string hex) =>
        ColorPanelView.SetHexForTest(attachment, hex);

    public static Control? ControlForTest(Panel host, string name) =>
        ColorPanelView.ControlForTest(host, name);
}
