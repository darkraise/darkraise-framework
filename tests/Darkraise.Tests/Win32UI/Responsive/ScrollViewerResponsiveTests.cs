namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ScrollViewerResponsiveTests
{
    public ScrollViewerResponsiveTests() => ThemeManager.Initialize();

    private static Panel Ruled(int threshold)
    {
        var p = new Panel
        {
            IsVisualNode = true,
            Visible = false,
            Height = 30,
        };
        p.AddResponsiveRule(ResponsiveProperty.Visible, threshold, true);
        return p;
    }

    /// <summary>
    /// The ruled control is a DIRECT child of the ScrollViewer. An intervening Panel would be a
    /// query container in its own right, sitting at viewport-minus-strip — a legitimately different
    /// width, and not what this fixture is measuring.
    /// </summary>
    private static ScrollViewer Filled(Panel ruled, out Panel content)
    {
        var sv = new ScrollViewer { IsVisualNode = true };
        sv.Add(ruled);
        // Tall filler forces a vertical scrollbar, which is what narrows the second measure pass.
        content = new Panel { IsVisualNode = true, Height = 4000 };
        sv.Add(content);
        return sv;
    }

    [Fact]
    public void ContentResolvesAgainstViewportWidth()
    {
        var ruled = Ruled(768);
        var sv = Filled(ruled, out _);

        sv.ArrangeOverride(new Rectangle(0, 0, 900, 400));

        Assert.True(ruled.Visible);
    }

    [Fact]
    public void NarrowViewportKeepsContentHidden()
    {
        var ruled = Ruled(768);
        var sv = Filled(ruled, out _);

        sv.ArrangeOverride(new Rectangle(0, 0, 500, 400));

        Assert.False(ruled.Visible);
    }

    /// <summary>
    /// ScrollViewer measures twice — once at viewport width, once at viewport minus the scrollbar
    /// strip. A threshold falling inside that window must not flip between the passes, or the
    /// classic CSS scrollbar oscillation reappears: hide, content fits, no bar, full width, show.
    /// </summary>
    [Fact]
    public void BreakpointInsideScrollbarStripDoesNotFlip()
    {
        var ruled = Ruled(890); // just under the 900 viewport, inside the strip window
        var sv = Filled(ruled, out _);

        sv.ArrangeOverride(new Rectangle(0, 0, 900, 400));
        bool first = ruled.Visible;
        sv.ArrangeOverride(new Rectangle(0, 0, 900, 400));

        Assert.Equal(first, ruled.Visible); // stable across passes
        Assert.True(ruled.Visible); // resolved against the viewport, not viewport-minus-strip
    }

    [Fact]
    public void ScrollViewerBecomesAQueryContainer()
    {
        var ruled = Ruled(768);
        var sv = Filled(ruled, out _);

        sv.ArrangeOverride(new Rectangle(0, 0, 900, 400));

        Assert.True(sv.IsQueryContainerForTest());
    }

    [Fact]
    public void AppShellIsAQueryContainerByDefault()
    {
        Assert.True(new AppShell().IsExplicitQueryContainer);
    }
}
