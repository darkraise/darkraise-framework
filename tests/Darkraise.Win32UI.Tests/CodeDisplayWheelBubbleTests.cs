namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// A dialog body that nests a code editor (Edit Info's full descriptions) must still scroll when the wheel
/// is over that editor and the editor has nothing to scroll.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayWheelBubbleTests
{
    public CodeDisplayWheelBubbleTests() => ThemeManager.Initialize();

    // Mirrors Window.HandleRetainedMouseWheel, as ListBoxWheelRoutingTests does: hit-test for the deepest
    // control, then walk up calling IScrollable.HandleScroll until one consumes the wheel.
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

    private static (ScrollViewer Viewer, CodeDisplay Editor) Build(string code)
    {
        var editor = new CodeDisplay
        {
            Code = code,
            ShowLineNumbers = false,
            Width = 300,
            Height = 110,
        };
        var column = new Panel { Layout = new StackLayout(Orientation.Vertical, 0), Width = 300 };
        column.Add(editor);
        column.Add(new Panel { Width = 300, Height = 1000 });
        var viewer = new ScrollViewer { Width = 300, Height = 400 };
        viewer.Add(column);
        viewer.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(viewer);
        viewer.ArrangeOverride(new Rectangle(0, 0, 300, 400));
        return (viewer, editor);
    }

    [Fact]
    public void WheelOverAnEditorWithNothingToScroll_ScrollsTheViewer()
    {
        using var clock = new SmoothScrollerClock();
        var (viewer, _) = Build("one\ntwo");

        Assert.Same(viewer, RouteWheel(viewer, 50, 40, -NativeConstants.WHEEL_DELTA));
    }

    [Fact]
    public void WheelOverAnEditorThatCanScroll_StaysInTheEditor()
    {
        using var clock = new SmoothScrollerClock();
        var (viewer, editor) = Build(string.Join("\n", Enumerable.Range(1, 60).Select(i => $"line {i}")));

        Assert.Same(editor, RouteWheel(viewer, 50, 40, -NativeConstants.WHEEL_DELTA));
    }
}
