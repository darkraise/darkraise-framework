namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// containers.md gives a ScrollViewer its scrolling keys "with viewport focus". A key a focused control inside the
/// content leaves unhandled bubbles up to the viewer too, and scrolling on it can carry that control out of view while
/// it keeps focus, so the viewer leaves those keys alone. A tree measured to its content pages through its host.
/// </summary>
[Collection("ThemeManager")]
public class ScrollViewerBubbledKeysTests
{
    private const int VkPageUp = 0x21;
    private const int VkPageDown = 0x22;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;

    public ScrollViewerBubbledKeysTests() => ThemeManager.Initialize();

    private sealed record Rig(InputRouter Router, ScrollViewer Viewer, CheckBox Check, Button Button);

    private static Rig Wire()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var check = new CheckBox { Text = "Name" };
        var button = new Button { Text = "Copy" };
        var content = new StackPanel();
        content.Add(new Panel { Height = 300, Width = 600 });
        content.Add(check);
        content.Add(button);
        content.Add(new Panel { Height = 600 });
        var viewer = new ScrollViewer
        {
            Width = 200,
            Height = 150,
            HorizontalScrollEnabled = true,
        };
        viewer.Add(content);
        window.Add(viewer);
        window.SimulateHandleCreatedForTest();
        viewer.ArrangeOverride(new Rectangle(0, 0, 200, 150));
        return new Rig(router, viewer, check, button);
    }

    [Theory]
    [InlineData(VkUp, false)]
    [InlineData(VkDown, false)]
    [InlineData(VkPageUp, false)]
    [InlineData(VkPageDown, false)]
    [InlineData(VkHome, false)]
    [InlineData(VkEnd, false)]
    [InlineData(VkLeft, false)]
    [InlineData(VkRight, false)]
    [InlineData(VkUp, true)]
    [InlineData(VkDown, true)]
    [InlineData(VkPageUp, true)]
    [InlineData(VkPageDown, true)]
    [InlineData(VkHome, true)]
    [InlineData(VkEnd, true)]
    [InlineData(VkLeft, true)]
    [InlineData(VkRight, true)]
    public void AScrollKey_OnAControlInTheContent_DoesNotScroll(int keyCode, bool onButton)
    {
        using var clock = new SmoothScrollerClock();
        var rig = Wire();
        // Scrolled off both origins, so a key in either direction would have room to move. The horizontal scroll comes
        // after the focus move, which brings the control (at x 0) into view on both axes, and goes straight to
        // ScrollByKey because OnKeyDown now refuses it while the control holds focus.
        Control focused = onButton ? rig.Button : rig.Check;
        rig.Router.SetFocus(focused, focusVisible: true);
        clock.Advance(2_000);
        rig.Viewer.ScrollByKey(VkRight);
        clock.Advance(2_000);
        int scrollX = rig.Viewer.ScrollX;
        int scrollY = rig.Viewer.ScrollY;
        Assert.True(scrollX > 0 && scrollY > 0);

        rig.Router.HandleKeyDown(keyCode);
        clock.Advance(2_000);

        Assert.Equal(scrollY, rig.Viewer.ScrollY);
        Assert.Equal(scrollX, rig.Viewer.ScrollX);
        Assert.Same(focused, rig.Router.FocusedControl);
    }

    [Theory]
    [InlineData(VkDown)]
    [InlineData(VkPageDown)]
    [InlineData(VkEnd)]
    public void AScrollKey_OnTheFocusedViewer_StillScrolls(int keyCode)
    {
        using var clock = new SmoothScrollerClock();
        var rig = Wire();
        rig.Router.SetFocus(rig.Viewer, focusVisible: true);

        Assert.True(rig.Router.HandleKeyDown(keyCode));
        clock.Advance(2_000);

        Assert.True(rig.Viewer.ScrollY > 0);
    }

    [Theory]
    [InlineData(VkRight)]
    [InlineData(VkLeft)]
    public void AHorizontalKey_OnTheFocusedViewer_StillScrolls(int keyCode)
    {
        using var clock = new SmoothScrollerClock();
        var rig = Wire();
        rig.Router.SetFocus(rig.Viewer, focusVisible: true);
        rig.Router.HandleKeyDown(VkRight);
        rig.Router.HandleKeyDown(VkRight);
        clock.Advance(2_000);
        int before = rig.Viewer.ScrollX;

        Assert.True(rig.Router.HandleKeyDown(keyCode));
        clock.Advance(2_000);

        Assert.NotEqual(before, rig.Viewer.ScrollX);
    }

    [Theory]
    [InlineData(VkHome)]
    [InlineData(VkUp)]
    [InlineData(VkPageUp)]
    public void AnUpwardKey_OnTheFocusedViewer_StillScrollsBack(int keyCode)
    {
        using var clock = new SmoothScrollerClock();
        var rig = Wire();
        rig.Router.SetFocus(rig.Viewer, focusVisible: true);
        rig.Router.HandleKeyDown(VkEnd);
        clock.Advance(2_000);
        int before = rig.Viewer.ScrollY;

        Assert.True(rig.Router.HandleKeyDown(keyCode));
        clock.Advance(2_000);

        Assert.True(rig.Viewer.ScrollY < before);
    }

    [Fact]
    public void PageDown_OnATreeMeasuredToItsContent_StillPagesTheHost()
    {
        using var clock = new SmoothScrollerClock();
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var tree = new TreeView { MeasureToContent = true };
        for (int i = 0; i < 100; i++)
            tree.Nodes.Add(new TreeNode { Text = $"Node {i}" });
        tree.RefreshNodes();
        var viewer = new ScrollViewer { Width = 200, Height = 150 };
        viewer.Add(tree);
        window.Add(viewer);
        window.SimulateHandleCreatedForTest();
        viewer.ArrangeOverride(new Rectangle(0, 0, 200, 150));
        router.SetFocus(tree, focusVisible: true);

        Assert.True(router.HandleKeyDown(VkPageDown));
        clock.Advance(2_000);

        Assert.True(viewer.ScrollY > 0);
        int paged = viewer.ScrollY;
        Assert.True(router.HandleKeyDown(VkPageUp));
        clock.Advance(2_000);
        Assert.True(viewer.ScrollY < paged);
    }
}
