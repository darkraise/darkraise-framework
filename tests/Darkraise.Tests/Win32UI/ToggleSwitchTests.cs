namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ToggleSwitchTests
{
    public ToggleSwitchTests() => ThemeManager.Initialize();

    private static Panel HostedSwitch(out ToggleSwitch toggle)
    {
        toggle = new ToggleSwitch();
        var host = new Panel();
        host.Add(toggle);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 200, 60));
        return host;
    }

    private static List<RecordingDrawingContext.RecordedRect> RenderRects(Panel host)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(host, ctx, 200, 60);
        return ctx.Rects;
    }

    // ── A-22: full track/border/thumb matrix (off/on × rest/hover/pressed) ──

    [Fact]
    public void Track_Off_Rest_SurfaceSunken_WithBorder()
    {
        var host = HostedSwitch(out _);
        var t = ThemeManager.Current;
        var rects = RenderRects(host);

        Assert.Equal(t.SurfaceSunken, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
        Assert.Equal(t.Border, Assert.Single(rects, r => r.Op == "DrawRoundedRect").Color);
    }

    [Fact]
    public void Track_Off_Hover_Surface1_WithBorderHover()
    {
        var host = HostedSwitch(out var toggle);
        toggle.OnMouseMove(5, 8); // inside the 44px switch column
        var t = ThemeManager.Current;
        var rects = RenderRects(host);

        Assert.Equal(t.Surface1, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
        Assert.Equal(t.BorderHover, Assert.Single(rects, r => r.Op == "DrawRoundedRect").Color);
    }

    [Fact]
    public void Track_Off_Pressed_Surface2()
    {
        var host = HostedSwitch(out var toggle);
        toggle.OnMouseMove(5, 8); // press always follows hover with a mouse
        toggle.IsPressed = true; // the InputRouter sets this between down and up
        toggle.OnMouseDown(MouseButton.Left, 5, 8); // arms _pressInSwitch (gates IsSwitchPressed)
        var rects = RenderRects(host);

        Assert.Equal(ThemeManager.Current.Surface2, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
    }

    [Fact]
    public void Track_On_Rest_PrimaryBase_NoBorder()
    {
        var host = HostedSwitch(out var toggle);
        toggle.IsOn = true;
        var rects = RenderRects(host);

        Assert.Equal(ThemeManager.Current.Primary.Base, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
        Assert.DoesNotContain(rects, r => r.Op == "DrawRoundedRect"); // the accent fill IS the edge
    }

    [Fact]
    public void Track_On_Hover_PrimaryHover()
    {
        var host = HostedSwitch(out var toggle);
        toggle.IsOn = true;
        toggle.OnMouseMove(5, 8);
        var rects = RenderRects(host);

        Assert.Equal(ThemeManager.Current.Primary.Hover, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
    }

    [Fact]
    public void Track_On_Pressed_PrimaryPressed()
    {
        var host = HostedSwitch(out var toggle);
        toggle.IsOn = true;
        toggle.OnMouseMove(5, 8);
        toggle.IsPressed = true;
        toggle.OnMouseDown(MouseButton.Left, 5, 8);
        var rects = RenderRects(host);

        Assert.Equal(ThemeManager.Current.Primary.Pressed, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
    }

    [Fact]
    public void Thumb_Off_ForegroundMuted_NotFullForeground()
    {
        var host = HostedSwitch(out _);
        var rects = RenderRects(host);
        Assert.Equal(ThemeManager.Current.ForegroundMuted, Assert.Single(rects, r => r.Op == "FillEllipse").Color);
    }

    [Fact]
    public void Thumb_On_PrimaryForeground()
    {
        var host = HostedSwitch(out var toggle);
        toggle.IsOn = true;
        var rects = RenderRects(host);
        Assert.Equal(ThemeManager.Current.Primary.Foreground, Assert.Single(rects, r => r.Op == "FillEllipse").Color);
    }

    [Fact]
    public void PressOutsideSwitchColumn_DoesNotShowPressedTrackColor()
    {
        // A drag started on the trailing label area must not depress the track — matches the
        // existing click-gate semantics (see Click_OutsideSwitchArea_DoesNotToggle below).
        var host = HostedSwitch(out var toggle);
        toggle.IsOn = true;
        toggle.IsPressed = true;
        toggle.OnMouseDown(MouseButton.Left, 150, 8); // outside the 44px switch column
        var rects = RenderRects(host);

        Assert.Equal(ThemeManager.Current.Primary.Base, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
    }

    [Fact]
    public void OffStateBorder_IsPixelSnapped()
    {
        // D2D notes (actions.md): the 1px off-state track border is pixel-snapped so it renders
        // crisp instead of straddling two rows — coordinates land on a half-pixel centerline.
        var host = HostedSwitch(out _);
        var border = Assert.Single(RenderRects(host), r => r.Op == "DrawRoundedRect");
        Assert.Equal(0.5f, border.X % 1f, 3);
        Assert.Equal(0.5f, border.Y % 1f, 3);
    }

    [Fact]
    public void Click_ChangesTrackColor_Standalone()
    {
        var toggle = new ToggleSwitch();
        var host = new Panel();
        host.Add(toggle);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 200, 60));

        var before = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, before, 200, 60);
        var trackBefore = Assert.Single(before.Rects, r => r.Op == "FillRoundedRect");

        toggle.OnMouseDown(MouseButton.Left, 5, 8); // press on the switch
        toggle.OnClick();
        Assert.True(toggle.IsOn);

        var after = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, after, 200, 60);
        var trackAfter = Assert.Single(after.Rects, r => r.Op == "FillRoundedRect");

        Assert.Equal(ThemeManager.Current.Primary.Base, trackAfter.Color);
        Assert.NotEqual(trackBefore.Color, trackAfter.Color);
    }

    [Fact]
    public void Click_WithoutFrameScheduler_ThumbStillMoves()
    {
        // A scheduler-less host (popover content, no OwnerWindow): the thumb
        // cannot animate, so it must snap to the new position instead of
        // freezing at the old one.
        var toggle = new ToggleSwitch();
        var host = new Panel();
        host.Add(toggle);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 200, 60));

        var before = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, before, 200, 60);
        var thumbBefore = Assert.Single(before.Rects, r => r.Op == "FillEllipse");

        toggle.OnMouseDown(MouseButton.Left, 5, 8); // press on the switch
        toggle.OnClick(); // off -> on

        var on = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, on, 200, 60);
        var thumbOn = Assert.Single(on.Rects, r => r.Op == "FillEllipse");
        Assert.True(thumbOn.X > thumbBefore.X, $"thumb should move right when toggled on (was {thumbBefore.X}, now {thumbOn.X})");

        toggle.OnMouseDown(MouseButton.Left, 5, 8); // press on the switch
        toggle.OnClick(); // on -> off again (the _animating latch must not block this)

        var off = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, off, 200, 60);
        var thumbOff = Assert.Single(off.Rects, r => r.Op == "FillEllipse");
        Assert.Equal(thumbBefore.X, thumbOff.X);
    }

    [Fact]
    public void Click_OutsideSwitchArea_DoesNotToggle()
    {
        var toggle = new ToggleSwitch();

        // A press in the dead-zone to the right of the 44px switch (e.g. a stretched control or its
        // label area) must not toggle.
        toggle.OnMouseDown(MouseButton.Left, 150, 8);
        toggle.OnClick();
        Assert.False(toggle.IsOn);

        // A press on the switch column does toggle.
        toggle.OnMouseDown(MouseButton.Left, 6, 8);
        toggle.OnClick();
        Assert.True(toggle.IsOn);
    }
}
