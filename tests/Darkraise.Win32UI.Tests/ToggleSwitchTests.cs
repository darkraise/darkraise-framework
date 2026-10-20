namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ToggleSwitchTests
{
    public ToggleSwitchTests() => ThemeManager.Initialize();

    private static Panel HostedSwitch(out ToggleSwitch toggle) => HostedSwitch(ControlSize.Md, out toggle);

    private static Panel HostedSwitch(ControlSize size, out ToggleSwitch toggle)
    {
        toggle = new ToggleSwitch { Size = size };
        var host = new Panel();
        host.Add(toggle);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 200, 60));
        return host;
    }

    private static List<RecordingDrawingContext.RecordedRect> RenderRects(Panel host)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(host, ctx, 200, 60);
        return ctx.Rects;
    }

    // ── A-22: full track/border/thumb matrix (off/on × rest/hover/pressed) ──

    [Fact]
    public void Track_Off_Rest_SurfaceSunken_WithBorder()
    {
        var host = HostedSwitch(out _);
        var t = ThemeManager.Current;
        var rects = RenderRects(host);

        Assert.Equal(t.SurfaceSunken, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
        Assert.Equal(t.Border, Assert.Single(rects, r => r.Op == "DrawRoundedRect").Color);
    }

    // The off-track RESTS at SurfaceSunken, so §3.1's "one visible step above its host surface"
    // has to clear the TRACK, not just the page the switch sits on — hence
    // HoverStepFor(HostSurface, restFill: Sunken), whose effective rung is max(host, Sunken) = 1
    // on a base host. A Surface1 hover would sit 1.017:1 above the Sunken track in light mode
    // (SurfaceStyles.DeriveSunken lerps Background→Surface1 at 0.75): no visible feedback.

    [Fact]
    public void Track_Off_Hover_Surface2_WithBorderHover()
    {
        var host = HostedSwitch(out var toggle);
        toggle.OnMouseMove(5, 8); // inside the 44px switch column
        var t = ThemeManager.Current;
        var rects = RenderRects(host);

        Assert.Equal(t.Surface2, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
        Assert.Equal(t.BorderHover, Assert.Single(rects, r => r.Op == "DrawRoundedRect").Color);
    }

    [Fact]
    public void Track_Off_Pressed_Surface3()
    {
        var host = HostedSwitch(out var toggle);
        toggle.OnMouseMove(5, 8); // press always follows hover with a mouse
        toggle.IsPressed = true; // the InputRouter sets this between down and up
        toggle.OnMouseDown(MouseButton.Left, 5, 8); // arms _pressInSwitch (gates IsSwitchPressed)
        var rects = RenderRects(host);

        Assert.Equal(ThemeManager.Current.Surface3, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
    }

    [Fact]
    public void Track_On_Rest_PrimaryBase_NoBorder()
    {
        var host = HostedSwitch(out var toggle);
        toggle.IsOn = true;
        var rects = RenderRects(host);

        Assert.Equal(ThemeManager.Current.Primary.Base, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
        Assert.DoesNotContain(rects, r => r.Op == "DrawRoundedRect"); // the accent fill IS the edge
    }

    [Fact]
    public void Track_On_Hover_PrimaryHover()
    {
        var host = HostedSwitch(out var toggle);
        toggle.IsOn = true;
        toggle.OnMouseMove(5, 8);
        var rects = RenderRects(host);

        Assert.Equal(ThemeManager.Current.Primary.Hover, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
    }

    [Fact]
    public void Track_On_Pressed_PrimaryPressed()
    {
        var host = HostedSwitch(out var toggle);
        toggle.IsOn = true;
        toggle.OnMouseMove(5, 8);
        toggle.IsPressed = true;
        toggle.OnMouseDown(MouseButton.Left, 5, 8);
        var rects = RenderRects(host);

        Assert.Equal(ThemeManager.Current.Primary.Pressed, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
    }

    [Fact]
    public void Thumb_Off_ForegroundMuted_NotFullForeground()
    {
        var host = HostedSwitch(out _);
        var rects = RenderRects(host);
        Assert.Equal(ThemeManager.Current.ForegroundMuted, Assert.Single(rects, r => r.Op == "FillEllipse").Color);
    }

    [Fact]
    public void Thumb_On_PrimaryForeground()
    {
        var host = HostedSwitch(out var toggle);
        toggle.IsOn = true;
        var rects = RenderRects(host);
        Assert.Equal(ThemeManager.Current.Primary.Foreground, Assert.Single(rects, r => r.Op == "FillEllipse").Color);
    }

    [Fact]
    public void PressOutsideSwitchColumn_DoesNotShowPressedTrackColor()
    {
        // A drag started on the trailing label area must not depress the track — matches the
        // existing click-gate semantics (see Click_OutsideSwitchArea_DoesNotToggle below).
        var host = HostedSwitch(out var toggle);
        toggle.IsOn = true;
        toggle.IsPressed = true;
        toggle.OnMouseDown(MouseButton.Left, 150, 8); // outside the 44px switch column
        var rects = RenderRects(host);

        Assert.Equal(ThemeManager.Current.Primary.Base, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
    }

    [Fact]
    public void OffStateBorder_IsPixelSnapped()
    {
        // D2D notes (actions.md): the 1px off-state track border is pixel-snapped so it renders
        // crisp instead of straddling two rows — coordinates land on a half-pixel centerline.
        var host = HostedSwitch(out _);
        var border = Assert.Single(RenderRects(host), r => r.Op == "DrawRoundedRect");
        Assert.Equal(0.5f, border.X % 1f, 3);
        Assert.Equal(0.5f, border.Y % 1f, 3);
    }

    [Fact]
    public void Click_ChangesTrackColor_Standalone()
    {
        var toggle = new ToggleSwitch();
        var host = new Panel();
        host.Add(toggle);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 200, 60));

        var before = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, before, 200, 60);
        var trackBefore = Assert.Single(before.Rects, r => r.Op == "FillRoundedRect");

        toggle.OnMouseDown(MouseButton.Left, 5, 8); // press on the switch
        toggle.OnClick();
        Assert.True(toggle.IsOn);

        var after = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, after, 200, 60);
        var trackAfter = Assert.Single(after.Rects, r => r.Op == "FillRoundedRect");

        Assert.Equal(ThemeManager.Current.Primary.Base, trackAfter.Color);
        Assert.NotEqual(trackBefore.Color, trackAfter.Color);
    }

    [Fact]
    public void Click_WithoutFrameScheduler_ThumbStillMoves()
    {
        // A scheduler-less host (popover content, no OwnerWindow): the thumb
        // cannot animate, so it must snap to the new position instead of
        // freezing at the old one.
        var toggle = new ToggleSwitch();
        var host = new Panel();
        host.Add(toggle);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 200, 60));

        var before = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, before, 200, 60);
        var thumbBefore = Assert.Single(before.Rects, r => r.Op == "FillEllipse");

        toggle.OnMouseDown(MouseButton.Left, 5, 8); // press on the switch
        toggle.OnClick(); // off -> on

        var on = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, on, 200, 60);
        var thumbOn = Assert.Single(on.Rects, r => r.Op == "FillEllipse");
        Assert.True(thumbOn.X > thumbBefore.X, $"thumb should move right when toggled on (was {thumbBefore.X}, now {thumbOn.X})");

        toggle.OnMouseDown(MouseButton.Left, 5, 8); // press on the switch
        toggle.OnClick(); // on -> off again (the _animating latch must not block this)

        var off = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, off, 200, 60);
        var thumbOff = Assert.Single(off.Rects, r => r.Op == "FillEllipse");
        Assert.Equal(thumbBefore.X, thumbOff.X);
    }

    [Fact]
    public void Click_OutsideSwitchArea_DoesNotToggle()
    {
        var toggle = new ToggleSwitch();

        // A press in the dead-zone to the right of the 44px switch (e.g. a stretched control or its
        // label area) must not toggle.
        toggle.OnMouseDown(MouseButton.Left, 150, 8);
        toggle.OnClick();
        Assert.False(toggle.IsOn);

        // A press on the switch column does toggle.
        toggle.OnMouseDown(MouseButton.Left, 6, 8);
        toggle.OnClick();
        Assert.True(toggle.IsOn);
    }

    // ── Tempo + track crossfade (Task 5.4, M-31): actions.md:274-276 — thumb X and track color now
    // share one elapsed-ms Movement-eased progress, both 150ms in EITHER direction (no exit asymmetry
    // for the switch). ──

    [Fact]
    public void ThumbTransition_SettlesAt150ms_NotBefore_EitherDirection()
    {
        var toggle = new ToggleSwitch();
        toggle.BeginThumbAnimForTests(true);

        toggle.TickForTests(149f);
        Assert.True(toggle.ThumbProgressForTests < 1.0, "150ms tempo must not settle at 149ms");
        toggle.TickForTests(1f); // total 150ms
        Assert.Equal(1.0, toggle.ThumbProgressForTests, 3);

        toggle.BeginThumbAnimForTests(false);
        toggle.TickForTests(149f);
        Assert.True(toggle.ThumbProgressForTests > 0.0, "150ms tempo must not settle at 149ms on the reverse leg either");
        toggle.TickForTests(1f); // total 150ms
        Assert.Equal(0.0, toggle.ThumbProgressForTests, 3);
    }

    [Fact]
    public void ThumbTransition_ProducesSameProgress_AtDifferentFrameCadences()
    {
        var eightMs = new ToggleSwitch();
        eightMs.BeginThumbAnimForTests(true);
        var sixteenMs = new ToggleSwitch();
        sixteenMs.BeginThumbAnimForTests(true);

        for (int i = 0; i < 10; i++)
            eightMs.TickForTests(8f); // 80ms total
        for (int i = 0; i < 5; i++)
            sixteenMs.TickForTests(16f); // 80ms total

        Assert.Equal(sixteenMs.ThumbProgressForTests, eightMs.ThumbProgressForTests, 3);

        for (int i = 0; i < 10; i++)
            eightMs.TickForTests(8f); // total 160ms -> past the 150ms duration
        for (int i = 0; i < 5; i++)
            sixteenMs.TickForTests(16f); // total 160ms

        Assert.Equal(1.0, eightMs.ThumbProgressForTests, 3);
        Assert.Equal(1.0, sixteenMs.ThumbProgressForTests, 3);
    }

    [Fact]
    public void ThumbTransition_MidFlightReversal_ResumesFromCurrentProgress_NoJump()
    {
        var toggle = new ToggleSwitch();
        toggle.BeginThumbAnimForTests(true);
        toggle.TickForTests(50f);
        double midProgress = toggle.ThumbProgressForTests;
        Assert.InRange(midProgress, 0.01, 0.99);

        toggle.IsOn = false; // reverse mid-flight via the real setter
        Assert.Equal(midProgress, toggle.ThumbProgressForTests, 6);

        toggle.TickForTests(1f);
        Assert.True(toggle.ThumbProgressForTests < midProgress, "progress must now move back toward 0, not continue up");
    }

    [Fact]
    public void TrackColor_AtHalfProgress_IsStrictlyBetweenOffAndOnColors()
    {
        var host = HostedSwitch(out var toggle);
        var off = ThemeManager.Current.SurfaceSunken;
        var on = ThemeManager.Current.Primary.Base;

        toggle.SetThumbProgressForTest(0.5f);
        var trackColor = Assert.Single(RenderRects(host), r => r.Op == "FillRoundedRect").Color;

        Assert.NotEqual(off, trackColor);
        Assert.NotEqual(on, trackColor);
        Assert.InRange(trackColor.R, (byte)Math.Min(off.R, on.R), (byte)Math.Max(off.R, on.R));
        Assert.InRange(trackColor.G, (byte)Math.Min(off.G, on.G), (byte)Math.Max(off.G, on.G));
        Assert.InRange(trackColor.B, (byte)Math.Min(off.B, on.B), (byte)Math.Max(off.B, on.B));
    }

    // ── Registration + reduced motion (Task 5.3 seam, M-27 clamp) ──

    private static Window WireWindow()
    {
        var window = new Window { Width = 200, Height = 60 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    [Fact]
    public void Animating_IsRegistered_AndUnregistersOnceSettled()
    {
        var toggle = new ToggleSwitch { IsVisualNode = true };
        var window = WireWindow();
        toggle.OwnerWindow = window;
        toggle.ArrangeOverride(new Rectangle(0, 0, 200, 60)); // first layout: initializes, no animation yet

        toggle.IsOn = true; // real setter -> StartAnimation -> registers with the live scheduler
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(toggle));

        var fx = (IFrameTickable)toggle;
        fx.OnFrameTick(160f); // past the 150ms duration
        Assert.Equal(1.0, toggle.ThumbProgressForTests, 3);
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(toggle), "a settled ToggleSwitch must stop ticking");
    }

    [Fact]
    public void ReducedMotion_SnapsOnNextTick_AndUnregistersImmediately()
    {
        var toggle = new ToggleSwitch { IsVisualNode = true };
        var window = WireWindow();
        toggle.OwnerWindow = window;
        toggle.ArrangeOverride(new Rectangle(0, 0, 200, 60));

        using var scope = new MotionSettingsScope(false);
        toggle.IsOn = true; // still registers -- the clamp lives in the tempo, not the registration gate
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(toggle));

        var fx = (IFrameTickable)toggle;
        fx.OnFrameTick(1f); // duration reads 0 under reduced motion -> settles on this very first tick
        Assert.Equal(1.0, toggle.ThumbProgressForTests, 3);
        Assert.False(
            window.FrameScheduler!.IsRegisteredContinuousForTest(toggle),
            "reduced motion must leave no lingering registration"
        );
    }

    // ── A-26: focus ring hugs the 44×24 track pill, never the whole control (label included) ──

    [Fact]
    public void FocusVisible_RingAndHalo_WrapTrackPillOnly()
    {
        var host = HostedSwitch(out var toggle);
        toggle.Label = "Notifications";
        toggle.IsFocusVisible = true;
        var rects = RenderRects(host);
        var t = ThemeManager.Current;

        // actions.md: "§6 ring + halo drawn around the track only, following the pill radius" —
        // the 1px BorderFocus ring wraps the 44×24 track rect, not the labeled control box.
        var inner = Assert.Single(rects, r => r.Op == "DrawRoundedRect" && r.Color.Equals(t.BorderFocus));
        Assert.Equal(44f, inner.W, 1f);
        Assert.Equal(24f, inner.H, 1f);

        // §6 halo: FocusHaloWidth stroke at FocusHaloAlpha, outside the track bounds (offset 2/side).
        var haloColor = t.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha));
        var halo = Assert.Single(rects, r => r.Op == "DrawRoundedRect" && r.Color.Equals(haloColor));
        Assert.Equal(ThemeTokens.FocusHaloWidth, halo.Thickness, 0.01f);
        Assert.Equal(48f, halo.W, 1f);
        Assert.Equal(28f, halo.H, 1f);
    }

    [Fact]
    public void NotFocusVisible_NoRingOps()
    {
        var host = HostedSwitch(out var toggle);
        var rects = RenderRects(host);
        var t = ThemeManager.Current;
        Assert.DoesNotContain(rects, r => r.Color.Equals(t.BorderFocus));
    }

    // ── T-5.3: the ToggleSwitch size ramp — Sm/Md/Lg per-size track/thumb resolution via
    // SizeMetrics(), the identical recipe to CheckBoxSizeRampTests (T-2.1) and RadioButton's
    // ramp (T-5.2). Md must reproduce the pre-ramp ToggleSwitch exactly (44x24 track, 18px
    // thumb, 3px margin). Unlike CheckBox/RadioButton, ALL FOUR consumers must track the ramp
    // here: the hit gate (InSwitchArea), the manually painted focus ring, the track/thumb
    // paint, and MeasureOverride — so this file also pins the hit gate and the focus ring,
    // not just paint/measure. The label stays FontSizeMd at every step (no font ramp).

    [Fact]
    public void Default_Size_IsMd() => Assert.Equal(ControlSize.Md, new ToggleSwitch().Size);

    [Fact]
    public void Md_TrackWidth_Is44_ByteForByte() => Assert.Equal(44, new ToggleSwitch().TrackWidth);

    [Fact]
    public void Md_TrackHeight_Is24_ByteForByte() => Assert.Equal(24, new ToggleSwitch().TrackHeight);

    [Theory]
    [InlineData(ControlSize.Sm, 36, 20, 14)]
    [InlineData(ControlSize.Md, 44, 24, 18)]
    [InlineData(ControlSize.Lg, 52, 28, 22)]
    public void PerSize_TrackAndThumb_MatchesRamp(ControlSize size, int trackWidth, int trackHeight, int thumbSize)
    {
        var host = HostedSwitch(size, out _);
        var rects = RenderRects(host);

        var track = Assert.Single(rects, r => r.Op == "FillRoundedRect");
        Assert.Equal(trackWidth, track.W, 0.01f);
        Assert.Equal(trackHeight, track.H, 0.01f);

        var thumb = Assert.Single(rects, r => r.Op == "FillEllipse");
        Assert.Equal(thumbSize, thumb.W, 0.01f);
        Assert.Equal(thumbSize, thumb.H, 0.01f);
    }

    [Fact]
    public void PerSize_TrackWidth_StrictlyIncreases()
    {
        var sm = new ToggleSwitch { Size = ControlSize.Sm }.TrackWidth;
        var md = new ToggleSwitch { Size = ControlSize.Md }.TrackWidth;
        var lg = new ToggleSwitch { Size = ControlSize.Lg }.TrackWidth;
        Assert.True(sm < md, $"{sm} !< {md}");
        Assert.True(md < lg, $"{md} !< {lg}");
    }

    // ── Hit gate: InSwitchArea must track the ramp, or a stretched Sm/Lg switch's click column
    // desyncs from the painted track (A-24's "interaction restricted to the switch graphic"). ──

    [Theory]
    [InlineData(ControlSize.Sm, 36)]
    [InlineData(ControlSize.Md, 44)]
    [InlineData(ControlSize.Lg, 52)]
    public void PerSize_HitGate_TracksTrackWidth(ControlSize size, int trackWidth)
    {
        var toggle = new ToggleSwitch { Size = size };

        // Just inside the track column -> toggles.
        toggle.OnMouseDown(MouseButton.Left, trackWidth - 1, 8);
        toggle.OnClick();
        Assert.True(toggle.IsOn, $"x={trackWidth - 1} should be inside the {size} switch column ({trackWidth}px)");

        // Just outside the track column -> the second click must not toggle back off.
        toggle.OnMouseDown(MouseButton.Left, trackWidth + 4, 8);
        toggle.OnClick();
        Assert.True(toggle.IsOn, $"x={trackWidth + 4} should be outside the {size} switch column and not toggle");
    }

    // ── Padding: the track paints at the content origin, so the hit gate must start there too ──

    [Fact]
    public void Padding_PressHitsThePaintedTrack_NotThePadding()
    {
        var toggle = new ToggleSwitch { Padding = new Padding(30, 6, 4, 6), BorderThickness = new BorderThickness(2f) };
        toggle.ArrangeOverride(new Rectangle(0, 0, 200, 50));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(toggle, ctx, 200, 50);

        var track = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W == toggle.TrackWidth);
        Assert.Equal(32f, track.X); // border 2 + Padding.Left 30
        int midY = (int)(track.Y + track.H / 2f);

        toggle.OnMouseDown(MouseButton.Left, 10, midY); // in the left padding, left of the painted track
        toggle.OnClick();
        Assert.False(toggle.IsOn);

        toggle.OnMouseDown(MouseButton.Left, (int)(track.X + track.W) - 2, midY); // the painted track's right end
        toggle.OnClick();
        Assert.True(toggle.IsOn);
    }

    [Fact]
    public void Padding_MeasureGrowsByTheInsets()
    {
        var plain = new ToggleSwitch { Label = "Notifications" }.MeasureOverride(new Size(400, 400));
        var padded = new ToggleSwitch
        {
            Label = "Notifications",
            Padding = new Padding(30, 6, 4, 6),
            BorderThickness = new BorderThickness(2f),
        }.MeasureOverride(new Size(400, 400));

        Assert.Equal(plain.Width + 38, padded.Width); // 30 + 4 + 2 * 2
        Assert.Equal(plain.Height + 16, padded.Height); // 6 + 6 + 2 * 2
    }

    [Fact]
    public void Padding_AnExplicitWidthAndHeightWinOverTheInsets()
    {
        var toggle = new ToggleSwitch
        {
            Label = "Notifications",
            Width = 120,
            Height = 40,
            Padding = new Padding(30, 6, 4, 6),
            BorderThickness = new BorderThickness(2f),
        };

        var measured = toggle.MeasureOverride(new Size(400, 400));

        Assert.Equal((120, 40), (measured.Width, measured.Height));
    }

    // ── Focus ring: must hug the ramped track, not the fixed 44x24 Md rect, at every size
    // (A-26 — "ring + halo drawn around the track only, following the pill radius"). ──

    [Theory]
    [InlineData(ControlSize.Sm, 36, 20)]
    [InlineData(ControlSize.Md, 44, 24)]
    [InlineData(ControlSize.Lg, 52, 28)]
    public void PerSize_FocusRing_TracksTrackDimensions(ControlSize size, int trackWidth, int trackHeight)
    {
        var host = HostedSwitch(size, out var toggle);
        toggle.IsFocusVisible = true;
        var rects = RenderRects(host);
        var t = ThemeManager.Current;

        var inner = Assert.Single(rects, r => r.Op == "DrawRoundedRect" && r.Color.Equals(t.BorderFocus));
        Assert.Equal(trackWidth, inner.W, 1f);
        Assert.Equal(trackHeight, inner.H, 1f);

        // §6 halo: FocusHaloWidth stroke at FocusHaloAlpha, outside the track bounds (offset 2/side) —
        // fixed regardless of Size, since the halo geometry comes from FocusRing.Default(Tokens), not
        // the track ramp.
        var haloColor = t.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha));
        var halo = Assert.Single(rects, r => r.Op == "DrawRoundedRect" && r.Color.Equals(haloColor));
        Assert.Equal(trackWidth + 4, halo.W, 1f);
        Assert.Equal(trackHeight + 4, halo.H, 1f);
    }

    // ── Measure/paint agreement: the same SizeMetrics() lookup drives both passes ──

    [Theory]
    [InlineData(ControlSize.Sm, 36)]
    [InlineData(ControlSize.Md, 44)]
    [InlineData(ControlSize.Lg, 52)]
    public void PerSize_Measure_NoLabel_MatchesTrackWidth(ControlSize size, int trackWidth)
    {
        var toggle = new ToggleSwitch { Size = size };
        var measured = toggle.MeasureOverride(new Size(400, 400));
        Assert.Equal(trackWidth, measured.Width);
    }

    [Theory]
    [InlineData(ControlSize.Sm, 36)]
    [InlineData(ControlSize.Md, 44)]
    [InlineData(ControlSize.Lg, 52)]
    public void PerSize_Measure_WithLabel_AddsTrackWidthPlusGap(ControlSize size, int trackWidth)
    {
        var toggle = new ToggleSwitch { Size = size, Label = "Notifications" };
        var measured = toggle.MeasureOverride(new Size(400, 400));
        var labelW = (int)ThemeRenderer.MeasureText("Notifications", ThemeManager.Current.FontSizeMd).Width;
        Assert.Equal(trackWidth + ThemeManager.Current.SpacingSm + labelW, measured.Width);
    }

    [Fact]
    public void Measure_WithLabel_TracksPaintGapUnderSpaciousDensity()
    {
        // OnPaintContent reads the label gap as Tokens.SpacingSm (see ox + TrackWidth +
        // Tokens.SpacingSm); MeasureOverride must read the exact same token, not a hardcoded literal
        // that happens to equal SpacingSm only at default density — otherwise Compact/Spacious
        // desyncs measure from paint. SpacingSm != 8 under Spacious (8 * 1.15 -> 9), so this only
        // holds if the two actually share the same lookup.
        try
        {
            ThemeManager.SetDensity(Density.Spacious);
            var toggle = new ToggleSwitch { Label = "Notifications" };
            var measured = toggle.MeasureOverride(new Size(400, 400));
            var labelW = (int)ThemeRenderer.MeasureText("Notifications", ThemeManager.Current.FontSizeMd).Width;
            Assert.NotEqual(8, ThemeManager.Current.SpacingSm); // sanity: density actually moved the token
            Assert.Equal(toggle.TrackWidth + ThemeManager.Current.SpacingSm + labelW, measured.Width);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    // ── Manual override beats the ramp at every Size (the existing sentinel mechanism) ──

    [Theory]
    [InlineData(ControlSize.Sm)]
    [InlineData(ControlSize.Md)]
    [InlineData(ControlSize.Lg)]
    public void ManualTrackWidth_WinsOverRamp(ControlSize size)
    {
        var toggle = new ToggleSwitch { Size = size, TrackWidth = 60 };
        Assert.Equal(60, toggle.TrackWidth);
    }

    [Theory]
    [InlineData(ControlSize.Sm)]
    [InlineData(ControlSize.Md)]
    [InlineData(ControlSize.Lg)]
    public void ManualTrackHeight_WinsOverRamp(ControlSize size)
    {
        var toggle = new ToggleSwitch { Size = size, TrackHeight = 34 };
        Assert.Equal(34, toggle.TrackHeight);
    }

    // ── Setter guard + change effect ──

    [Fact]
    public void Size_Setter_GuardedNoOpOnSameValue_AndTakesEffectOnChange()
    {
        var toggle = new ToggleSwitch();
        var mdWidth = toggle.MeasureOverride(new Size(400, 400)).Width;

        toggle.Size = ControlSize.Md; // same as current value — guarded no-op
        Assert.Equal(ControlSize.Md, toggle.Size);
        Assert.Equal(mdWidth, toggle.MeasureOverride(new Size(400, 400)).Width);

        toggle.Size = ControlSize.Lg; // real change — must be visible on the next measure pass
        Assert.Equal(ControlSize.Lg, toggle.Size);
        var lgWidth = toggle.MeasureOverride(new Size(400, 400)).Width;
        Assert.NotEqual(mdWidth, lgWidth);
    }

    // ── Builder chain sets Size ──

    [Fact]
    public void Builder_Size_SetsControlSize()
    {
        var toggle = Darkraise.Win32UI.Builder.View.ToggleSwitch().Size(ControlSize.Sm).Build();
        Assert.Equal(ControlSize.Sm, toggle.Size);
    }

    [Fact]
    public void Builder_Variant_SetsToggleSwitchVariant()
    {
        var toggle = Darkraise.Win32UI.Builder.View.ToggleSwitch().Variant(ToggleSwitchVariant.Outlined).Build();
        Assert.Equal(ToggleSwitchVariant.Outlined, toggle.Variant);
    }

    // ── T-5.4: style variants (Filled/Outlined). Filled reproduces the pre-variant recipe exactly —
    // the track fill itself carries ON. Outlined never fills the track with the accent; ON instead
    // reads through an accent stroke around the track plus an accent-filled thumb. That stroke/thumb
    // is the switch's sole ON-state colour-carrying mark on a neutral surface, so it is governed by
    // design-system.md §10's ≥3:1 UI-glyph floor (ContrastFloorTests' UiGlyphFloor convention, e.g.
    // ChartSlots1To4_ClearUiGlyphFloor_AgainstSurfaceRaised) — not the §3.4 on-color 2:1 rule, which
    // only covers a foreground painted on the accent's OWN solid fill (Filled's track), never
    // SurfaceSunken. A flat Primary.Base measured as low as 2.59:1 against SurfaceSunken in some
    // palettes (below 3:1), and Primary.Foreground as low as 1.01:1 (Dark/Sepia/Amber, invisible) — so
    // the stroke/thumb instead go through ColorHelper.EnsureContrast, which walks whichever
    // Base/Hover/Pressed ramp step is active toward black/white until the pair actually clears 3:1.
    // Measured minimums across all 12 palettes x 17 accents x 2 modes after the walk: Base 3.0020:1
    // (Light/Slate/Yellow), Hover 3.0018:1 (Light/Gray/Emerald), Pressed 3.0038:1 (Dark/Zinc/Indigo) —
    // all three ramp steps clear the floor everywhere. ──

    [Fact]
    public void Default_Variant_IsFilled() => Assert.Equal(ToggleSwitchVariant.Filled, new ToggleSwitch().Variant);

    [Fact]
    public void Filled_Variant_Off_Rest_MatchesPreVariantRecipe()
    {
        var host = HostedSwitch(out var toggle);
        toggle.Variant = ToggleSwitchVariant.Filled;
        var t = ThemeManager.Current;
        var rects = RenderRects(host);

        Assert.Equal(t.SurfaceSunken, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
        Assert.Equal(t.Border, Assert.Single(rects, r => r.Op == "DrawRoundedRect").Color);
        Assert.Equal(t.ForegroundMuted, Assert.Single(rects, r => r.Op == "FillEllipse").Color);
    }

    [Fact]
    public void Filled_Variant_On_Rest_MatchesPreVariantRecipe()
    {
        var host = HostedSwitch(out var toggle);
        toggle.Variant = ToggleSwitchVariant.Filled;
        toggle.IsOn = true;
        var t = ThemeManager.Current;
        var rects = RenderRects(host);

        Assert.Equal(t.Primary.Base, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
        Assert.DoesNotContain(rects, r => r.Op == "DrawRoundedRect"); // the accent fill IS the edge
        Assert.Equal(t.Primary.Foreground, Assert.Single(rects, r => r.Op == "FillEllipse").Color);
    }

    [Fact]
    public void Outlined_Off_Rest_TrackSurfaceSunken_NeutralBorder_MutedThumb()
    {
        var host = HostedSwitch(out var toggle);
        toggle.Variant = ToggleSwitchVariant.Outlined;
        var t = ThemeManager.Current;
        var rects = RenderRects(host);

        Assert.Equal(t.SurfaceSunken, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
        Assert.Equal(t.Border, Assert.Single(rects, r => r.Op == "DrawRoundedRect").Color);
        Assert.Equal(t.ForegroundMuted, Assert.Single(rects, r => r.Op == "FillEllipse").Color);
    }

    [Fact]
    public void Outlined_On_Rest_TrackStaysSurfaceSunken_AccentStroke_AccentThumb()
    {
        var host = HostedSwitch(out var toggle);
        toggle.Variant = ToggleSwitchVariant.Outlined;
        toggle.IsOn = true;
        var t = ThemeManager.Current;
        var rects = RenderRects(host);

        // The track never fills with the accent in Outlined — it stays the same Sunken well as OFF.
        Assert.Equal(t.SurfaceSunken, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
        var expectedAccent = ColorHelper.EnsureContrast(t.Primary.Base, t.SurfaceSunken, 3.0);
        Assert.Equal(expectedAccent, Assert.Single(rects, r => r.Op == "DrawRoundedRect").Color);
        Assert.Equal(expectedAccent, Assert.Single(rects, r => r.Op == "FillEllipse").Color);
    }

    // The four Outlined tests above all run at the DEFAULT theme, where EnsureContrast is an
    // identity (Primary.Base already clears 3:1 against SurfaceSunken there) — so they'd keep
    // passing even if OnPaintContent's EnsureContrast call were deleted entirely. Light/Yellow/Slate
    // is one of the combinations that actually needs the walk (confirmed against
    // OutlinedAccentStroke_ClearsUiGlyphFloor_AgainstSurfaceSunken below), so asserting the painted
    // colour differs from the raw ramp step here pins that OnPaintContent truly ROUTES through
    // EnsureContrast rather than painting Primary.Base directly.
    [Fact]
    public void Outlined_On_Rest_UnderAdjustingCombination_RoutesThroughEnsureContrast()
    {
        ThemeManager.Initialize(AppTheme.Light, AccentPreset.Yellow, SurfacePalette.Slate);
        var host = HostedSwitch(out var toggle);
        toggle.Variant = ToggleSwitchVariant.Outlined;
        toggle.IsOn = true;
        var t = ThemeManager.Current;
        var rects = RenderRects(host);

        var painted = Assert.Single(rects, r => r.Op == "DrawRoundedRect").Color;
        Assert.NotEqual(t.Primary.Base, painted);
        Assert.Equal(ColorHelper.EnsureContrast(t.Primary.Base, t.SurfaceSunken, 3.0), painted);

        double ratio = ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(painted), ColorHelper.GetLuminance(t.SurfaceSunken));
        Assert.True(ratio >= 3.0, $"painted Outlined stroke vs SurfaceSunken = {ratio:F4}:1 < 3.0:1 floor");
    }

    [Fact]
    public void Outlined_On_Hover_TrackLightensFromSunken_StrokeUsesPrimaryHover()
    {
        var host = HostedSwitch(out var toggle);
        toggle.Variant = ToggleSwitchVariant.Outlined;
        toggle.IsOn = true;
        toggle.OnMouseMove(5, 8);
        var t = ThemeManager.Current;
        var rects = RenderRects(host);

        Assert.Equal(t.Surface2, Assert.Single(rects, r => r.Op == "FillRoundedRect").Color);
        var expectedAccent = ColorHelper.EnsureContrast(t.Primary.Hover, t.SurfaceSunken, 3.0);
        Assert.Equal(expectedAccent, Assert.Single(rects, r => r.Op == "DrawRoundedRect").Color);
    }

    [Fact]
    public void Outlined_On_Pressed_StrokeUsesPrimaryPressed()
    {
        var host = HostedSwitch(out var toggle);
        toggle.Variant = ToggleSwitchVariant.Outlined;
        toggle.IsOn = true;
        toggle.OnMouseMove(5, 8); // press always follows hover with a mouse
        toggle.IsPressed = true;
        toggle.OnMouseDown(MouseButton.Left, 5, 8);
        var rects = RenderRects(host);
        var t = ThemeManager.Current;

        var expectedAccent = ColorHelper.EnsureContrast(t.Primary.Pressed, t.SurfaceSunken, 3.0);
        Assert.Equal(expectedAccent, Assert.Single(rects, r => r.Op == "DrawRoundedRect").Color);
    }

    [Fact]
    public void Outlined_OffStateBorder_IsPixelSnapped()
    {
        var host = HostedSwitch(out var toggle);
        toggle.Variant = ToggleSwitchVariant.Outlined;
        var border = Assert.Single(RenderRects(host), r => r.Op == "DrawRoundedRect");
        Assert.Equal(0.5f, border.X % 1f, 3);
        Assert.Equal(0.5f, border.Y % 1f, 3);
    }

    // Disabled dimming is a single opacity layer VisualTreeRenderer applies around the whole control
    // (ThemeTokens.DisabledOpacity) — OnPaintContent must not special-case Enabled, so the resolved
    // colors stay identical whether or not the switch is enabled; only the opacity push differs.
    [Fact]
    public void Outlined_Disabled_ColoursUnchanged_DimmingIsAnOpacityLayer()
    {
        var toggle = new ToggleSwitch
        {
            Variant = ToggleSwitchVariant.Outlined,
            IsOn = true,
            Enabled = false,
        };
        var host = new Panel();
        host.Add(toggle);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 200, 60));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(host, ctx, 200, 60);
        var t = ThemeManager.Current;

        Assert.Equal(t.SurfaceSunken, Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect").Color);
        var expectedAccent = ColorHelper.EnsureContrast(t.Primary.Base, t.SurfaceSunken, 3.0);
        Assert.Equal(expectedAccent, Assert.Single(ctx.Rects, r => r.Op == "DrawRoundedRect").Color);
        Assert.Equal(expectedAccent, Assert.Single(ctx.Rects, r => r.Op == "FillEllipse").Color);
        Assert.Contains(ctx.OpacityPushes, o => Math.Abs(o - ThemeTokens.DisabledOpacity) < 0.001f);
    }

    // ── T-5.4 contrast gate: the Outlined ON stroke/thumb color (whichever of Base/Hover/Pressed is
    // active, walked through ColorHelper.EnsureContrast) vs SurfaceSunken (the track both variants
    // rest on), across every built-in palette x accent x mode combination. Locks in design-system.md
    // §10's ≥3:1 UI-glyph floor (ContrastFloorTests' convention for a meaningful mark on a neutral
    // surface — see e.g. ChartSlots1To4_ClearUiGlyphFloor_AgainstSurfaceRaised) so a future
    // palette/accent edit cannot silently regress it. Builds its palette/accent cross-product from
    // ContrastFloorTests.AllPalettes/AllAccents rather than re-listing them, so a 13th palette or an
    // 18th accent only needs updating in one place. ──

    public static TheoryData<AppTheme, SurfacePalette, AccentPreset> AllThemeCombinations()
    {
        var data = new TheoryData<AppTheme, SurfacePalette, AccentPreset>();
        foreach (var mode in new[] { AppTheme.Dark, AppTheme.Light })
        foreach (var palette in ContrastFloorTests.AllPalettes)
        foreach (var accent in ContrastFloorTests.AllAccents)
            data.Add(mode, palette, accent);
        return data;
    }

    [Theory]
    [MemberData(nameof(AllThemeCombinations))]
    public void OutlinedAccentStroke_ClearsUiGlyphFloor_AgainstSurfaceSunken(
        AppTheme mode,
        SurfacePalette palette,
        AccentPreset accent
    )
    {
        ThemeManager.Initialize(mode, accent, palette);
        var t = ThemeManager.Current;
        AssertClearsUiGlyphFloor(t.Primary.Base, t.SurfaceSunken, $"{mode}/{palette}/{accent}: Base");
        AssertClearsUiGlyphFloor(t.Primary.Hover, t.SurfaceSunken, $"{mode}/{palette}/{accent}: Hover");
        AssertClearsUiGlyphFloor(t.Primary.Pressed, t.SurfaceSunken, $"{mode}/{palette}/{accent}: Pressed");
    }

    private static void AssertClearsUiGlyphFloor(Color rampStep, Color background, string what)
    {
        var guaranteed = ColorHelper.EnsureContrast(rampStep, background, 3.0);
        double ratio = ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(guaranteed), ColorHelper.GetLuminance(background));
        Assert.True(ratio >= 3.0, $"{what}: EnsureContrast result vs SurfaceSunken = {ratio:F4}:1 < 3.0:1 floor");
    }
}
