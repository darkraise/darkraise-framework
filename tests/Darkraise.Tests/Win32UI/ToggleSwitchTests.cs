namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ToggleSwitchTests
{
    public ToggleSwitchTests() => ThemeManager.Initialize();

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
