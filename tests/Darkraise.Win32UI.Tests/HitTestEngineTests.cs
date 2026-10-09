namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Xunit;

public class HitTestEngineTests
{
    // Build the Toast layout: a full-window interactive "main content" panel with a full-window passive
    // overlay (IsHitTestVisible=false) on top, the overlay holding one small interactive "card" top-right.
    private static (Panel Host, Panel Background, Panel Card) BuildPassiveOverlayTree()
    {
        var host = new Panel();
        var background = new Panel();
        var overlay = new Panel { IsHitTestVisible = false };
        var card = new Panel();

        overlay.Add(card);
        host.Add(background); // lower Z (the main window content)
        host.Add(overlay); // appended last → topmost, like a Toast

        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);

        // Hit-testing reads X/Y/Width/Height directly, so set geometry without running a layout pass.
        host.Width = 200;
        host.Height = 150;
        background.X = background.Y = 0;
        background.Width = 200;
        background.Height = 150;
        overlay.X = overlay.Y = 0;
        overlay.Width = 200;
        overlay.Height = 150;
        card.X = 140;
        card.Y = 0;
        card.Width = 60;
        card.Height = 30;

        return (host, background, card);
    }

    [Fact]
    public void Passive_overlay_passes_clicks_through_to_content_behind_it()
    {
        // Regression: a full-window IsHitTestVisible=false overlay must NOT swallow clicks outside its card.
        var (host, background, _) = BuildPassiveOverlayTree();
        // A point inside the overlay but outside its card falls through to the main content underneath.
        Assert.Same(background, HitTestEngine.HitTest(host, 20, 120));
    }

    [Fact]
    public void Passive_overlay_still_catches_clicks_on_its_card()
    {
        var (host, _, card) = BuildPassiveOverlayTree();
        // A point on the card reaches the card (the overlay passes through to its own interactive child).
        Assert.Same(card, HitTestEngine.HitTest(host, 150, 10));
    }
}
