namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class MouseWheelRoutingTests
{
    public MouseWheelRoutingTests() => ThemeManager.Initialize();

    private sealed class WheelProbe : Control
    {
        public MouseWheelEventArgs? Last;
        public bool Consume = true;

        protected internal override bool OnMouseWheel(in MouseWheelEventArgs e)
        {
            Last = e;
            return Consume;
        }
    }

    [Fact]
    public void Dispatch_DeliversDeltaAndModifiers()
    {
        var probe = new WheelProbe();
        var args = new MouseWheelEventArgs(120, Horizontal: false, KeyModifiers.Ctrl, 40, 50);

        bool consumed = WheelRouter.Dispatch(probe, in args);

        Assert.True(consumed);
        Assert.Equal(120, probe.Last!.Value.Delta);
        Assert.Equal(KeyModifiers.Ctrl, probe.Last!.Value.Modifiers);
        Assert.False(probe.Last!.Value.Horizontal);
    }

    [Fact]
    public void Dispatch_BubblesToAncestor_WhenChildDeclines()
    {
        var parent = new WheelProbe();
        var child = new WheelProbe { Consume = false };
        child.Parent = parent;
        var args = new MouseWheelEventArgs(-120, Horizontal: true, KeyModifiers.Shift, 0, 0);

        bool consumed = WheelRouter.Dispatch(child, in args);

        Assert.True(consumed);
        Assert.NotNull(child.Last); // child was offered first
        Assert.NotNull(parent.Last); // then the parent consumed
    }

    [Fact]
    public void Dispatch_ReturnsFalse_WhenNobodyConsumes()
    {
        var probe = new WheelProbe { Consume = false };
        var args = new MouseWheelEventArgs(120, false, KeyModifiers.None, 0, 0);
        Assert.False(WheelRouter.Dispatch(probe, in args));
    }

    // A control that is BOTH a custom OnMouseWheel consumer and an IScrollable. If a stubbed
    // OnMouseWheel never actually ran (e.g. Dispatch short-circuited without invoking the
    // virtual, or the virtual were reverted to a permanent no-op), this control's own
    // HandleScroll would be the only way to observe the wheel — so it deliberately fails
    // HandleScroll to prove the assertion below can ONLY pass via the real OnMouseWheel path.
    private sealed class ConsumingScrollableProbe : Control, IScrollable
    {
        public bool OnMouseWheelCalled;
        public bool HandleScrollCalled;

        protected internal override bool OnMouseWheel(in MouseWheelEventArgs e)
        {
            OnMouseWheelCalled = true;
            return true;
        }

        bool IScrollable.HandleScroll(int delta, bool horizontal)
        {
            HandleScrollCalled = true;
            return false;
        }
    }

    [Fact]
    public void Dispatch_ConsumesViaOnMouseWheel_WithoutTouchingIScrollable()
    {
        var probe = new ConsumingScrollableProbe();
        var args = new MouseWheelEventArgs(120, false, KeyModifiers.None, 0, 0);

        bool consumed = WheelRouter.Dispatch(probe, in args);

        Assert.True(consumed);
        Assert.True(probe.OnMouseWheelCalled);
        Assert.False(probe.HandleScrollCalled); // WheelRouter never touches IScrollable — Window wires the precedence
    }

    // Mirrors Window.HandleRetainedMouseWheel post-FX-03 (private, HWND-bound via Handle, so it
    // cannot be exercised directly without realizing a real window) — same mirroring approach as
    // ListBoxWheelRoutingTests.RouteWheel. Proves the intended precedence: WheelRouter.Dispatch
    // (the new public OnMouseWheel offer) runs BEFORE the existing IScrollable walk, and a
    // consumed OnMouseWheel prevents the internal scroll walk from running at all.
    private static bool RouteRetainedWheel(Control? target, in MouseWheelEventArgs e)
    {
        if (WheelRouter.Dispatch(target, in e))
            return true;

        var current = target;
        while (current is not null)
        {
            if (current is IScrollable scrollable && scrollable.HandleScroll(e.Delta, e.Horizontal))
                return true;
            current = current.Parent;
        }
        return false;
    }

    [Fact]
    public void RetainedFlow_OnMouseWheelConsumes_BeforeScrollWalkRuns()
    {
        var probe = new ConsumingScrollableProbe();
        var args = new MouseWheelEventArgs(-120, false, KeyModifiers.None, 5, 5);

        bool consumed = RouteRetainedWheel(probe, in args);

        Assert.True(consumed);
        Assert.True(probe.OnMouseWheelCalled);
        Assert.False(probe.HandleScrollCalled);
    }
}
