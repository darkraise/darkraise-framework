namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

internal sealed class BlurProbe : Control
{
    public BlurProbe() => UsesBoxModel = true;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) =>
        ctx.FillRoundedRectBackdropBlur(0, 0, Width, Height, new CornerRadius(0, 0, 0, 0), 8f, Color.Transparent);
}

internal static class PaintDiagnosticsFixture
{
    internal static (Window Window, Label Label, BlurProbe? Probe) Create(bool withProbe)
    {
        var window = WindowTreeFixture.Create();
        var label = new Label { Text = "label" };
        window.Add(label);
        (label.X, label.Y, label.Width, label.Height) = (20, 20, 80, 20);
        BlurProbe? probe = null;
        if (withProbe)
        {
            probe = new BlurProbe();
            window.Add(probe);
            (probe.X, probe.Y, probe.Width, probe.Height) = (300, 300, 100, 100);
        }
        window.TakePendingInvalidation();
        return (window, label, probe);
    }
}

[Collection("ThemeManager")]
public class PaintDiagnosticsTests
{
    public PaintDiagnosticsTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    [Fact]
    public void A2_after_a_paint_that_drew_a_backdrop_blur_every_invalidation_is_whole_window()
    {
        var (window, label, probe) = PaintDiagnosticsFixture.Create(withProbe: true);

        window.RenderRegionForTest(new RecordingDrawingContext(), 800, 600, null);
        Assert.True(window.LastPaintDrewBlur);
        label.Invalidate();
        Assert.True(window.PendingWholeWindowForTest);
        Assert.Null(window.PendingDirtyForTest);

        window.Remove(probe!);
        window.RenderRegionForTest(new RecordingDrawingContext(), 800, 600, null);
        window.TakePendingInvalidation();
        Assert.False(window.LastPaintDrewBlur);
        label.Invalidate();
        Assert.False(window.PendingWholeWindowForTest);
        Assert.Equal(new Rectangle(0, 0, 132, 72), window.PendingDirtyForTest);
    }

    [Fact]
    public void A2_a_partial_paint_that_meets_a_blur_escalates()
    {
        var (window, _, _) = PaintDiagnosticsFixture.Create(withProbe: true);
        Assert.False(window.LastPaintDrewBlur);

        window.RenderRegionForTest(new RecordingDrawingContext(), 800, 600, new Rectangle(290, 290, 50, 50));

        Assert.Equal(1, window.PaintCounters.BlurEscalations);
        Assert.True(window.PendingWholeWindowForTest);
    }

    [Theory]
    [InlineData(true, true, "pending")]
    [InlineData(true, false, "pending")]
    [InlineData(false, false, "content-invalid")]
    [InlineData(false, true, "covers-client")]
    public void WholePaintCauseOf_names_the_first_reason_that_holds(bool pendingWhole, bool contentValid, string expected)
    {
        Assert.Equal(expected, Window.WholePaintCauseOf(pendingWhole, contentValid));
    }
}

[Collection(PartialRepaintSwitchesCollection.Name)]
public class PaintDiagnosticsSwitchTests
{
    public PaintDiagnosticsSwitchTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static int LastDrawSequence(RecordingDrawingContext ctx) =>
        ctx
            .Rects.Select(r => r.Sequence)
            .Concat(ctx.Texts.Select(t => t.Sequence))
            .Concat(ctx.Shadows.Select(s => s.Sequence))
            .Concat(ctx.Images.Select(i => i.Sequence))
            .Concat(ctx.Gradients.Select(g => g.Sequence))
            .DefaultIfEmpty(-1)
            .Max();

    private sealed class NestedRenderPanel : Panel
    {
        protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) =>
            VisualTreeRenderer.Render(new Panel { Width = 10, Height = 10 }, ctx, 10, 10);
    }

    [Fact]
    public void a_nested_render_keeps_the_outer_frames_culled_count()
    {
        var window = WindowTreeFixture.Create();
        var outside = new Panel { BackgroundColor = new Color(10, 20, 30) };
        var nested = new NestedRenderPanel();
        window.Add(outside);
        window.Add(nested);
        (outside.X, outside.Y, outside.Width, outside.Height) = (500, 500, 40, 40);
        (nested.X, nested.Y, nested.Width, nested.Height) = (10, 10, 40, 40);
        window.TakePendingInvalidation();

        window.RenderRegionForTest(new RecordingDrawingContext(), 800, 600, new Rectangle(0, 0, 100, 100));

        Assert.Equal(1, VisualTreeRenderer.CulledNodeCountForTest);
    }

    [Fact]
    public void the_counters_report_partial_and_whole_paints()
    {
        bool saved = PartialRepaint.OutlineDirty;
        try
        {
            PartialRepaint.OutlineDirty = true;
            var (window, _, _) = PaintDiagnosticsFixture.Create(withProbe: false);
            int culled = 0;

            var whole = new RecordingDrawingContext();
            window.RenderRegionForTest(whole, 800, 600, null);
            culled += VisualTreeRenderer.CulledNodeCountForTest;

            var first = new RecordingDrawingContext();
            var firstDirty = new Rectangle(0, 0, 100, 50);
            window.RenderRegionForTest(first, 800, 600, firstDirty);
            culled += VisualTreeRenderer.CulledNodeCountForTest;

            var second = new RecordingDrawingContext();
            var secondDirty = new Rectangle(200, 200, 30, 30);
            window.RenderRegionForTest(second, 800, 600, secondDirty);
            culled += VisualTreeRenderer.CulledNodeCountForTest;

            var counters = window.PaintCounters;
            Assert.Equal(2, counters.PartialPaints);
            Assert.Equal(1, counters.WholePaints);
            Assert.Equal(1, counters.WholePaintsByCause["pending"]);
            Assert.Equal(0, counters.BlurEscalations);
            Assert.False(window.PendingWholeWindowForTest);
            Assert.Equal(480000L + 5000 + 900, counters.PaintedArea);
            Assert.Equal(480000L, counters.ClientArea);
            Assert.Equal(culled, counters.CulledNodes);

            var accent = ThemeManager.Current.Primary.Base;
            Assert.DoesNotContain(whole.Rects, r => r.Op == "DrawRectangle" && r.Color == accent);
            foreach (var (ctx, dirty) in new[] { (first, firstDirty), (second, secondDirty) })
            {
                var outline = Assert.Single(
                    ctx.Rects,
                    r => r.Op == "DrawRectangle" && (r.X, r.Y, r.W, r.H) == (dirty.X, dirty.Y, dirty.Width, dirty.Height)
                );
                Assert.Equal(LastDrawSequence(ctx), outline.Sequence);
            }
            Assert.Contains(first.Texts, t => t.Text == "label");
            Assert.True(first.Texts.Max(t => t.Sequence) < LastDrawSequence(first));
            Assert.Empty(second.Texts);
        }
        finally
        {
            PartialRepaint.OutlineDirty = saved;
        }
    }
}
