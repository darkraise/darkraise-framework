namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class AppBarTests
{
    public AppBarTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Render(AppBar bar, int w = 600, int h = 48)
    {
        bar.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(bar);
        bar.ArrangeOverride(new Rectangle(0, 0, w, h));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(bar, ctx, w, h);
        return ctx;
    }

    [Fact]
    public void Leading_WhenSet_IsHostedAsChild()
    {
        var bar = new AppBar();
        var leading = new Panel();
        bar.Leading = leading;
        Assert.Contains(leading, bar.Children);
    }

    [Fact]
    public void Trailing_WhenSet_IsHostedAsChild()
    {
        var bar = new AppBar();
        var trailing = new Panel();
        bar.Trailing = trailing;
        Assert.Contains(trailing, bar.Children);
    }

    [Fact]
    public void Slot_Reassign_ReplacesChild()
    {
        var bar = new AppBar();
        var a = new Panel();
        var b = new Panel();
        bar.Leading = a;
        bar.Leading = b;
        Assert.DoesNotContain(a, bar.Children);
        Assert.Contains(b, bar.Children);
        Assert.Single(bar.Children);
    }

    [Fact]
    public void Slot_SetNull_RemovesChild()
    {
        var bar = new AppBar();
        var leading = new Panel();
        bar.Leading = leading;
        bar.Leading = null;
        Assert.DoesNotContain(leading, bar.Children);
        Assert.Empty(bar.Children);
    }

    [Fact]
    public void Leading_ArrangedAtLeftInset()
    {
        var bar = new AppBar();
        var leading = new Panel { Width = 24, Height = 24 };
        bar.Leading = leading;
        Render(bar);
        Assert.Equal(ThemeManager.Current.SpacingMd, leading.X);
    }

    [Fact]
    public void Trailing_ArrangedAtRightEdge()
    {
        var bar = new AppBar();
        var trailing = new Panel { Width = 80, Height = 24 };
        bar.Trailing = trailing;
        Render(bar);
        Assert.True(trailing.X + trailing.Width <= 600 - ThemeManager.Current.SpacingMd);
        Assert.True(trailing.X > 300);
    }

    [Fact]
    public void Center_ArrangedNearBarCenter()
    {
        var bar = new AppBar();
        var center = new Panel { Width = 100, Height = 24 };
        bar.Center = center;
        Render(bar);
        Assert.True(Math.Abs((center.X + center.Width / 2) - 300) <= 1);
    }

    [Fact]
    public void MeasureOverride_DefaultsTo48High()
    {
        Assert.Equal(48, new AppBar().MeasureOverride(new Size(600, 200)).Height);
    }

    [Fact]
    public void BoxStyle_HasBottomHairline()
    {
        var bar = new AppBar();
        Assert.Equal(new BorderThickness(0, 0, 0, 1), bar.CurrentBoxStyle.BorderThickness);
        Assert.NotNull(bar.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void Title_WhenSet_IsDrawn()
    {
        var bar = new AppBar { Title = "Dashboard" };
        var ctx = Render(bar);
        Assert.Contains(ctx.Texts, t => t.Text == "Dashboard");
    }

    [Fact]
    public void Subtitle_DrawnBelowTitle_InMutedColour()
    {
        var bar = new AppBar { Title = "Dashboard", Subtitle = "Overview" };
        var ctx = Render(bar);
        var title = Assert.Single(ctx.Texts, t => t.Text == "Dashboard");
        var subtitle = Assert.Single(ctx.Texts, t => t.Text == "Overview");
        Assert.True(subtitle.Y > title.Y);
        Assert.Equal(ThemeManager.Current.ForegroundMuted, subtitle.Color);
    }

    [Fact]
    public void Title_ClearsLeadingAndTrailing()
    {
        var bar = new AppBar { Title = "Dashboard" };
        var leading = new Panel { Width = 24, Height = 24 };
        var trailing = new Panel { Width = 80, Height = 24 };
        bar.Leading = leading;
        bar.Trailing = trailing;
        var ctx = Render(bar);
        var title = Assert.Single(ctx.Texts, t => t.Text == "Dashboard");
        Assert.True(title.X > leading.X + leading.Width);
        Assert.True(title.X + title.W <= trailing.X);
    }

    [Fact]
    public void Center_ClampedAwayFromTrailing()
    {
        // A wide trailing must push the center left rather than let them overlap.
        var bar = new AppBar();
        var center = new Panel { Width = 200, Height = 24 };
        var trailing = new Panel { Width = 400, Height = 24 };
        bar.Center = center;
        bar.Trailing = trailing;
        Render(bar);
        Assert.True(
            center.X + center.Width <= trailing.X,
            $"center right {center.X + center.Width} must stay left of trailing at {trailing.X}"
        );
    }

    [Fact]
    public void MeasureOverride_HonorsExplicitSize()
    {
        var bar = new AppBar { Width = 500, Height = 64 };
        var size = bar.MeasureOverride(new Size(600, 200));
        Assert.Equal(500, size.Width);
        Assert.Equal(64, size.Height);
    }

    [Fact]
    public void Slots_ZeroMeasuredChild_FallBackToSquare()
    {
        // An unmeasured slot control (a bare Panel measures to 0) stays a visible square rather
        // than collapsing; Leading and Trailing must treat it identically.
        var bar = new AppBar();
        var leading = new Panel();
        var trailing = new Panel();
        bar.Leading = leading;
        bar.Trailing = trailing;
        Render(bar);
        Assert.Equal(48, leading.Width);
        Assert.Equal(leading.Width, trailing.Width);
    }

    // ── Hug honesty (§13.1, Task 6.6): guard-only fill-type width ──

    [Fact]
    public void Unbounded_FallsBackToFiniteDefaultWidth()
    {
        var bar = new AppBar();
        var size = bar.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.Equal(360, size.Width); // AppBar.DefaultWidth
    }

    [Fact]
    public void Bounded_ReportsAvailableWidth()
    {
        var bar = new AppBar();
        Assert.Equal(600, bar.MeasureOverride(new Size(600, 200)).Width);
    }
}
