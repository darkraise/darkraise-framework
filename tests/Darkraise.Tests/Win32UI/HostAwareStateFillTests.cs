namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 8.3 Wave 0 (S-23): hover/press fills are host-relative (design-system.md §3.1/§6) — the
/// step is resolved from the surface that actually hosts the control, not hardcoded to one
/// host's recipe. Button and ToggleSwitch are the two reference conversions: pre-seam they
/// guessed OPPOSITE hosts (Button hardcoded the overlay recipe everywhere, ToggleSwitch the base
/// recipe everywhere).
/// </summary>
[Collection("ThemeManager")]
public class HostAwareStateFillTests
{
    public HostAwareStateFillTests() => ThemeManager.Initialize();

    private static Panel Host(SurfaceLevel surface, Control child)
    {
        var host = new Panel { Surface = surface };
        host.Add(child);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 200, 60));
        return host;
    }

    // ── Button (Ghost / Secondary) ──

    [Fact]
    public void GhostButton_OnBaseHost_HoversToSurface1()
    {
        var btn = new Button { Text = "Ghost", Variant = ButtonVariant.Ghost };
        Host(SurfaceLevel.Base, btn);

        btn.IsHovered = true;

        Assert.Equal(ThemeManager.Current.Surface1, btn.CurrentBoxStyle.Background);
    }

    [Fact]
    public void GhostButton_OnBaseHost_PressesToSurface2()
    {
        var btn = new Button { Text = "Ghost", Variant = ButtonVariant.Ghost };
        Host(SurfaceLevel.Base, btn);

        btn.IsHovered = true;
        btn.IsPressed = true;

        Assert.Equal(ThemeManager.Current.Surface2, btn.CurrentBoxStyle.Background);
    }

    [Fact]
    public void GhostButton_OnRaisedHost_HoversToSurface2()
    {
        var btn = new Button { Text = "Ghost", Variant = ButtonVariant.Ghost };
        Host(SurfaceLevel.Raised, btn);

        btn.IsHovered = true;

        Assert.Equal(ThemeManager.Current.Surface2, btn.CurrentBoxStyle.Background);
    }

    [Fact]
    public void GhostButton_OnOverlayHost_HoversToSurface3_PressesToBorderHover()
    {
        // The recipe Button used to hardcode everywhere — still correct ON AN OVERLAY (§3.1).
        var btn = new Button { Text = "Ghost", Variant = ButtonVariant.Ghost };
        Host(SurfaceLevel.Overlay, btn);

        btn.IsHovered = true;
        Assert.Equal(ThemeManager.Current.Surface3, btn.CurrentBoxStyle.Background);

        btn.IsPressed = true;
        Assert.Equal(ThemeManager.Current.BorderHover, btn.CurrentBoxStyle.Background);
    }

    [Fact]
    public void SecondaryButton_OnBaseHost_HoversToSurface2_PressesToSurface3()
    {
        // Secondary rests at Surface1, so its effective rung is max(host, rest fill): the hover
        // must clear the control's own rest fill, not just the base host.
        var btn = new Button { Text = "Save", Variant = ButtonVariant.Secondary };
        Host(SurfaceLevel.Base, btn);

        btn.IsHovered = true;
        Assert.Equal(ThemeManager.Current.Surface2, btn.CurrentBoxStyle.Background);

        btn.IsPressed = true;
        Assert.Equal(ThemeManager.Current.Surface3, btn.CurrentBoxStyle.Background);
    }

    // ── ToggleSwitch off-track ──

    private static List<RecordingDrawingContext.RecordedRect> RenderRects(Control root, int w = 200, int h = 60)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(root, ctx, w, h);
        return ctx.Rects;
    }

    [Fact]
    public void ToggleSwitch_OnOverlayHost_HoverTrack_IsSurface3()
    {
        var toggle = new ToggleSwitch();
        var host = Host(SurfaceLevel.Overlay, toggle);
        toggle.OnMouseMove(5, 8); // inside the 44px switch column

        var rects = RenderRects(host);

        Assert.Equal(ThemeManager.Current.Surface3, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
    }

    [Fact]
    public void ToggleSwitch_OnOverlayHost_PressedTrack_IsBorderHover()
    {
        // Top-of-ladder rule (design-system.md:171-172): hover already at Surface3, press steps
        // to BorderHover used as a fill.
        var toggle = new ToggleSwitch();
        var host = Host(SurfaceLevel.Overlay, toggle);
        toggle.OnMouseMove(5, 8);
        toggle.IsPressed = true;
        toggle.OnMouseDown(MouseButton.Left, 5, 8);

        var rects = RenderRects(host);

        Assert.Equal(ThemeManager.Current.BorderHover, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
    }

    [Fact]
    public void ToggleSwitch_InsidePopoverContent_HoverTrack_IsSurface3()
    {
        // The manually-hosted-subtree regression case: popover content is attached via
        // Popover.Add (the real open path, Popover.cs Open → Add(Content)), so the Parent chain
        // resolves through the Popover control to its Overlay surface — no manual annotation.
        var toggle = new ToggleSwitch();
        var popover = new Popover();
        popover.Add(toggle);
        toggle.ArrangeOverride(new Rectangle(0, 0, 120, 32));
        toggle.OnMouseMove(5, 8);

        var rects = RenderRects(toggle, 120, 32);

        Assert.Equal(ThemeManager.Current.Surface3, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
    }
}
