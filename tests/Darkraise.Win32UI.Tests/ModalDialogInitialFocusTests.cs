namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ModalDialogInitialFocusTests
{
    public ModalDialogInitialFocusTests() => ThemeManager.Initialize();

    private static (ModalDialog Dialog, InputRouter Router) Open(Control body)
    {
        var dialog = new ModalDialog { Title = "Edit", Content = body };
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(dialog);
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;
        return (dialog, router);
    }

    private static ScrollViewer ScrollingBody(params Control[] children)
    {
        var column = new StackPanel();
        foreach (var child in children)
            column.Add(child);
        var viewer = new ScrollViewer { Height = 120 };
        viewer.Add(column);
        return viewer;
    }

    [Fact]
    public void ScrollingBody_FocusesTheFirstControlInsideIt_NotTheViewport()
    {
        var first = new Button { Text = "First" };
        var viewer = ScrollingBody(first, new Panel { Height = 600 });

        var (_, router) = Open(viewer);

        Assert.True(viewer.Focusable); // the body overflows, so its viewport is a tab stop of its own
        Assert.Same(first, router.FocusedControl);
    }

    [Fact]
    public void ScrollingBody_WithNothingElseToFocus_FocusesTheViewport()
    {
        var viewer = ScrollingBody(new Panel { Height = 600 });

        var (_, router) = Open(viewer);

        Assert.True(viewer.Focusable);
        Assert.Same(viewer, router.FocusedControl);
    }
}
