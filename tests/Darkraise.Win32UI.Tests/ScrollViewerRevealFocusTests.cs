namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>Keyboard focus that lands on a control scrolled out of view brings it into view.</summary>
[Collection("ThemeManager")]
public class ScrollViewerRevealFocusTests
{
    private const int RowHeight = 40;
    private const int ViewHeight = 150;

    public ScrollViewerRevealFocusTests() => ThemeManager.Initialize();

    private static (InputRouter Router, ScrollViewer Viewer, Button[] Rows) Hosted()
    {
        var rows = Enumerable.Range(0, 10).Select(i => new Button { Text = $"Row {i}", Height = RowHeight }).ToArray();
        var stack = new Panel { Layout = new StackLayout(Orientation.Vertical, 0) };
        foreach (var row in rows)
            stack.Add(row);
        var viewer = new ScrollViewer { Width = 200, Height = ViewHeight };
        viewer.Add(stack);
        var window = new Window { IsVisualNode = true };
        window.Add(viewer);
        ContainerControl.PropagateVisualMode(window);
        viewer.ArrangeOverride(new Rectangle(0, 0, 200, ViewHeight));
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return (router, viewer, rows);
    }

    [Fact]
    public void KeyboardFocusBelowTheView_ScrollsItsBottomIntoView()
    {
        var (router, viewer, rows) = Hosted();

        router.SetFocus(rows[8], focusVisible: true);

        Assert.Equal(9 * RowHeight - ViewHeight, viewer.ScrollY);
    }

    [Fact]
    public void KeyboardFocusAboveTheView_ScrollsItsTopIntoView()
    {
        var (router, viewer, rows) = Hosted();
        viewer.ScrollTo(200);

        router.SetFocus(rows[1], focusVisible: true);

        Assert.Equal(RowHeight, viewer.ScrollY);
    }

    [Fact]
    public void KeyboardFocusAlreadyInView_DoesNotScroll()
    {
        var (router, viewer, rows) = Hosted();
        viewer.ScrollTo(30);

        router.SetFocus(rows[2], focusVisible: true);

        Assert.Equal(30, viewer.ScrollY);
    }

    [Fact]
    public void MouseFocus_DoesNotScroll()
    {
        var (router, viewer, rows) = Hosted();

        router.SetFocus(rows[8]);

        Assert.Equal(0, viewer.ScrollY);
    }
}
