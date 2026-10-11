namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LP = Darkraise.Win32UI.Controls.LayoutPrimitives;

[Collection("ThemeManager")]
public class ListBoxWheelRoutingTests
{
    public ListBoxWheelRoutingTests() => ThemeManager.Initialize();

    // Mirrors Window.HandleRetainedMouseWheel: hit-test for the deepest control, then
    // walk up calling IScrollable.HandleScroll until one consumes the wheel.
    private static Control? RouteWheel(Control root, int x, int y, int delta)
    {
        var current = HitTestEngine.HitTest(root, x, y);
        while (current is not null)
        {
            if (current is IScrollable s && s.HandleScroll(delta, horizontal: false))
                return current;
            current = current.Parent;
        }
        return null;
    }

    [Fact]
    public void WheelOverListBox_RoutesToListBox_AndScrolls()
    {
        using var clock = new SmoothScrollerClock();

        var list = new ListBox { Width = 200, Height = 120 };
        for (int i = 0; i < 30; i++)
            list.Items.Add($"Item {i}");

        var viewer = new ScrollViewer { Width = 200, Height = 150 };
        viewer.Add(list);
        viewer.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(viewer);
        viewer.ArrangeOverride(new Rectangle(0, 0, 200, 150));

        // Point well inside the list (it sits at the top-left of the viewer).
        var hit = HitTestEngine.HitTest(viewer, 100, 60);
        Assert.Same(list, hit);

        var consumer = RouteWheel(viewer, 100, 60, -NativeConstants.WHEEL_DELTA);
        Assert.Same(list, consumer);

        clock.Advance(16);
        ((IFrameTickable)list).OnFrameTick(16);
        Assert.True(list.ScrollOffsetForTest > 0, "list offset should advance after a wheel detent");
    }

    [Fact]
    public void ListBox_NestedInPageLayout_StaysScrollable()
    {
        // Mirror the demo's page nesting: ScrollViewer > Box > Stack > ListBox.
        var list = new ListBox
        {
            Width = 280,
            Height = 200,
            ItemHeight = 40,
        };
        list.Items.AddRange(["Profile", "Account", "Appearance", "Notifications", "Privacy", "Security", "Advanced"]);

        var stack = new LP.StackPanel { Gap = LP.StackGap.Lg };
        stack.Add(list);
        stack.Add(new Panel { Height = 800 }); // filler so the page itself overflows, like a long demo page
        var box = new LP.Box();
        box.Add(stack);
        var viewer = new ScrollViewer { Width = 600, Height = 400 };
        viewer.Add(box);
        viewer.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(viewer);
        viewer.ArrangeOverride(new Rectangle(0, 0, 600, 400));

        Assert.Equal(200, list.Height); // explicit height must survive the stretching stack

        // Wheel over the nested list: routing must pick the LIST, not the enclosing page scroller.
        var listBounds = AbsoluteBounds(list);
        var consumer = RouteWheel(viewer, listBounds.cx, listBounds.cy, -NativeConstants.WHEEL_DELTA);
        Assert.Same(list, consumer);
    }

    [Fact]
    public void WheelOverListBox_InFullShellLayout_RoutesToList()
    {
        using var clock = new SmoothScrollerClock();

        var list = new ListBox
        {
            Width = 280,
            Height = 200,
            ItemHeight = 40,
        };
        for (int i = 0; i < 19; i++)
            list.Items.Add($"Item {i}");

        // Section: header row (Label + code button) above the list, like the demo.
        var header = new LP.Inline { Gap = LP.StackGap.Sm };
        header.Add(new Label { Text = "Custom item height + scroll" });
        header.Add(new Button { Width = 30, Height = 26 });
        var section = new LP.StackPanel { Gap = LP.StackGap.Sm };
        section.Add(header);
        section.Add(list);

        // Page body: filler above pushes the list below the fold so the page must scroll.
        var bodyStack = new LP.StackPanel { Gap = LP.StackGap.Lg };
        bodyStack.Add(new Panel { Height = 800 });
        bodyStack.Add(section);
        bodyStack.Add(new Panel { Height = 400 });
        var content = new LP.StackPanel { Gap = LP.StackGap.Md };
        content.Add(new Label { Text = "ListBox" });
        content.Add(new Divider());
        content.Add(bodyStack);
        var box = new LP.Box { Spacing = LP.Box.BoxPadding.Md };
        box.Add(content);
        var page = new ScrollViewer();
        page.Add(box);

        // Shell: Dock(sidebar Left, contentHost Fill) inside the root "window".
        var contentHost = new Panel { Name = "ContentHost" };
        contentHost.Add(page);
        var dock = new LP.DockPanel();
        var sidebar = new Panel { Width = 220 };
        dock.Add(sidebar);
        dock.SetDock(sidebar, DockPosition.Left);
        dock.Add(contentHost);
        dock.SetDock(contentHost, DockPosition.Fill);

        var root = new Panel { Width = 1100, Height = 720 };
        root.Add(dock);
        root.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(root);
        root.ArrangeOverride(new Rectangle(0, 0, 1100, 720));

        Assert.Equal(200, list.Height); // list keeps its explicit height through the full shell
        Assert.True(((IScrollable)list).HandleScroll(-NativeConstants.WHEEL_DELTA, false), "list must be scrollable");

        // Scroll the page so the list is in view, then wheel over it.
        var (_, cy0) = AbsoluteBounds(list);
        page.ScrollTo(cy0 - page.Height / 2);
        var (cx, cy) = AbsoluteBounds(list);
        Assert.InRange(cy, 0, root.Height);

        var hit = HitTestEngine.HitTest(root, cx, cy);
        var consumer = RouteWheel(root, cx, cy, -NativeConstants.WHEEL_DELTA);
        Assert.Same(list, consumer);
    }

    [Fact]
    public void WheelOverListBox_WhilePageIsScrolled_StillRoutesToList()
    {
        using var clock = new SmoothScrollerClock();

        var list = new ListBox
        {
            Width = 280,
            Height = 200,
            ItemHeight = 28,
        };
        for (int i = 0; i < 30; i++)
            list.Items.Add($"Item {i}");

        var stack = new LP.StackPanel { Gap = LP.StackGap.Lg };
        stack.Add(new Panel { Height = 400 }); // content above the list
        stack.Add(list);
        stack.Add(new Panel { Height = 400 }); // content below — page overflows both ways
        var box = new LP.Box();
        box.Add(stack);
        var viewer = new ScrollViewer { Width = 600, Height = 300 };
        viewer.Add(box);
        viewer.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(viewer);
        viewer.ArrangeOverride(new Rectangle(0, 0, 600, 300));

        // Scroll the page so the list's centre lands in the middle of the viewport.
        var (_, cyUnscrolled) = AbsoluteBounds(list);
        viewer.ScrollTo(cyUnscrolled - viewer.Height / 2);

        var (cx, cy) = AbsoluteBounds(list);
        Assert.InRange(cy, 0, viewer.Height); // list is actually visible in the viewport

        var consumer = RouteWheel(viewer, cx, cy, -NativeConstants.WHEEL_DELTA);
        Assert.Same(list, consumer);
    }

    [Fact]
    public void HwndModeWheel_ScrollsListItself_InsteadOfBubbling()
    {
        using var clock = new SmoothScrollerClock();

        var list = new ListBox
        {
            Width = 200,
            Height = 120,
            ItemHeight = 28,
        };
        for (int i = 0; i < 30; i++)
            list.Items.Add($"Item {i}");

        // Left as a non-visual-node (HWND-mode) control: the wheel arrives through
        // Control.HandleMessage, not the Window's retained routing. Before the fix this
        // bubbled straight to a parent ScrollViewer without the list ever scrolling.
        var wParam = (IntPtr)((long)(-NativeConstants.WHEEL_DELTA) << 16); // HIWORD = delta, LOWORD = 0
        var handled = list.HandleMessage(NativeConstants.WM_MOUSEWHEEL, wParam, IntPtr.Zero);

        Assert.Equal(IntPtr.Zero, handled); // consumed by the list, not bubbled
        clock.Advance(16);
        ((IFrameTickable)list).OnFrameTick(16);
        Assert.True(list.ScrollOffsetForTest > 0, "HWND-mode wheel should scroll the list itself");
    }

    [Fact]
    public void LongList_WheelScrolls_FarBeyondASingleDetent()
    {
        using var clock = new SmoothScrollerClock();

        var list = new ListBox
        {
            Width = 200,
            Height = 160,
            ItemHeight = 28,
        };
        for (int i = 0; i < 30; i++)
            list.Items.Add($"Item {i}");

        IScrollable s = list;
        // Spin the wheel down many detents, settling the ease between each.
        for (int detent = 0; detent < 12; detent++)
        {
            s.HandleScroll(-NativeConstants.WHEEL_DELTA, false);
            for (int f = 0; f < 60 && list.IsScrollAnimatingForTest; f++)
            {
                clock.Advance(16);
                ((IFrameTickable)list).OnFrameTick(16);
            }
        }

        // 30 items * 30px stride - 2 + 4 = 902 content; view = 158 → MaxScroll ≈ 744.
        Assert.True(list.ScrollOffsetForTest > 400, $"expected a large offset, got {list.ScrollOffsetForTest}");
    }

    // Walk the parent chain summing offsets to get the window-space centre of a control.
    private static (int cx, int cy) AbsoluteBounds(Control c)
    {
        int x = 0,
            y = 0;
        for (var n = c; n is not null; n = n.Parent)
        {
            x += n.X;
            y += n.Y;
        }
        return (x + c.Width / 2, y + c.Height / 2);
    }
}
