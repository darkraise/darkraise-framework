using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public class OverlayCloseInputTests
{
    public OverlayCloseInputTests() => ThemeManager.Initialize();

    [Fact]
    public void HitTestEngine_SkipsIsHitTestTransparentSubtree()
    {
        var host = new Panel();
        host.IsVisualNode = true;
        var underneath = new Panel();
        var overlay = new Panel();
        var overlayChild = new Panel();
        overlay.Add(overlayChild);
        host.Add(underneath);
        host.Add(overlay);
        host.ArrangeOverride(new Rectangle(0, 0, 400, 400));
        foreach (var c in new Control[] { underneath, overlay, overlayChild })
        {
            c.IsVisualNode = true;
            c.ArrangeOverride(new Rectangle(0, 0, 400, 400));
        }

        Assert.NotSame(underneath, HitTestEngine.HitTest(host, 200, 200));
        overlay.IsHitTestTransparent = true;
        Assert.Same(underneath, HitTestEngine.HitTest(host, 200, 200));
    }

    [Fact]
    public void Dialog_TogglesHitTestTransparencyWithIsOpen()
    {
        var dialog = new ModalDialog();
        dialog.IsVisualNode = true;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;
        Assert.False(dialog.IsHitTestTransparent);
        dialog.IsOpen = false; // snap-close here, but the flag flips in the setter
        Assert.True(dialog.IsHitTestTransparent);
    }

    [Fact]
    public void Drawer_TogglesHitTestTransparencyWithIsOpen()
    {
        var drawer = new Drawer();
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true;
        Assert.False(drawer.IsHitTestTransparent);
        drawer.IsOpen = false;
        Assert.True(drawer.IsHitTestTransparent);
    }
}
