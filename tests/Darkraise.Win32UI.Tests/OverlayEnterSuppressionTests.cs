namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Charting;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

// An overlay plays ONE composited enter transition over its whole surface. Content that arms its own
// entrance animation on first paint/arrange must snap instead, or the overlay reads as its parts
// arriving separately. State-driven and continuous motion is out of scope and must keep running.
[Collection("ThemeManager")]
public class OverlayEnterSuppressionTests
{
    public OverlayEnterSuppressionTests() => ThemeManager.Initialize();

    private const int RootW = 400;
    private const int RootH = 300;

    // Mirrors the hosting shape the other overlay tests use: a Surface-bearing Panel root holding the
    // dialog, opened before layout so the card gets bounds. A real FrameScheduler is wired in because
    // the entrance animations under test take a headless shortcut when none exists — without it the
    // suppression assertions would pass whether or not the suppression is implemented.
    private static ModalDialog HostInDialog(Control content, float enterProgress)
    {
        var window = new Window { Width = RootW, Height = RootH };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));

        var dialog = new ModalDialog { Title = "Host" };
        dialog.Add(content);

        var root = new Panel { Surface = SurfaceLevel.Background };
        root.Add(dialog);
        root.IsVisualNode = true;
        root.OwnerWindow = window;
        ContainerControl.PropagateVisualMode(root);
        dialog.IsOpen = true;
        dialog.SetAnimProgressForTests(enterProgress);
        root.ArrangeOverride(new Rectangle(0, 0, RootW, RootH));
        return dialog;
    }

    [Fact]
    public void ControlInsideEnteringDialog_SeesAncestorEntering()
    {
        var chip = new TagChip("alpha");
        HostInDialog(chip, enterProgress: 0.4f);

        Assert.True(chip.IsInsideEnteringOverlay());
    }

    [Fact]
    public void ControlInsideSettledDialog_DoesNotSeeAncestorEntering()
    {
        var chip = new TagChip("alpha");
        HostInDialog(chip, enterProgress: 1f);

        Assert.False(chip.IsInsideEnteringOverlay());
    }

    [Fact]
    public void ControlWithNoOverlayAncestor_DoesNotSeeAncestorEntering()
    {
        var chip = new TagChip("alpha");
        var root = new Panel { Surface = SurfaceLevel.Background };
        root.Add(chip);
        root.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(root);
        root.ArrangeOverride(new Rectangle(0, 0, RootW, RootH));

        Assert.False(chip.IsInsideEnteringOverlay());
    }

    // The chip arms its enter fade at construction and fires it on first arrange. Arranged as part of
    // an opening dialog it must settle opaque instead of running its own fade under the dialog's.
    [Fact]
    public void TagChip_ArrangedInsideEnteringDialog_SettlesWithoutAnimating()
    {
        var chip = new TagChip("alpha");
        HostInDialog(chip, enterProgress: 0.4f);

        Assert.False(chip.IsAnimatingForTest);
        Assert.Equal(1f, chip.OpacityForTest);
    }

    // The control case that proves the assertion above discriminates: the same chip in a settled
    // dialog, with the same scheduler available, DOES run its fade.
    [Fact]
    public void TagChip_ArrangedInsideSettledDialog_RunsItsEnterFade()
    {
        var chip = new TagChip("alpha");
        HostInDialog(chip, enterProgress: 1f);

        Assert.True(chip.IsAnimatingForTest);
        Assert.Equal(0f, chip.OpacityForTest); // fade starts from transparent
    }

    // Chart arms its build sweep at first paint with data; inside an opening overlay it must show the
    // settled shape and let the container do the animating.
    [Fact]
    public void Chart_FirstPaintInsideEnteringDialog_SnapsInsteadOfSweeping()
    {
        var chart = PaintChartInDialog(enterProgress: 0.4f);

        Assert.True(chart.HasAnimatedEnterForTests); // the arm was consumed...
        Assert.False(chart.IsAnimatingForTests); // ...but settled rather than started
    }

    // The control case proving the assertion above discriminates: same chart, same scheduler, settled
    // dialog — the sweep runs.
    [Fact]
    public void Chart_FirstPaintInsideSettledDialog_RunsItsEnterSweep()
    {
        var chart = PaintChartInDialog(enterProgress: 1f);

        Assert.True(chart.IsAnimatingForTests);
    }

    private static Chart PaintChartInDialog(float enterProgress)
    {
        var chart = new Chart
        {
            Width = 200,
            Height = 120,
            Labels = ["A", "B", "C"],
        };
        chart.AddSeries(new ChartSeries("one", [10, 20, 30]));
        HostInDialog(chart, enterProgress);
        VisualTreeRenderer.Render(chart, new RecordingDrawingContext(), 200, 120);
        return chart;
    }
}

// The framework's single hairline recipe: one colour rule, one pixel-centre snap. A 1px D2D stroke is
// centred on its coordinate, so an integer axis splits it across two pixel rows and reads as 2px.
[Collection("ThemeManager")]
public class DividerHairlineTests
{
    public DividerHairlineTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext DrawHorizontal(float y)
    {
        var ctx = new RecordingDrawingContext();
        ThemeRenderer.Instance.DrawDivider(ctx, 0, y, 100, y);
        return ctx;
    }

    [Theory]
    [InlineData(10f, 10.5f)] // integer -> nudged to the pixel centre
    [InlineData(10.5f, 10.5f)] // already centred -> untouched
    [InlineData(10.2f, 10.5f)] // fractional -> snapped to the same centre
    public void HorizontalDivider_SnapsToPixelCentre(float y, float expected)
    {
        var line = Assert.Single(DrawHorizontal(y).Rects, r => r.Op == "DrawLine");
        Assert.Equal(expected, line.Y, 3);
    }

    [Fact]
    public void VerticalDivider_SnapsConstantAxisOnly()
    {
        var ctx = new RecordingDrawingContext();
        ThemeRenderer.Instance.DrawDivider(ctx, 20, 5, 20, 50);

        var line = Assert.Single(ctx.Rects, r => r.Op == "DrawLine");
        Assert.Equal(20.5f, line.X, 3); // constant axis snapped
        Assert.Equal(5f, line.Y, 3); // extent untouched
        Assert.Equal(45f, line.H, 3);
    }

    [Fact]
    public void Divider_AlwaysStrokesBorder()
    {
        var ctx = new RecordingDrawingContext();
        ThemeRenderer.Instance.DrawDivider(ctx, 0, 10, 100, 10);

        Assert.Equal(ThemeManager.Current.Border, Assert.Single(ctx.Rects, r => r.Op == "DrawLine").Color);
    }
}
