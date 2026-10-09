namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 3.4 (SF-2): Steps adopts the §2 current-item marker recipe — the current step stops
/// being a solid accent disc. design-system.md §2 / docs/win32ui/design/status.md "Steps".
/// </summary>
[Collection("ThemeManager")]
public class StepsMarkerRecipeTests
{
    public StepsMarkerRecipeTests() => ThemeManager.Initialize();

    // Three-step control with CurrentStep = 1: index 0 is done, index 1 is current, index 2 is
    // todo — one paint call exercises the full three-state matrix plus both connector segments.
    private static Steps MakeSteps() => new() { Labels = ["One", "Two", "Three"], CurrentStep = 1 };

    [Fact]
    public void DoneStep_PaintsSolidPrimaryDisc_WithCheckGlyph_NumberRemoved()
    {
        var steps = MakeSteps();
        var ctx = new RecordingDrawingContext();
        steps.OnPaintContent(ctx, new Rectangle(0, 0, 400, 60));

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.Primary.Base);
        Assert.Equal(2, ctx.Rects.Count(r => r.Op == "DrawLine" && r.Color == tokens.Primary.Foreground));
        Assert.DoesNotContain(ctx.Texts, t => t.Text == "1");
    }

    [Fact]
    public void CurrentStep_PaintsSurfaceRaisedFill_PrimaryBorder_PrimaryNumber()
    {
        var steps = MakeSteps();
        var ctx = new RecordingDrawingContext();
        steps.OnPaintContent(ctx, new Rectangle(0, 0, 400, 60));

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.SurfaceRaised);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == tokens.Primary.Base && r.Thickness == 1f);
        Assert.Contains(ctx.Texts, t => t.Text == "2" && t.Color == tokens.Primary.Base && t.FontStyle == 1);
    }

    [Fact]
    public void TodoStep_PaintsTransparentDisc_BorderStroke_MutedNumber()
    {
        var steps = MakeSteps();
        var ctx = new RecordingDrawingContext();
        steps.OnPaintContent(ctx, new Rectangle(0, 0, 400, 60));

        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == tokens.Border && r.Thickness == 1f);
        Assert.Contains(ctx.Texts, t => t.Text == "3" && t.Color == tokens.ForegroundMuted && t.FontStyle == 0);

        // Only the done + current discs paint a fill; the todo disc's interior stays transparent.
        Assert.Equal(2, ctx.Rects.Count(r => r.Op == "FillRoundedRect"));
    }

    [Fact]
    public void NoDiscBorder_IsThickerThanOnePixel()
    {
        var steps = MakeSteps();
        var ctx = new RecordingDrawingContext();
        steps.OnPaintContent(ctx, new Rectangle(0, 0, 400, 60));

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Thickness > 1f);
    }

    [Fact]
    public void Connectors_AreOnePixelHairlines_InsetBySpacingSm_SplitAtCurrentIndex()
    {
        var steps = MakeSteps();
        var ctx = new RecordingDrawingContext();
        steps.OnPaintContent(ctx, new Rectangle(0, 0, 400, 60));

        var tokens = ThemeManager.Current;

        // Layout replicated from Steps.OnPaintContent: circleSize=28, labelOverhang=30.
        const int circleSize = 28;
        const int labelOverhang = 30;
        int trackLeft = 0 + labelOverhang;
        int trackWidth = 400 - labelOverhang * 2;
        int gap = (trackWidth - circleSize * 3) / 2;
        int cx0 = trackLeft;
        int cx1 = trackLeft + (circleSize + gap);
        int cy = 0 + (60 - circleSize) / 2 - 12;
        float expectedY = cy + circleSize / 2f;
        int inset = tokens.SpacingSm;
        float expectedWidth = gap - inset * 2;

        // Connector 0→1 (outbound from the done disc): Primary, inset SpacingSm off each edge.
        Assert.Contains(
            ctx.Rects,
            r =>
                r.Op == "FillRectangle"
                && r.Color == tokens.Primary.Base
                && r.H == 1f
                && r.X == cx0 + circleSize + inset
                && r.W == expectedWidth
                && r.Y == expectedY
        );

        // Connector 1→2 (outbound from the current disc, not yet completed): Border.
        Assert.Contains(
            ctx.Rects,
            r =>
                r.Op == "FillRectangle"
                && r.Color == tokens.Border
                && r.H == 1f
                && r.X == cx1 + circleSize + inset
                && r.W == expectedWidth
        );

        // The old 2px connector bar must be gone.
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.H == 2f);
    }
}
