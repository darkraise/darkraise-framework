namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class WholeWindowInvalidationTests
{
    public WholeWindowInvalidationTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class TranslatingPanel : Panel
    {
        internal override ChildRenderTransform? GetChildRenderTransform() => new(1f, 1f, 5f, 0f);
    }

    private sealed class WholeWindowPanel : Panel
    {
        protected override bool InvalidatesWholeWindow => true;
    }

    private static (Window Window, ContainerControl Panel, Label Label) LabelIn(ContainerControl? container = null)
    {
        var window = WindowTreeFixture.Create();
        var panel = container ?? new Panel();
        window.Add(panel);
        var label = new Label { Text = "label" };
        panel.Add(label);
        (panel.X, panel.Y, panel.Width, panel.Height) = (10, 10, 400, 300);
        (label.X, label.Y, label.Width, label.Height) = (100, 50, 80, 20);
        window.TakePendingInvalidation();
        return (window, panel, label);
    }

    [Theory]
    [InlineData("x")]
    [InlineData("width")]
    [InlineData("visible without layout")]
    [InlineData("visible")]
    [InlineData("insert")]
    [InlineData("remove")]
    [InlineData("detach")]
    public void A2_paths_that_move_or_reveal_pixels_mark_the_whole_window(string path)
    {
        var (window, panel, label) = LabelIn();

        switch (path)
        {
            case "x":
                label.X = 120;
                break;
            case "width":
                label.Width = 90;
                break;
            case "visible without layout":
                label.SetVisibleWithoutLayout(false);
                break;
            case "visible":
                label.Visible = false;
                break;
            case "insert":
                panel.Insert(0, new Label());
                break;
            case "remove":
                panel.Remove(label);
                break;
            default:
                panel.Detach(label);
                break;
        }

        Assert.True(window.PendingWholeWindowForTest);
    }

    [Theory]
    [InlineData("transition")]
    [InlineData("toast")]
    [InlineData("child transform")]
    [InlineData("opt-out")]
    [InlineData("child of opt-out")]
    public void A2_effect_space_and_the_opt_out_mark_the_whole_window(string row)
    {
        ContainerControl container = row switch
        {
            "transition" => new Transition(),
            "toast" => (Toast)Activator.CreateInstance(typeof(Toast), nonPublic: true)!,
            "child transform" => new TranslatingPanel(),
            _ => new WholeWindowPanel(),
        };
        var (window, panel, label) = LabelIn(container);
        Control target = row == "opt-out" ? panel : label;

        target.Invalidate();

        Assert.True(window.PendingWholeWindowForTest);
        Assert.Null(window.PendingDirtyForTest);
        Assert.True(target.LastInvalidationForHostTest?.WholeWindow);
    }

    [Theory]
    [InlineData("layout")]
    [InlineData("theme")]
    [InlineData("zoom")]
    public void A6_layout_theme_and_zoom_mark_the_whole_window_without_a_handle(string path)
    {
        var window = WindowTreeFixture.Create();
        window.TakePendingInvalidation();

        switch (path)
        {
            case "layout":
                window.PerformLayout();
                break;
            case "theme":
                window.OnThemeChanged();
                break;
            default:
                window.RequestZoom(1.25f);
                break;
        }

        Assert.True(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void A2_a_scroll_dirties_the_viewport_it_moves()
    {
        var window = WindowTreeFixture.Create();
        var viewer = new ScrollViewer();
        window.Add(viewer);
        for (int i = 0; i < 10; i++)
            viewer.Add(new Label { Width = 200, Height = 40 });
        (viewer.X, viewer.Y, viewer.Width, viewer.Height) = (100, 100, 200, 100);
        viewer.PerformLayout();
        window.TakePendingInvalidation();

        viewer.ScrollTo(60);

        Assert.Equal(new Rectangle(68, 68, 264, 164), window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
    }
}
