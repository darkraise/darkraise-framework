namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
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
    public void GhostButton_OnSunkenHost_HoversToSurface2()
    {
        // The live C1 regression path: Box { Variant = Muted } maps to SurfaceLevel.Sunken
        // (LayoutPrimitives/Box.cs), a public API. A Surface1 hover there is invisible in light
        // mode by derivation (SurfaceStyles.DeriveSunken lerps Background→Surface1 at 0.75).
        var btn = new Button { Text = "Ghost", Variant = ButtonVariant.Ghost };
        Host(SurfaceLevel.Sunken, btn);

        btn.IsHovered = true;

        Assert.Equal(ThemeManager.Current.Surface2, btn.CurrentBoxStyle.Background);
    }

    [Fact]
    public void GhostButton_InsideMutedBox_HoversToSurface2()
    {
        // Same case through the real public API rather than a raw SurfaceLevel.
        var btn = new Button { Text = "Ghost", Variant = ButtonVariant.Ghost };
        var box = new Box { Variant = Box.BoxSurfaceVariant.Muted };
        box.Add(btn);
        box.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(box);
        box.ArrangeOverride(new Rectangle(0, 0, 200, 60));

        btn.IsHovered = true;

        Assert.Equal(ThemeManager.Current.Surface2, btn.CurrentBoxStyle.Background);
    }

    [Fact]
    public void GhostButton_OnSidebarHost_HoversToSurface2()
    {
        // Sidebar.cs / DockPane.cs / FileBrowserView.cs are real Sidebar-surface hosts Wave 1 sweeps onto.
        var btn = new Button { Text = "Ghost", Variant = ButtonVariant.Ghost };
        Host(SurfaceLevel.Sidebar, btn);

        btn.IsHovered = true;

        Assert.Equal(ThemeManager.Current.Surface2, btn.CurrentBoxStyle.Background);
    }

    [Fact]
    public void GhostButton_OnHeaderHost_HoversToSurface1()
    {
        // Header stays on the page rung: it measures 1.065–1.121:1 there in both modes, above the
        // weakest step §3.1 sanctions anywhere in the family (light Slate base hover, 1.047:1).
        var btn = new Button { Text = "Ghost", Variant = ButtonVariant.Ghost };
        Host(SurfaceLevel.Header, btn);

        btn.IsHovered = true;

        Assert.Equal(ThemeManager.Current.Surface1, btn.CurrentBoxStyle.Background);
    }

    [Fact]
    public void SecondaryButton_RestsOnSurfaceRaised_WithBorder()
    {
        // actions.md Button States, Secondary Rest: "SurfaceRaised + Border" — the role surface,
        // not the Surface1 state-step token (A-10).
        var btn = new Button { Text = "Save", Variant = ButtonVariant.Secondary };
        Host(SurfaceLevel.Base, btn);

        Assert.Equal(ThemeManager.Current.SurfaceRaised, btn.CurrentBoxStyle.Background);
        Assert.Equal(ThemeManager.Current.Border, btn.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void SecondaryButton_BorderLiftsToBorderHover_OnHoverAndPress()
    {
        // actions.md Button States, Secondary Hover/Pressed: the border lifts to BorderHover in
        // both states (A-10's "border never lifts").
        var btn = new Button { Text = "Save", Variant = ButtonVariant.Secondary };
        Host(SurfaceLevel.Base, btn);

        btn.IsHovered = true;
        Assert.Equal(ThemeManager.Current.BorderHover, btn.CurrentBoxStyle.BorderColor);

        btn.IsPressed = true;
        Assert.Equal(ThemeManager.Current.BorderHover, btn.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void GhostButton_TextLabel_RestsAtForeground()
    {
        // actions.md Ghost rest: "Foreground label (ForegroundMuted glyph when icon-only)" — a
        // ghost TEXT button never rests muted (A-11).
        var btn = new Button { Text = "Ghost", Variant = ButtonVariant.Ghost };
        Host(SurfaceLevel.Base, btn);
        btn.ArrangeOverride(new Rectangle(0, 0, 100, 32));

        var ctx = new RecordingDrawingContext();
        btn.OnPaintContent(ctx, new Rectangle(0, 0, 100, 32));

        Assert.Contains(ctx.Texts, t => t.Text == "Ghost" && t.Color.Equals(ThemeManager.Current.Foreground));
    }

    [Fact]
    public void GhostButton_IconOnly_RestsAtForegroundMuted_AndLiftsOnHover()
    {
        // The icon-only exception to the rule above, with the §6 hover rise to Foreground.
        var btn = new Button { Icon = IconKind.Copy, Variant = ButtonVariant.Ghost };
        Host(SurfaceLevel.Base, btn);
        btn.ArrangeOverride(new Rectangle(0, 0, 32, 32));

        var rest = new RecordingDrawingContext();
        btn.OnPaintContent(rest, new Rectangle(0, 0, 32, 32));
        Assert.Contains(rest.Rects, r => r.Op == "StrokePath" && r.Color.Equals(ThemeManager.Current.ForegroundMuted));

        btn.IsHovered = true;
        var hover = new RecordingDrawingContext();
        btn.OnPaintContent(hover, new Rectangle(0, 0, 32, 32));
        Assert.Contains(hover.Rects, r => r.Op == "StrokePath" && r.Color.Equals(ThemeManager.Current.Foreground));
    }

    [Fact]
    public void ToggleSwitch_OnBaseHost_HoverTrack_ClearsItsOwnSunkenTrack()
    {
        // M2: the off-track RESTS at SurfaceSunken, so even on a base host the hover step must
        // clear the track, not the host — a Surface1 hover over a Sunken track is 1.017:1 in
        // light. Fixed by restFill: Sunken, which only bites now that Sunken is rung 1.
        var toggle = new ToggleSwitch();
        var host = Host(SurfaceLevel.Base, toggle);
        toggle.OnMouseMove(5, 8);

        var rects = RenderRects(host);

        Assert.Equal(ThemeManager.Current.Surface2, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
    }

    [Fact]
    public void SecondaryButton_OnBaseHost_HoversToSurface2_PressesToSurface3()
    {
        // Secondary rests on SurfaceRaised, so its effective rung is max(host, rest fill): the
        // hover must clear the control's own rest fill, not just the base host.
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
