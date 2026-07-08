namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CheckBoxRadioTransitionTests
{
    public CheckBoxRadioTransitionTests() => ThemeManager.Initialize();

    [Fact]
    public void CheckBox_CheckTransition_EasesInAndOut()
    {
        var cb = new CheckBox();

        cb.BeginCheckAnimForTests(true); // target checked, progress starts at 0
        Assert.Equal(0.0, cb.CheckProgressForTests);
        cb.TickForTests();
        Assert.InRange(cb.CheckProgressForTests, 0.01, 0.99); // eased partway, not snapped
        for (int i = 0; i < 60; i++)
            cb.TickForTests();
        Assert.Equal(1.0, cb.CheckProgressForTests, 2); // settles fully checked

        cb.BeginCheckAnimForTests(false); // uncheck — progress starts at 1
        Assert.Equal(1.0, cb.CheckProgressForTests);
        cb.TickForTests();
        Assert.InRange(cb.CheckProgressForTests, 0.01, 0.99);
        for (int i = 0; i < 60; i++)
            cb.TickForTests();
        Assert.Equal(0.0, cb.CheckProgressForTests, 2);
    }

    [Fact]
    public void CheckBox_InitialChecked_SnapsWithoutAnimation()
    {
        var cb = new CheckBox { IsChecked = true };
        Assert.Equal(1.0, cb.CheckProgressForTests); // initial value snaps, never animates from 0
    }

    [Fact]
    public void CheckBox_Checked_RendersFullCheckmark_UncheckedRendersNone()
    {
        var checkd = new CheckBox { IsChecked = true };
        RenderTo(checkd, out var checkedCtx);
        Assert.Equal(2, checkedCtx.Rects.Count(r => r.Op == "DrawLine")); // the V, both segments

        var empty = new CheckBox();
        RenderTo(empty, out var emptyCtx);
        Assert.DoesNotContain(emptyCtx.Rects, r => r.Op == "DrawLine");
    }

    private static void RenderTo(CheckBox cb, out RecordingDrawingContext ctx)
    {
        cb.IsVisualNode = true;
        cb.ArrangeOverride(new Rectangle(0, 0, 24, 24));
        ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cb, ctx, 24, 24);
    }

    [Fact]
    public void RadioButton_SelectTransition_EasesInAndOut()
    {
        var rb = new RadioButton();

        rb.BeginSelectAnimForTests(true);
        Assert.Equal(0.0, rb.SelectProgressForTests);
        rb.TickForTests();
        Assert.InRange(rb.SelectProgressForTests, 0.01, 0.99);
        for (int i = 0; i < 60; i++)
            rb.TickForTests();
        Assert.Equal(1.0, rb.SelectProgressForTests, 2);

        rb.BeginSelectAnimForTests(false);
        rb.TickForTests();
        Assert.InRange(rb.SelectProgressForTests, 0.01, 0.99);
        for (int i = 0; i < 60; i++)
            rb.TickForTests();
        Assert.Equal(0.0, rb.SelectProgressForTests, 2);
    }

    [Fact]
    public void RadioButton_DotGrowsWithProgress()
    {
        var rb = new RadioButton { IsSelected = true }; // snaps to selected
        rb.IsVisualNode = true;
        rb.ArrangeOverride(new Rectangle(0, 0, 24, 24));

        var dotColor = ThemeManager.Current.Primary.Foreground;
        var full = new RecordingDrawingContext();
        VisualTreeRenderer.Render(rb, full, 24, 24);
        var fullDot = Assert.Single(full.Rects, r => r.Op == "FillEllipse" && r.Color == dotColor);
        Assert.InRange(fullDot.W, rb.InnerDotDiameter - 0.5f, rb.InnerDotDiameter + 0.5f); // full dot when selected

        // Mid-transition: half progress -> half-diameter dot.
        rb.BeginSelectAnimForTests(true);
        for (int i = 0; i < 60; i++)
            rb.TickForTests();
        // settled to 1 again; drive a fresh half-way state
        rb.BeginSelectAnimForTests(true);
        rb.TickForTests(); // ~0.25
        var partial = new RecordingDrawingContext();
        VisualTreeRenderer.Render(rb, partial, 24, 24);
        var partialDot = Assert.Single(partial.Rects, r => r.Op == "FillEllipse" && r.Color == dotColor);
        Assert.True(partialDot.W < fullDot.W, "growing dot is smaller than the full dot mid-transition");
    }
}
