namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

file static class ScrollbarFadeMath
{
    // §6 hover fade (not a §7 overlay exit): 90ms in / 140ms out, entrance-family curve both
    // directions (design decision recorded in Task 5.2a — CL-23).
    public static float FadeInMs => ThemeManager.Current.MotionMicroMs;

    public static float FadeOutMs => ThemeManager.Current.HoverOutMs;

    public static float Eased(float t) => Easing.Entrance(t);
}

[Collection("ThemeManager")]
public class ScrollbarPainterTests
{
    public ScrollbarPainterTests() => ThemeManager.Initialize();

    // Full-width lane: 14 wide, right edge at X = 100.
    private static readonly Rectangle Track = new(86, 0, 14, 200);

    [Fact]
    public void ThumbLength_ScalesWithViewportRatio_AndClampsToMinimum()
    {
        // Stepper buttons reserve a 14px square at each end, so the thumb's
        // travel track is 200 - 28 = 172 long: 172 * 200/400 = 86.
        var p = new ScrollbarPainter();
        Assert.Equal(86, p.ThumbRect(Track, 0, 400, 200).Height);
        Assert.Equal(20, p.ThumbRect(Track, 0, 10000, 200).Height);
    }

    [Fact]
    public void ThumbRect_IdleIsThin_HoverExpands_AtTrailingEdge()
    {
        using var clock = new ScrollbarFadeClock();
        var p = new ScrollbarPainter();
        var idle = p.ThumbRect(Track, 0, 400, 200);
        Assert.Equal(4, idle.Width);
        Assert.Equal(86 + 5, idle.X); // centred: track.X + (14-4)/2

        p.UpdateHover(Track, 95, 50);
        clock.Advance(1_000); // settle the hover fade
        var hovered = p.ThumbRect(Track, 0, 400, 200);
        Assert.Equal(8, hovered.Width);
        Assert.Equal(86 + 3, hovered.X); // centred: track.X + (14-8)/2
    }

    [Fact]
    public void HoverFade_AnimatesThicknessAndSettles()
    {
        using var clock = new ScrollbarFadeClock();
        var p = new ScrollbarPainter();
        Assert.False(p.IsAnimating);
        Assert.Equal(4, p.ThumbRect(Track, 0, 400, 200).Width);

        p.UpdateHover(Track, 95, 50);
        Assert.True(p.IsAnimating);
        Assert.Equal(4, p.ThumbRect(Track, 0, 400, 200).Width); // t=0: fade starts at idle

        // Fade-in is 90ms (Tokens.MotionMicroMs) on the shared §7 Entrance curve.
        clock.Advance(24);
        Assert.True(p.IsAnimating);
        int expectedMidWidth = (int)MathF.Round(4 + 4 * ScrollbarFadeMath.Eased(24f / ScrollbarFadeMath.FadeInMs));
        Assert.Equal(expectedMidWidth, p.ThumbRect(Track, 0, 400, 200).Width);

        clock.Advance(1_000);
        Assert.False(p.IsAnimating);
        Assert.Equal(8, p.ThumbRect(Track, 0, 400, 200).Width);
    }

    [Fact]
    public void HoverFade_ReversalResumesFromCurrentProgress()
    {
        using var clock = new ScrollbarFadeClock();
        var p = new ScrollbarPainter();
        p.UpdateHover(Track, 95, 50);
        clock.Advance(24); // mid fade-in: progress = Eased(24/90)
        float progressAtReversal = ScrollbarFadeMath.Eased(24f / ScrollbarFadeMath.FadeInMs);
        int widthAtReversal = (int)MathF.Round(4 + 4 * progressAtReversal);

        p.ClearHover();
        Assert.True(p.IsAnimating);
        Assert.Equal(widthAtReversal, p.ThumbRect(Track, 0, 400, 200).Width); // resumes, no snap

        // 24ms into the reverse (140ms) fade-out, resuming from progressAtReversal toward 0.
        clock.Advance(24);
        float resumed = progressAtReversal * (1f - ScrollbarFadeMath.Eased(24f / ScrollbarFadeMath.FadeOutMs));
        int expectedWidth = (int)MathF.Round(4 + 4 * resumed);
        Assert.Equal(expectedWidth, p.ThumbRect(Track, 0, 400, 200).Width);

        clock.Advance(1_000);
        Assert.False(p.IsAnimating);
        Assert.Equal(4, p.ThumbRect(Track, 0, 400, 200).Width);
    }

    [Fact]
    public void TrackChrome_FadesAlphaWithProgress()
    {
        using var clock = new ScrollbarFadeClock();
        var p = new ScrollbarPainter();
        p.UpdateHover(Track, 95, 50);

        clock.Advance(24); // mid-fade: progress 0.488
        // Surface3, not Surface2: the hover track sits on SurfaceOverlay-family hosts (dropdown/menu
        // scrollbars), where Surface2 collides low-contrast against SurfaceOverlay (§M #8).
        var surface3 = ThemeManager.Current.Surface3;
        var mid = new RecordingDrawingContext();
        p.Paint(mid, Track, 0, 400, 200, ThemeManager.Current);
        var midPanel = Assert.Single(
            mid.Rects,
            r => r.Op == "FillRectangle" && r.X == 86 && r.W == 14 && r.H == 200 && SameRgb(r.Color, surface3)
        );
        Assert.InRange((int)midPanel.Color.A, 1, surface3.A - 1);

        clock.Advance(1_000); // settled: full-alpha track panel
        var full = new RecordingDrawingContext();
        p.Paint(full, Track, 0, 400, 200, ThemeManager.Current);
        var fullPanel = Assert.Single(
            full.Rects,
            r => r.Op == "FillRectangle" && r.X == 86 && r.W == 14 && r.H == 200 && SameRgb(r.Color, surface3)
        );
        Assert.Equal(surface3.A, fullPanel.Color.A);
    }

    [Fact]
    public void ThumbRect_PositionTracksOffset()
    {
        // Travel starts below the top stepper (Y=14) and ends at 14 + (172-86) = 100.
        var p = new ScrollbarPainter();
        Assert.Equal(14, p.ThumbRect(Track, 0, 400, 200).Y);
        Assert.Equal(100, p.ThumbRect(Track, 200, 400, 200).Y);
    }

    [Fact]
    public void BeginDrag_OnThumb_KeepsOffset_AndDragToMovesProportionally()
    {
        var p = new ScrollbarPainter();
        int? start = p.BeginDrag(Track, 95, 14, 0, 400, 200); // y=14 = thumb top, just below the stepper
        Assert.Equal(0, start);
        Assert.True(p.IsDragging);
        // travel = 172 - 86 = 86, ratio = 200/86; +50px mouse -> (int)(50 * 2.3255..) = 116
        Assert.Equal(116, p.DragTo(Track, 95, 64, 400, 200));
        p.EndDrag();
        Assert.False(p.IsDragging);
    }

    [Fact]
    public void BeginDrag_OnTrack_CentersThumbOnClick()
    {
        // Click at y=150 centers the thumb: (150 - 14 - 86/2) * 200/86 = 216 -> clamped to maxScroll 200.
        var p = new ScrollbarPainter();
        int? jumped = p.BeginDrag(Track, 95, 150, 0, 400, 200);
        Assert.Equal(200, jumped);
    }

    [Fact]
    public void BeginDrag_OutsideStripOrWithoutOverflow_ReturnsNull()
    {
        var p = new ScrollbarPainter();
        Assert.Null(p.BeginDrag(Track, 50, 50, 0, 400, 200));
        Assert.Null(p.BeginDrag(Track, 95, 50, 0, 100, 200));
    }

    [Fact]
    public void Paint_SkipsWhenContentFits_AndUsesAccentBlend()
    {
        var p = new ScrollbarPainter();
        var ctx = new RecordingDrawingContext();
        p.Paint(ctx, Track, 0, 100, 200, ThemeManager.Current);
        Assert.Empty(ctx.Rects);

        p.Paint(ctx, Track, 0, 400, 200, ThemeManager.Current);
        var thumb = Assert.Single(ctx.Rects);
        var expected = Color.Lerp(ThemeManager.Current.ForegroundMuted, ThemeManager.Current.Primary.Base, 0.30f);
        Assert.Equal(expected.R, thumb.Color.R);
        Assert.Equal(expected.G, thumb.Color.G);
        Assert.Equal(expected.B, thumb.Color.B);
        Assert.Equal(150, thumb.Color.A);
    }

    [Fact]
    public void Horizontal_OrientationMirrorsGeometry()
    {
        var track = new Rectangle(0, 86, 200, 14);
        var p = new ScrollbarPainter(horizontal: true);
        var thumb = p.ThumbRect(track, 0, 400, 200);
        Assert.Equal(86, thumb.Width); // button-inset track: 172 * 200/400
        Assert.Equal(4, thumb.Height);
        Assert.Equal(14, thumb.X); // starts after the left stepper
        Assert.Equal(86 + 5, thumb.Y); // centred in the lane
    }

    [Fact]
    public void ButtonClick_StepsWithoutStartingADrag()
    {
        // Stepper zones are 14px squares: decrement y < 14, increment y >= 186.
        var p = new ScrollbarPainter();
        Assert.Equal(48, p.BeginDrag(Track, 95, 195, 0, 400, 200)); // increment stepper
        Assert.False(p.IsDragging);
        Assert.Equal(52, p.BeginDrag(Track, 95, 5, 100, 400, 200)); // decrement stepper
        Assert.False(p.IsDragging);
        Assert.Equal(0, p.BeginDrag(Track, 95, 5, 10, 400, 200)); // clamps at the top
    }

    [Fact]
    public void HoveredBar_PaintsTrackPanelAndSteppers()
    {
        using var clock = new ScrollbarFadeClock();
        var p = new ScrollbarPainter();
        p.UpdateHover(Track, 95, 5); // over the decrement stepper
        clock.Advance(1_000); // settle the hover fade
        var ctx = new RecordingDrawingContext();
        p.Paint(ctx, Track, 0, 400, 200, ThemeManager.Current);

        // Track panel is Surface3 (§M #8); the hovered stepper paints SubtleHoverFill on top of it
        // (§M #2 follow-up) instead of a second flat Surface3 fill, which used to collide exactly with
        // the panel underneath and made the hovered stepper vanish.
        var surface3 = ThemeManager.Current.Surface3;
        var subtleHoverFill = ThemeManager.Current.SubtleHoverFill;
        Assert.Contains(
            ctx.Rects,
            r => r.Op == "FillRectangle" && r.X == 86 && r.W == 14 && r.H == 200 && SameRgb(r.Color, surface3)
        ); // track panel
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Y == 0 && r.H == 14 && SameRgb(r.Color, subtleHoverFill)); // hovered stepper background
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.Y == 0 && r.H == 14 && SameRgb(r.Color, surface3));
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W == 8); // widened thumb
    }

    [Fact]
    public void IdleBar_PaintsNoTrackChrome()
    {
        var p = new ScrollbarPainter();
        var ctx = new RecordingDrawingContext();
        p.Paint(ctx, Track, 0, 400, 200, ThemeManager.Current);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle");
    }

    private static bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

    [Fact]
    public void DegenerateTrack_ShorterThanMinThumb_IsInertAndClamped()
    {
        var track = new Rectangle(86, 0, 14, 12); // shorter than MinThumbLength
        var p = new ScrollbarPainter();
        var thumb = p.ThumbRect(track, 50, 400, 12);
        Assert.Equal(0, thumb.Y - track.Y); // pos clamped, no negative overhang
        Assert.Null(p.BeginDrag(track, 95, 6, 50, 400, 12)); // non-draggable
    }
}
