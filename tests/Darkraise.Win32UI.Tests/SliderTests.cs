namespace Darkraise.Win32UI.Tests;

using System.Globalization;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 6.6 (§13.1): Slider is a genuinely fill-type control (no content semantics to hug), so an
/// unbounded measure must guard down to a finite fallback rather than echo the constraint back.
/// </summary>
[Collection("ThemeManager")]
public class SliderTests
{
    public SliderTests() => ThemeManager.Initialize();

    [Fact]
    public void Unbounded_FallsBackToFiniteDefaultWidth()
    {
        var slider = new Slider();
        var size = slider.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.Equal(200, size.Width); // Slider.DefaultWidth
    }

    [Fact]
    public void Bounded_ReportsAvailableWidth()
    {
        var slider = new Slider();
        Assert.Equal(300, slider.MeasureOverride(new Size(300, 40)).Width);
    }

    [Fact]
    public void Horizontal_BelowMinimum_ClampsUpTo120()
    {
        var slider = new Slider();
        Assert.Equal(120, slider.MeasureOverride(new Size(50, 40)).Width);
    }

    // ── Phase 7.10 D1: vertical orientation measure (Cell cross × 200 default, 96 minimum) ──

    [Fact]
    public void Vertical_Unbounded_FallsBackToFiniteDefaultLength()
    {
        var slider = new Slider { Orientation = Orientation.Vertical };
        var size = slider.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        Assert.True(size.Height < int.MaxValue / 2, $"height must be finite, was {size.Height}");
        Assert.Equal(200, size.Height);
        Assert.Equal(ThemeManager.Current.Cell, size.Width);
    }

    [Fact]
    public void Vertical_Bounded_ReportsAvailableHeight()
    {
        var slider = new Slider { Orientation = Orientation.Vertical };
        Assert.Equal(300, slider.MeasureOverride(new Size(40, 300)).Height);
    }

    [Fact]
    public void Vertical_BelowMinimum_ClampsUpTo96()
    {
        var slider = new Slider { Orientation = Orientation.Vertical };
        Assert.Equal(96, slider.MeasureOverride(new Size(40, 50)).Height);
    }

    [Fact]
    public void Vertical_ExplicitHeight_IsHonored()
    {
        var slider = new Slider { Orientation = Orientation.Vertical, Height = 250 };
        Assert.Equal(250, slider.MeasureOverride(new Size(40, 40)).Height);
    }

    // ── DR-10: focus treatment circles the thumb only, never the whole row ──

    private static RecordingDrawingContext Render(Slider slider)
    {
        var host = new Panel();
        host.Add(slider);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 240, 48));
        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, ctx, 240, 48);
        return ctx;
    }

    // ── T-3.8 (Slider-2): ruler tick labels must not clip descenders. RecordingDrawingContext can
    // never reproduce the bug — its MeasureText always returns height == fontSize (by construction,
    // see its own MeasureText body), which is exactly the wrong value the production bug also used,
    // so a paint rect built from it always "coincidentally" matches. This fake reports a REAL,
    // deterministic line height distinct from the font size (fontSize × LineHeightMultiplier, per
    // the plan's fixed fake contract) so a test can tell whether Slider's paint rect tracks the
    // MEASURED height or still hardcodes the font size. Pattern mirrors Plan6Tests.FakeDrawingContext:
    // every member the interface requires is implemented, everything but DrawText/MeasureText is a
    // trivial no-op since Slider's ruler paint never exercises the rest (default ThumbShape.Circle
    // never calls CreatePath/Translate/Rotate). ──

    private sealed class LineHeightFakePathBuilder : IPathBuilder
    {
        public void MoveTo(float x, float y) { }

        public void LineTo(float x, float y) { }

        public void ArcTo(float x, float y, float w, float h, float startAngle, float sweepAngle) { }

        public void BezierTo(float cx1, float cy1, float cx2, float cy2, float x, float y) { }

        public void AddLine(float x1, float y1, float x2, float y2) { }

        public void AddArc(float x, float y, float w, float h, float startAngle, float sweepAngle) { }

        public void AddEllipse(float x, float y, float w, float h) { }

        public void AddBezier(float x1, float y1, float cx1, float cy1, float cx2, float cy2, float x2, float y2) { }

        public void AddRoundedRect(float x, float y, float w, float h, float radius) { }

        public void CloseFigure() { }

        public void StartFigure() { }

        public void Dispose() { }
    }

    private sealed class LineHeightFakeContext : IDrawingContext
    {
        /// <summary>Fixed by the plan's fake contract: a deterministic stand-in for "DirectWrite's real
        /// line height exceeds the font size", independent of any real font/machine/DPI.</summary>
        public float LineHeightMultiplier { get; init; } = 1.3f;

        public readonly record struct RecordedText(string Text, float X, float Y, float W, float H, float FontSize);

        public List<RecordedText> Texts { get; } = [];

        /// <summary>T-3.9: call count per distinct measured TEXT — lets a test tell "the constant
        /// line-height probe (always <c>\"0\"</c>)" apart from "a real label's width probe" without
        /// caring how many rendered labels there are, since both go through this one method.</summary>
        public Dictionary<string, int> MeasureTextCallsByText { get; } = [];

        public (float Width, float Height) MeasureText(
            string text,
            string fontFamily,
            float fontSize,
            int fontStyle,
            float maxWidth = 10000f,
            bool wordWrap = false
        )
        {
            MeasureTextCallsByText[text] = MeasureTextCallsByText.GetValueOrDefault(text) + 1;
            return (text.Length * fontSize * 0.6f, fontSize * LineHeightMultiplier);
        }

        public void DrawText(
            string text,
            string fontFamily,
            float fontSize,
            int fontStyle,
            Color color,
            float x,
            float y,
            float w,
            float h,
            int hAlign = 0,
            int vAlign = 0,
            bool wordWrap = false,
            bool trim = false
        ) => Texts.Add(new RecordedText(text, x, y, w, h, fontSize));

        public void FillRectangle(float x, float y, float w, float h, Color color) { }

        public void FillRoundedRect(float x, float y, float w, float h, float radius, Color color) { }

        public void FillRoundedRectWithBorder(
            float x,
            float y,
            float w,
            float h,
            float radius,
            Color background,
            Color border,
            float borderWidth = 1f
        ) { }

        public void FillEllipse(float x, float y, float w, float h, Color color) { }

        public void DrawRectangle(float x, float y, float w, float h, Color color, float thickness = 1f) { }

        public void DrawRoundedRect(float x, float y, float w, float h, float radius, Color color, float thickness = 1f) { }

        public void DrawLine(float x1, float y1, float x2, float y2, Color color, float thickness = 1f) { }

        public void DrawEllipse(float x, float y, float w, float h, Color color, float thickness = 1f) { }

        public IPathBuilder CreatePath() => new LineHeightFakePathBuilder();

        public void FillPath(IPathBuilder path, Color color) { }

        public void StrokePath(IPathBuilder path, Color color, float thickness = 1f, int lineCap = 0, int lineJoin = 0) { }

        public uint SaveState() => 0;

        public void RestoreState(uint state) { }

        public void SetClip(int x, int y, int w, int h) { }

        public void ResetClip() { }

        public void Translate(float dx, float dy) { }

        public void Scale(float sx, float sy) { }

        public void Rotate(float angle) { }

        public void ResetTransform() { }

        public (float X, float Y) TransformPoint(float x, float y) => (x, y);

        public void FillRoundedRectSides(
            float x,
            float y,
            float w,
            float h,
            float radius,
            Color color,
            bool roundLeft,
            bool roundRight
        ) { }

        public void FillRoundedRectTopBottom(
            float x,
            float y,
            float w,
            float h,
            float radius,
            Color color,
            bool roundTop,
            bool roundBottom
        ) { }

        public void SetClipPath(IPathBuilder path) { }

        public void PushOpacity(float opacity) { }

        public void PopOpacity() { }

        public void DrawBoxShadow(float x, float y, float w, float h, float radius, BoxShadow shadow) { }

        public void Dispose() { }
    }

    [Fact]
    public void ShowTickLabels_Horizontal_LabelRectHeight_TracksMeasuredLineHeight_NotFontSize()
    {
        var t = ThemeManager.Current;
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 40,
            Step = 25,
            ShowTickLabels = true,
        };
        var ctx = new LineHeightFakeContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 240, 32));

        // Fake contract: MeasureText height = fontSize × 1.3. FontSizeSm is 12 at this fixture's
        // density (DensityMetrics.cs's Comfortable base, the ThemeManager.Initialize() default this
        // test class uses), so the expected rect height is 12 × 1.3 = 15.6 — never the bare 12 the
        // pre-fix code hardcoded as its rect height regardless of what MeasureText reported.
        var expectedLineHeight = t.FontSizeSm * 1.3f; // 12 × 1.3 = 15.6
        Assert.NotEmpty(ctx.Texts);
        foreach (var text in ctx.Texts)
            Assert.Equal(expectedLineHeight, text.H, 3);
    }

    [Fact]
    public void ShowTickLabels_Vertical_LabelRectHeight_TracksMeasuredLineHeight_NotFontSize()
    {
        var t = ThemeManager.Current;
        var slider = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 100,
            Value = 40,
            Step = 25,
            ShowTickLabels = true,
        };
        var ctx = new LineHeightFakeContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 240));

        var expectedLineHeight = t.FontSizeSm * 1.3f; // 12 × 1.3 = 15.6, same fake contract as above
        Assert.NotEmpty(ctx.Texts);
        foreach (var text in ctx.Texts)
            Assert.Equal(expectedLineHeight, text.H, 3);
    }

    [Fact]
    public void ShowTickLabels_Vertical_DenseSteps_ThinningUsesMeasuredLineHeight_NotFontSize()
    {
        // Mirrors ShowTickLabels_Vertical_ThinningUsesFontHeight_NotTextWidth's fixture exactly
        // (Min=0, Max=100, Step=5, Height=260 → trackLength = 260 - 2×8 = 244,
        // perStepBudget = 244 × (5/100) = 12.2), which — under the OLD FontSizeSm(12)-as-extent bug —
        // fit all 21 labels (12 <= 12.2, so stride=1 and nothing collides with Min/Max).
        //
        // Arithmetic for the expected count under THIS fake's line height (12 × 1.3 = 15.6), computed
        // by hand from the fake's fixed contract and Slider's own thinning rules — never by calling
        // TickLabelLineHeight itself:
        //   raw ratio = 15.6 / 12.2 = 1.278... → T-3.9's milestone ladder {1,2,5,10,...} snaps this UP
        //     to stride 2 (unchanged from the pre-T-3.9 ceil(1.278...) = 2 — this fixture's ratio
        //     happens to round to the same integer either way).
        //   T-3.9 anchors the stride at Min (step-index 0), not at the first interior candidate: of
        //     the 19 interior candidates (step-index 1..19, values 5,10,...,95), the survivors are
        //     those whose STEP INDEX is a multiple of 2 — step-index 2,4,...,18 → values
        //     10,20,30,40,50,60,70,80,90 (9 candidates), not the pre-T-3.9 odd-indexed
        //     5,15,25,...,95.
        //   Min/Max collision clearance needs (extent+extent)/2 = 15.6px from each end: the closest
        //     survivor to either endpoint is now 10 units away (value 10 or 90), i.e.
        //     0.10 × 244 = 24.4px — comfortably clear of 15.6px, so unlike the pre-T-3.9 set (which
        //     had to drop its own two closest candidates, 5 and 95), NONE of these 9 get dropped.
        //   Total = Min + Max + 9 surviving interior = 11 (T-3.9: was 10 — the anchor change is a
        //     deliberate, requested behavior change, not a regression; see task-T-3.9-report.md).
        var slider = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 100,
            Step = 5,
            Height = 260,
            ShowTickLabels = true,
        };
        var ctx = new LineHeightFakeContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 260));

        Assert.Equal(11, ctx.Texts.Count);
    }

    [Fact]
    public void MeasureOverride_ShowTickLabelsOn_Horizontal_ReservesExactRealLineHeight()
    {
        var t = ThemeManager.Current;
        var off = new Slider();
        var on = new Slider { ShowTickLabels = true };
        var offSize = off.MeasureOverride(new Size(300, 40));
        var onSize = on.MeasureOverride(new Size(300, 40));

        // HorizontalRulerReserve has no live IDrawingContext to fake — MeasureOverride never gets
        // one — so it always measures through real DirectWrite, which is machine/font-dependent.
        // That does NOT mean only a direction-only bound is pinnable here: DWriteTextMeasurer is not
        // the code under test (Slider is — it calls DWriteTextMeasurer, doesn't implement it), and
        // Darkraise.Win32UI.csproj's <InternalsVisibleTo Include="Darkraise.Win32UI.Tests" /> makes it legally
        // reachable from this assembly. Asserting equality against it directly is machine-adaptive (no
        // brittle hardcoded pixel) yet an EXACT pin — strictly stronger than a lower bound, which would
        // stay green under over-reservation or a wrong-but-larger font size (e.g. measuring at
        // FontSizeMd instead of FontSizeSm: 13px measures ~17.29px real line height here, still
        // "exceeds the old bound", so the old inequality could not have caught that regression).
        //
        // Expression matches HorizontalRulerReserve's own formula for ShowTicks=false/ShowTickLabels=
        // true exactly: strip = TickLabelGap (SpacingXs) + the label's line height; reserve =
        // ceil(2 × strip). The line height itself is TickLabelLineHeight(null)'s own ctx-less
        // expansion — ThemeRenderer.MeasureText("0", FontSizeSm) — which resolves to
        // DWriteTextMeasurer.Instance.MeasureText("0", FontFamily, FontSizeSm, style: 0).Height (style
        // 0 because ThemeRenderer.MeasureText's fontWeight defaults to 0, and 0 >= 600 is false).
        var lineHeight = Darkraise
            .Win32UI.Graphics.Direct2D.DWriteTextMeasurer.Instance.MeasureText("0", t.FontFamily, t.FontSizeSm, 0)
            .Height;
        var expectedContribution = (int)MathF.Ceiling(2 * (t.SpacingXs + lineHeight));
        var actualContribution = onSize.Height - offSize.Height;
        Assert.Equal(expectedContribution, actualContribution);
    }

    [Fact]
    public void TickLabelLineHeight_CtxBasedAndCtxLessMeasurers_AgreeOnRealDirectWrite()
    {
        // TickLabelLineHeight's two branches are each proven, above, to be exact pass-throughs to
        // their own measurer with the identical (text, family, size, style) arguments: the ctx-based
        // branch passes Tokens.FontSizeSm through to whatever ctx.MeasureText reports (tests 1-3, via
        // a fake that reacts to the actual fontSize argument), and the ctx-less branch is an exact
        // pass-through to DWriteTextMeasurer.Instance (the reserve test directly above). What neither
        // proves is whether the two DIFFERENT measurer implementations agree with EACH OTHER for that
        // shared input — i.e. whether production paint (ctx = a real Direct2DDrawingContext) and
        // production measure (ctx = null, DWriteTextMeasurer.Instance) actually see the same line
        // height, which is the "measure and paint cannot drift" guarantee this task exists to deliver.
        //
        // D2DOffscreenHarness wraps a REAL Direct2D software DC render target bound to a DIB section —
        // no HWND, safe in this parallel suite (the same offscreen path ControlRasterizer uses) — so
        // Direct2DDrawingContext.MeasureText can be exercised directly and compared against
        // DWriteTextMeasurer.Instance.MeasureText for the exact tuple Slider uses.
        var t = ThemeManager.Current;
        (float Width, float Height) viaRealContext = default;
        D2DOffscreenHarness.Render(64, ctx => viaRealContext = ctx.MeasureText("0", t.FontFamily, t.FontSizeSm, 0));

        var viaCtxLessMeasurer = Darkraise.Win32UI.Graphics.Direct2D.DWriteTextMeasurer.Instance.MeasureText(
            "0",
            t.FontFamily,
            t.FontSizeSm,
            0
        );

        Assert.Equal(viaCtxLessMeasurer.Height, viaRealContext.Height, 3);
    }

    [Fact]
    public void FocusVisible_RingAndHalo_CircleThumbOnly()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 50,
        };
        slider.IsFocusVisible = true;
        var ctx = Render(slider);
        var t = ThemeManager.Current;

        // range-pickers.md: "1px BorderFocus outline plus the 3px 25%-alpha accent halo drawn
        // around the thumb circle only, not the whole row." Pinned on stroke geometry/color, not
        // the primitive: a circle may render as DrawEllipse or a w/2-radius rounded rect.
        var inner = Assert.Single(ctx.Rects, r => r.Thickness > 0f && r.Color.Equals(t.BorderFocus));
        Assert.True(inner.W < 30f, $"ring must hug the 16px thumb, was {inner.W}px wide");

        var haloColor = t.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha));
        var halo = Assert.Single(ctx.Rects, r => r.Thickness > 0f && r.Color.Equals(haloColor));
        Assert.Equal(ThemeTokens.FocusHaloWidth, halo.Thickness, 0.01f);
        Assert.True(halo.W < 40f, $"halo must hug the thumb, was {halo.W}px wide");

        // No box-wide treatment: nothing focus-colored spans the 240px row.
        Assert.DoesNotContain(ctx.Rects, r => (r.Color.Equals(t.BorderFocus) || r.Color.Equals(haloColor)) && r.W > 200f);
    }

    [Fact]
    public void NotFocusVisible_NoRingOps()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 50,
        };
        var ctx = Render(slider);
        // BorderFocus == Primary.Base by derivation, so filter to stroke ops: the accent thumb/track
        // FILLS legitimately carry that color at rest — a focus ring/halo would be a stroke.
        Assert.DoesNotContain(ctx.Rects, r => r.Thickness > 0f);
    }

    // ── T-5.6: value tooltip while dragging ──

    [Fact]
    public void ShowValueTooltip_DefaultsFalse()
    {
        var slider = new Slider();
        Assert.False(slider.ShowValueTooltip);
    }

    [Fact]
    public void ValueFormat_DefaultsNull()
    {
        var slider = new Slider();
        Assert.Null(slider.ValueFormat);
    }

    [Fact]
    public void ShowValueTooltip_Off_Pressed_NoBubbleDrawOps()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 50,
            IsPressed = true,
        };
        var ctx = Render(slider);
        Assert.DoesNotContain(ctx.Rects, r => r.Color.Equals(ThemeManager.Current.SurfaceOverlay));
        Assert.Empty(ctx.Texts);
    }

    [Fact]
    public void ShowValueTooltip_On_Pressed_ShowsBubble()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 50,
            ShowValueTooltip = true,
            IsPressed = true,
        };
        var ctx = Render(slider);
        var t = ThemeManager.Current;

        var bubble = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color.Equals(t.SurfaceOverlay));
        Assert.Equal(t.RadiusSm, bubble.Radius, 0.01f);

        Assert.Contains(ctx.Texts, txt => txt.Text == "50");
    }

    [Fact]
    public void ShowValueTooltip_On_NotPressedNotFocusVisible_NoBubble()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 50,
            ShowValueTooltip = true,
        };
        var ctx = Render(slider);
        Assert.DoesNotContain(ctx.Rects, r => r.Color.Equals(ThemeManager.Current.SurfaceOverlay));
    }

    [Fact]
    public void ShowValueTooltip_On_FocusVisibleNotPressed_ShowsBubble()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 50,
            ShowValueTooltip = true,
            IsFocusVisible = true,
        };
        var ctx = Render(slider);
        Assert.Contains(ctx.Rects, r => r.Color.Equals(ThemeManager.Current.SurfaceOverlay));
    }

    [Fact]
    public void ValueFormat_CustomFormatter_UsedInBubbleText()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 42,
            ShowValueTooltip = true,
            IsPressed = true,
            ValueFormat = v => $"{v:0}%",
        };
        var ctx = Render(slider);
        Assert.Contains(ctx.Texts, t => t.Text == "42%");
    }

    [Fact]
    public void DefaultValueFormat_TrimsToOneOrTwoDecimalPlaces()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 33.5,
            ShowValueTooltip = true,
            IsPressed = true,
        };
        var ctx = Render(slider);
        Assert.Contains(ctx.Texts, t => t.Text == "33.5");
    }

    [Fact]
    public void ShowValueTooltip_Vertical_Pressed_ShowsBubble_AnchoredAtThumb()
    {
        var slider = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 100,
            Value = 50,
            ShowValueTooltip = true,
            IsPressed = true,
        };
        var host = new Panel();
        host.Add(slider);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 60, 240));
        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, ctx, 60, 240);

        Assert.Contains(ctx.Rects, r => r.Color.Equals(ThemeManager.Current.SurfaceOverlay));
        Assert.Contains(ctx.Texts, t => t.Text == "50");
    }

    // ── Review fix: the bubble must stay INSIDE whatever box MeasureOverride reserves — not just
    // "some bubble op exists somewhere". Arranges the host at the control's OWN MeasureOverride
    // result (not an arbitrary hand-picked size) so these actually exercise the reservation, then
    // pin every edge of the bubble rect within [0, measured.Width] x [0, measured.Height]. ──

    [Fact]
    public void ShowValueTooltip_On_Pressed_BubbleStaysWithinControlBounds_Horizontal()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 65,
            Width = 240,
            ShowValueTooltip = true,
            IsPressed = true,
            ValueFormat = v => $"{v:0}%", // matches the demo's percentage formatter
        };
        var measured = slider.MeasureOverride(new Size(240, 40));

        var host = new Panel();
        host.Add(slider);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, measured.Width, measured.Height));
        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, ctx, measured.Width, measured.Height);

        var bubble = Assert.Single(
            ctx.Rects,
            r => r.Op == "FillRoundedRect" && r.Color.Equals(ThemeManager.Current.SurfaceOverlay)
        );
        Assert.True(bubble.X >= 0f, $"bubble left edge {bubble.X} escapes the control's left bound");
        Assert.True(
            bubble.X + bubble.W <= measured.Width,
            $"bubble right edge {bubble.X + bubble.W} escapes the control's right bound {measured.Width}"
        );
        Assert.True(bubble.Y >= 0f, $"bubble top edge {bubble.Y} escapes the control's top bound");
        Assert.True(
            bubble.Y + bubble.H <= measured.Height,
            $"bubble bottom edge {bubble.Y + bubble.H} escapes the control's bottom bound {measured.Height}"
        );
    }

    [Fact]
    public void ShowValueTooltip_On_Pressed_BubbleStaysWithinControlBounds_Vertical()
    {
        // The exact case review flagged as overflowing: a "$"-formatted vertical slider whose
        // bubble is offset SIDEWAYS from the thumb, so what must fit on the cross axis is the
        // bubble's own WIDTH (text-dependent), not TooltipBubbleHeight. Value is mid-range (not
        // Min/Max) deliberately — the reservation is precomputed from FormatValue(Min)/(Max)
        // regardless of the live Value, and an extreme Value here would instead exercise the
        // separate, already-disclosed, ACCEPTED along-track (height) edge case (the bubble is
        // vertically centered on the thumb, so only the cross axis is reserved for Vertical — the
        // same class of limitation as Horizontal's text-width-at-extremes trade-off), which is not
        // what this test pins.
        var slider = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 200,
            Value = 100,
            Height = 160,
            ShowValueTooltip = true,
            IsPressed = true,
            ValueFormat = v => $"${v:0}",
        };
        var measured = slider.MeasureOverride(new Size(40, 160));

        var host = new Panel();
        host.Add(slider);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, measured.Width, measured.Height));
        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(host, ctx, measured.Width, measured.Height);

        var bubble = Assert.Single(
            ctx.Rects,
            r => r.Op == "FillRoundedRect" && r.Color.Equals(ThemeManager.Current.SurfaceOverlay)
        );
        Assert.True(bubble.X >= 0f, $"bubble left edge {bubble.X} escapes the control's left bound");
        Assert.True(
            bubble.X + bubble.W <= measured.Width,
            $"bubble right edge {bubble.X + bubble.W} escapes the control's right bound {measured.Width}"
        );
        Assert.True(bubble.Y >= 0f, $"bubble top edge {bubble.Y} escapes the control's top bound");
        Assert.True(
            bubble.Y + bubble.H <= measured.Height,
            $"bubble bottom edge {bubble.Y + bubble.H} escapes the control's bottom bound {measured.Height}"
        );
    }

    // ── MeasureOverride reservation: off must be byte-identical to the pre-T-5.6 baseline; on
    // must reserve extra CROSS-axis room only (height for Horizontal, width for Vertical) —
    // never the along-track axis, and never when the flag is off. ──

    [Fact]
    public void MeasureOverride_ShowValueTooltipOff_Horizontal_MatchesPreExistingBaseline()
    {
        var slider = new Slider { ShowValueTooltip = false };
        var size = slider.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        Assert.Equal(200, size.Width); // Slider.DefaultLength — same pin as Unbounded_FallsBackToFiniteDefaultWidth
        Assert.Equal(ThemeManager.Current.ControlHeight, size.Height);
    }

    [Fact]
    public void MeasureOverride_ShowValueTooltipOn_Horizontal_ReservesExtraHeightOnly()
    {
        var off = new Slider();
        var on = new Slider { ShowValueTooltip = true };
        var offSize = off.MeasureOverride(new Size(300, 40));
        var onSize = on.MeasureOverride(new Size(300, 40));

        Assert.Equal(offSize.Width, onSize.Width);
        Assert.True(onSize.Height > offSize.Height, $"expected extra height, off={offSize.Height} on={onSize.Height}");
    }

    [Fact]
    public void MeasureOverride_ShowValueTooltipOn_Vertical_ReservesExtraWidthOnly()
    {
        var off = new Slider { Orientation = Orientation.Vertical };
        var on = new Slider { Orientation = Orientation.Vertical, ShowValueTooltip = true };
        var offSize = off.MeasureOverride(new Size(40, 300));
        var onSize = on.MeasureOverride(new Size(40, 300));

        Assert.Equal(offSize.Height, onSize.Height);
        Assert.True(onSize.Width > offSize.Width, $"expected extra width, off={offSize.Width} on={onSize.Width}");
    }

    [Fact]
    public void MeasureOverride_ShowValueTooltipOn_ExplicitHeight_StillReserves()
    {
        var slider = new Slider { ShowValueTooltip = true, Height = 40 };
        Assert.True(slider.MeasureOverride(new Size(300, 40)).Height > 40);
    }

    // ── T-5.7: step dots (in-track) + TickFractions helper ──

    [Fact]
    public void ShowStepDots_DefaultsFalse()
    {
        var slider = new Slider();
        Assert.False(slider.ShowStepDots);
    }

    [Fact]
    public void ShowStepDots_On_NoMeasureChange()
    {
        // "No measure change" per the brief — unlike ShowValueTooltip, this must be byte-identical.
        var off = new Slider();
        var on = new Slider { ShowStepDots = true };
        Assert.Equal(off.MeasureOverride(new Size(300, 40)), on.MeasureOverride(new Size(300, 40)));
    }

    // ── TickFractions maths ──

    [Fact]
    public void TickFractions_EvenlyDivisibleStep_YieldsFractionsFromMinToMax()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Step = 25,
        };
        var fractions = slider.TickFractionsForTest().ToList();
        Assert.Equal(5, fractions.Count);
        Assert.Equal(0f, fractions[0], 3);
        Assert.Equal(0.25f, fractions[1], 3);
        Assert.Equal(0.5f, fractions[2], 3);
        Assert.Equal(0.75f, fractions[3], 3);
        Assert.Equal(1f, fractions[4], 3);
    }

    [Fact]
    public void TickFractions_NonDivisibleStep_StopsAtLastFullStep_NeverExceedsOne()
    {
        // range 10, step 4 → reachable stepped values are 0, 4, 8 (a 4th step would land on 12,
        // past Max) — the fraction for the last one must still land under 1.0, never over it.
        var slider = new Slider
        {
            Min = 0,
            Max = 10,
            Step = 4,
        };
        var fractions = slider.TickFractionsForTest().ToList();
        Assert.Equal(3, fractions.Count);
        Assert.All(fractions, f => Assert.True(f <= 1f, $"fraction {f} must never exceed 1.0 (Max)"));
        Assert.Equal(0.8f, fractions[2], 3); // 8/10
    }

    [Fact]
    public void TickFractions_FloatRoundoffStep_StillReachesLastStep()
    {
        // 0.3 / 0.1 evaluates to 2.9999999999999996 in IEEE754 double, not exactly 3 — without
        // TickEpsilon, Math.Floor would silently drop the last reachable step (Max itself, 0.3).
        var slider = new Slider
        {
            Min = 0,
            Max = 0.3,
            Step = 0.1,
        };
        var fractions = slider.TickFractionsForTest().ToList();
        Assert.Equal(4, fractions.Count); // 0, 0.1, 0.2, 0.3
        Assert.Equal(1f, fractions[^1], 3);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void TickFractions_StepNonPositive_YieldsEmpty(double step)
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Step = step,
        };
        Assert.Empty(slider.TickFractionsForTest());
    }

    [Fact]
    public void TickFractions_DegenerateRange_YieldsEmpty()
    {
        var slider = new Slider
        {
            Min = 10,
            Max = 10,
            Step = 1,
        };
        Assert.Empty(slider.TickFractionsForTest());
    }

    [Fact]
    public void TickFractions_AtCap_60Ticks_Renders()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 59,
            Step = 1,
        }; // 60 reachable values: 0..59
        Assert.Equal(60, slider.TickFractionsForTest().Count());
    }

    [Fact]
    public void TickFractions_OverCap_61Ticks_YieldsEmpty()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 60,
            Step = 1,
        }; // 61 reachable values: 0..60
        Assert.Empty(slider.TickFractionsForTest());
    }

    // ── dot painting ──

    [Fact]
    public void ShowStepDots_Off_PaintsNoExtraEllipses()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 40,
            Step = 25,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 240, 32));

        // Only the thumb's own two ellipses (outer stroke + inner fill) — no dots.
        Assert.Equal(2, ctx.Rects.Count(r => r.Op == "FillEllipse"));
    }

    [Fact]
    public void ShowStepDots_On_PaintsOneDotPerTickFraction()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 40,
            Step = 25,
            ShowStepDots = true,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 240, 32));

        var ellipses = ctx.Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).ToList();
        var dots = ellipses.Take(ellipses.Count - 2).ToList(); // exclude the thumb's own 2 ellipses

        // 5 tick fractions (0, 0.25, 0.5, 0.75, 1); the endpoint fractions (0 and 1) are
        // suppressed, leaving 3 interior dots (0.25, 0.5, 0.75).
        Assert.Equal(3, dots.Count);
    }

    // ── T-3.7 fix round 1 — IMPORTANT: pin fraction-based suppression, not sequence-based.
    // Mirrors TickFractions_NonDivisibleStep_StopsAtLastFullStep_NeverExceedsOne's fixture
    // (Min=0, Max=10, Step=4 → fractions [0, 0.4, 0.8]). Step doesn't evenly divide the range, so
    // Max sits UNREACHED at fraction 1.0 — the last YIELDED fraction (0.8) is an interior step,
    // not an endpoint, and must still paint. A guard written as "skip the first and last item
    // TickFractions() yields" (sequence-based) rather than "skip fraction <= 0 or >= 1"
    // (value-based, what's actually shipped) would also suppress 0.8 here, since it happens to be
    // the last yielded item — and every OTHER ShowStepDots_* test in this file uses an
    // evenly-divisible step, where "last yielded" and "fraction >= 1" always coincide, so none of
    // them can tell the two implementations apart. ──

    [Fact]
    public void ShowStepDots_NonDivisibleStep_LastInteriorDotStillPaints()
    {
        const double min = 0,
            max = 10,
            step = 4;
        const int width = 240,
            height = 32;

        var slider = new Slider
        {
            Min = min,
            Max = max,
            Value = 8, // the last reachable step (fraction 0.8) — same value as the dot under test
            Step = step,
            Width = width,
            ShowStepDots = true,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, width, height));

        var ellipses = ctx.Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).ToList();
        var dots = ellipses.Take(ellipses.Count - 2).OrderBy(d => d.X).ToList(); // dots paint before the thumb

        // Fractions [0, 0.4, 0.8]; only 0 is an endpoint — Max sits unreached at fraction 1.0, so
        // there's no second endpoint fraction to suppress here. Both 0.4 and 0.8 survive.
        Assert.Equal(2, dots.Count);

        var thumbOuter = ellipses[^2]; // outer stroke ellipse, painted first of the thumb's pair
        var thumbCenterX = thumbOuter.X + thumbOuter.W / 2f;

        var lastDot = dots[^1]; // the 0.8-fraction dot — the one a sequence-based guard would drop
        var lastDotCenterX = lastDot.X + lastDot.W / 2f;

        Assert.Equal(thumbCenterX, lastDotCenterX, 2); // same recording, Value == this exact step
    }

    [Fact]
    public void ShowStepDots_ColourSplit_FilledSegmentUsesPrimaryForeground_RestUsesForegroundMuted()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 40, // fraction 0.4 — interior ticks 0.25 is filled, 0.5/0.75 are not (0/1.0 are endpoints, no dot)
            Step = 25,
            ShowStepDots = true,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 240, 32));
        var t = ThemeManager.Current;

        var ellipses = ctx.Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).ToList();
        var dots = ellipses.Take(ellipses.Count - 2).OrderBy(d => d.X).ToList(); // dots paint before the thumb
        Assert.Equal(3, dots.Count); // interior fractions only: 0.25, 0.5, 0.75 (0 and 1 suppressed)

        Assert.Equal(t.Primary.Foreground, dots[0].Color); // 0.25 — inside the filled segment (0.4)
        Assert.Equal(t.ForegroundMuted, dots[1].Color); // 0.5 — past the filled segment
        Assert.Equal(t.ForegroundMuted, dots[2].Color); // 0.75
    }

    // ── the drift-trap pin: dot pixel positions must equal hit-map positions ──

    [Fact]
    public void ShowStepDots_Horizontal_DotPixelPositions_EqualHitMapPositions()
    {
        const double min = 0,
            max = 100,
            step = 25;
        const int width = 240,
            height = 32;

        var painter = new Slider
        {
            Min = min,
            Max = max,
            Value = 40,
            Step = step,
            Width = width,
            ShowStepDots = true,
        };
        var ctx = new RecordingDrawingContext();
        painter.PaintContentForTest(ctx, new Rectangle(0, 0, width, height));

        var ellipses = ctx.Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).ToList();
        var dots = ellipses.Take(ellipses.Count - 2).OrderBy(d => d.X).ToList();
        Assert.Equal(3, dots.Count); // interior steps only: 25, 50, 75 (0 and 100 are endpoints, no dot)

        double[] expectedValues = [25, 50, 75];
        for (var i = 0; i < dots.Count; i++)
        {
            var dotCenterX = dots[i].X + dots[i].W / 2f;

            // A fresh slider, standing in for "the user clicked/dragged to exactly this pixel" —
            // its own hit-mapping (UpdateValueFromPoint) must snap to the same step the dot marks.
            var hitTester = new Slider
            {
                Min = min,
                Max = max,
                Step = step,
                Width = width,
            };
            hitTester.OnMouseDown(MouseButton.Left, (int)MathF.Round(dotCenterX), height / 2);

            Assert.Equal(expectedValues[i], hitTester.Value, 3);
        }
    }

    [Fact]
    public void ShowStepDots_Vertical_DotPixelPositions_EqualHitMapPositions()
    {
        const double min = 0,
            max = 100,
            step = 25;
        const int width = 32,
            height = 200;

        var painter = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = min,
            Max = max,
            Value = 40,
            Step = step,
            Height = height,
            ShowStepDots = true,
        };
        var ctx = new RecordingDrawingContext();
        painter.PaintContentForTest(ctx, new Rectangle(0, 0, width, height));

        var ellipses = ctx.Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).ToList();
        var dots = ellipses.Take(ellipses.Count - 2).OrderBy(d => d.Y).ToList(); // top (Max) → bottom (Min)
        Assert.Equal(3, dots.Count); // interior steps only: 75, 50, 25 (100 and 0 are endpoints, no dot)

        double[] expectedValuesTopToBottom = [75, 50, 25];
        for (var i = 0; i < dots.Count; i++)
        {
            var dotCenterY = dots[i].Y + dots[i].H / 2f;

            var hitTester = new Slider
            {
                Orientation = Orientation.Vertical,
                Min = min,
                Max = max,
                Step = step,
                Height = height,
            };
            hitTester.OnMouseDown(MouseButton.Left, width / 2, (int)MathF.Round(dotCenterY));

            Assert.Equal(expectedValuesTopToBottom[i], hitTester.Value, 3);
        }
    }

    // ── Review fix: the round-trip tests above only prove the dot lands in the correct SNAP
    // BASIN (±half a step — ±28px at Step=25 on a 224px track), which a systematic dot-mapping
    // offset (e.g. dropping ThumbInset entirely) could still pass, since every click would still
    // snap to the nearest step. These tests instead compare the dot's own painted pixel center
    // directly against the THUMB's painted pixel center FROM THE SAME RECORDING at each step
    // value — both are production paint outputs, so this is the direct pixel-equality proof the
    // drift trap is about, not a basin check. Kept alongside the round-trip tests above, which
    // still catch inversion/gross drift. ──

    [Fact]
    public void ShowStepDots_Horizontal_DotCenterAtStepValue_EqualsThumbCenter_SameRecording()
    {
        const double min = 0,
            max = 100,
            step = 25;
        const int width = 240,
            height = 32;
        // Endpoints (0, 100) carry no dot — the round-trip only makes sense for interior steps,
        // where a dot exists to compare against the thumb.
        double[] stepValues = [25, 50, 75];

        foreach (var value in stepValues)
        {
            var slider = new Slider
            {
                Min = min,
                Max = max,
                Value = value,
                Step = step,
                Width = width,
                ShowStepDots = true,
            };
            var ctx = new RecordingDrawingContext();
            slider.PaintContentForTest(ctx, new Rectangle(0, 0, width, height));

            var ellipses = ctx.Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).ToList();
            var dots = ellipses.Take(ellipses.Count - 2).OrderBy(d => d.X).ToList(); // dots paint before the thumb
            Assert.Equal(3, dots.Count); // interior steps only: 25, 50, 75

            var thumbOuter = ellipses[^2]; // outer stroke ellipse, painted first of the thumb's pair
            var thumbCenterX = thumbOuter.X + thumbOuter.W / 2f;

            // Index among Min-to-Max INTERIOR dots only — the endpoint dot at index 0 (value 0)
            // no longer exists, so every surviving index shifts down by one.
            var expectedDotIndex = (int)Math.Round(value / step) - 1;
            var dotCenterX = dots[expectedDotIndex].X + dots[expectedDotIndex].W / 2f;

            Assert.Equal(thumbCenterX, dotCenterX, 2); // same recording, Value == this exact step
        }
    }

    [Fact]
    public void ShowStepDots_Vertical_DotCenterAtStepValue_EqualsThumbCenter_SameRecording()
    {
        const double min = 0,
            max = 100,
            step = 25;
        const int width = 32,
            height = 200;
        // Endpoints (0, 100) carry no dot — the round-trip only makes sense for interior steps,
        // where a dot exists to compare against the thumb.
        double[] stepValues = [25, 50, 75];

        foreach (var value in stepValues)
        {
            var slider = new Slider
            {
                Orientation = Orientation.Vertical,
                Min = min,
                Max = max,
                Value = value,
                Step = step,
                Height = height,
                ShowStepDots = true,
            };
            var ctx = new RecordingDrawingContext();
            slider.PaintContentForTest(ctx, new Rectangle(0, 0, width, height));

            var ellipses = ctx.Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).ToList();
            var dots = ellipses.Take(ellipses.Count - 2).OrderBy(d => d.Y).ToList(); // top (Max) → bottom (Min)
            Assert.Equal(3, dots.Count); // interior steps only: 75, 50, 25 top to bottom

            var thumbOuter = ellipses[^2];
            var thumbCenterY = thumbOuter.Y + thumbOuter.H / 2f;

            // Dots are ordered top (Max) → bottom (Min); counted from Min the tick index was
            // (value / step), so counted from the top it was (stepCount - that) — but the
            // endpoint dot at top (index 0, value 100) no longer exists, so every surviving
            // index shifts down by one: stepCount - (value / step) - 1.
            var stepCount = (int)Math.Round((max - min) / step);
            var expectedDotIndex = stepCount - (int)Math.Round(value / step) - 1;
            var dotCenterY = dots[expectedDotIndex].Y + dots[expectedDotIndex].H / 2f;

            Assert.Equal(thumbCenterY, dotCenterY, 2);
        }
    }

    // ── T-3.7 (Slider-1): endpoint dots suppressed — a degenerate range whose only reachable
    // steps ARE the two endpoints must paint zero dots, not throw. ──

    [Fact]
    public void ShowStepDots_RangeAdmitsOnlyEndpoints_PaintsNoDots()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 50,
            Step = 100, // TickFractions yields exactly [0, 1] — both are endpoints
            ShowStepDots = true,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 240, 32));

        // Deliberately a raw total, not the file's Take(Count - 2) dot-only convention: the
        // expected dot count here is ZERO, and Take with a negative amount (Count - 2 going
        // negative) silently collapses to an empty sequence rather than throwing — so a
        // Take-based "0 dots" assertion would stay green even if the thumb itself under-painted
        // (e.g. 1 ellipse instead of 2). Asserting the raw total of exactly 2 pins the thumb's own
        // ellipse count too, which is the only way this particular (zero-dots) case stays a
        // meaningful pin.
        Assert.Equal(2, ctx.Rects.Count(r => r.Op == "FillEllipse"));
    }

    // ── T-3.7 (Slider-1): the endpoint-dot guard lives in the two DOT loops only — the ruler
    // (tick marks + Min/Max labels) shares TickFractions() but must render exactly as before. Both
    // features are exercised in the SAME recording so this is a direct proof of independence, not
    // an inference from two separate tests. ──

    [Fact]
    public void ShowStepDots_EndpointsSuppressed_RulerTicksAndLabelsUnaffected_SameRecording()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 40,
            Step = 25,
            Width = 240,
            ShowStepDots = true,
            ShowTicks = true,
            ShowTickLabels = true,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 240, 32));

        var ellipses = ctx.Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).ToList();
        var dots = ellipses.Take(ellipses.Count - 2).ToList(); // exclude the thumb's own 2 ellipses

        // Dots: 5 tick fractions (0, 0.25, 0.5, 0.75, 1) minus the 2 suppressed endpoints = 3
        // interior dots survive.
        Assert.Equal(3, dots.Count);

        // Ticks: all 5 tick fractions still draw a mark, including both endpoints — the dot guard
        // never touches PaintRulerHorizontal's own loop.
        Assert.Equal(5, ctx.Rects.Count(r => r.Op == "DrawLine"));

        // Labels: Min and Max always render regardless of the dot guard (RulerLabelEntries yields
        // them unconditionally, before it even looks at TickFractions()).
        Assert.Contains(ctx.Texts, t => t.Text == "0");
        Assert.Contains(ctx.Texts, t => t.Text == "100");
    }

    // ── T-5.8: ruler (ticks/labels outside the rail) ──

    [Fact]
    public void ShowTicks_DefaultsFalse()
    {
        var slider = new Slider();
        Assert.False(slider.ShowTicks);
    }

    [Fact]
    public void ShowTickLabels_DefaultsFalse()
    {
        var slider = new Slider();
        Assert.False(slider.ShowTickLabels);
    }

    // ── measure reservation: off must be byte-identical; on reserves extra CROSS-axis room only ──

    [Fact]
    public void MeasureOverride_RulerOff_Horizontal_ByteIdenticalToBaseline()
    {
        var baseline = new Slider();
        var explicitOff = new Slider { ShowTicks = false, ShowTickLabels = false };
        Assert.Equal(baseline.MeasureOverride(new Size(300, 40)), explicitOff.MeasureOverride(new Size(300, 40)));
    }

    [Fact]
    public void MeasureOverride_RulerOff_Vertical_ByteIdenticalToBaseline()
    {
        var baseline = new Slider { Orientation = Orientation.Vertical };
        var explicitOff = new Slider
        {
            Orientation = Orientation.Vertical,
            ShowTicks = false,
            ShowTickLabels = false,
        };
        Assert.Equal(baseline.MeasureOverride(new Size(40, 300)), explicitOff.MeasureOverride(new Size(40, 300)));
    }

    [Fact]
    public void MeasureOverride_ShowTicksOn_Horizontal_ReservesExtraHeightOnly()
    {
        var off = new Slider();
        var on = new Slider { ShowTicks = true };
        var offSize = off.MeasureOverride(new Size(300, 40));
        var onSize = on.MeasureOverride(new Size(300, 40));

        Assert.Equal(offSize.Width, onSize.Width);
        Assert.True(onSize.Height > offSize.Height, $"expected extra height, off={offSize.Height} on={onSize.Height}");
    }

    [Fact]
    public void MeasureOverride_ShowTickLabelsOn_Horizontal_ReservesExtraHeightOnly()
    {
        var off = new Slider();
        var on = new Slider { ShowTickLabels = true };
        var offSize = off.MeasureOverride(new Size(300, 40));
        var onSize = on.MeasureOverride(new Size(300, 40));

        Assert.Equal(offSize.Width, onSize.Width);
        Assert.True(onSize.Height > offSize.Height, $"expected extra height, off={offSize.Height} on={onSize.Height}");
    }

    [Fact]
    public void MeasureOverride_ShowTicksOn_Vertical_ReservesExtraWidthOnly()
    {
        var off = new Slider { Orientation = Orientation.Vertical };
        var on = new Slider { Orientation = Orientation.Vertical, ShowTicks = true };
        var offSize = off.MeasureOverride(new Size(40, 300));
        var onSize = on.MeasureOverride(new Size(40, 300));

        Assert.Equal(offSize.Height, onSize.Height);
        Assert.True(onSize.Width > offSize.Width, $"expected extra width, off={offSize.Width} on={onSize.Width}");
    }

    [Fact]
    public void MeasureOverride_ShowTickLabelsOn_Vertical_ReservesExtraWidthOnly()
    {
        var off = new Slider { Orientation = Orientation.Vertical };
        var on = new Slider { Orientation = Orientation.Vertical, ShowTickLabels = true };
        var offSize = off.MeasureOverride(new Size(40, 300));
        var onSize = on.MeasureOverride(new Size(40, 300));

        Assert.Equal(offSize.Height, onSize.Height);
        Assert.True(onSize.Width > offSize.Width, $"expected extra width, off={offSize.Width} on={onSize.Width}");
    }

    // ── tick painting ──

    [Fact]
    public void ShowTicks_Off_PaintsNoTickLines()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 40,
            Step = 25,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 240, 32));

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawLine");
    }

    [Fact]
    public void ShowTicks_On_PaintsOneLinePerTickFraction()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 40,
            Step = 25,
            ShowTicks = true,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 240, 32));

        Assert.Equal(5, ctx.Rects.Count(r => r.Op == "DrawLine"));
    }

    // ── the drift-trap pin: tick pixel positions must equal the THUMB's painted pixel position,
    // both production paint outputs from the SAME recording — the direct pixel-equality proof
    // T-5.7 landed for step dots (ShowStepDots_*_DotCenterAtStepValue_EqualsThumbCenter_SameRecording),
    // reused here instead of a snap-basin round-trip (±half a step tolerance, no teeth). ──

    [Fact]
    public void ShowTicks_Horizontal_TickCenterAtStepValue_EqualsThumbCenter_SameRecording()
    {
        const double min = 0,
            max = 100,
            step = 25;
        const int width = 240,
            height = 32;
        double[] stepValues = [0, 25, 50, 75, 100];

        foreach (var value in stepValues)
        {
            var slider = new Slider
            {
                Min = min,
                Max = max,
                Value = value,
                Step = step,
                Width = width,
                ShowTicks = true,
            };
            var ctx = new RecordingDrawingContext();
            slider.PaintContentForTest(ctx, new Rectangle(0, 0, width, height));

            var ticks = ctx.Rects.Where(r => r.Op == "DrawLine").OrderBy(r => r.X).ToList();
            Assert.Equal(5, ticks.Count);

            var thumbOuter = ctx.Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).Last();
            var thumbCenterX = thumbOuter.X + thumbOuter.W / 2f;

            var expectedTickIndex = (int)Math.Round(value / step);
            var tickCenterX = ticks[expectedTickIndex].X + ticks[expectedTickIndex].W / 2f;

            Assert.Equal(thumbCenterX, tickCenterX, 2); // same recording, Value == this exact step
        }
    }

    [Fact]
    public void ShowTicks_Vertical_TickCenterAtStepValue_EqualsThumbCenter_SameRecording()
    {
        const double min = 0,
            max = 100,
            step = 25;
        const int width = 32,
            height = 200;
        double[] stepValues = [0, 25, 50, 75, 100];

        foreach (var value in stepValues)
        {
            var slider = new Slider
            {
                Orientation = Orientation.Vertical,
                Min = min,
                Max = max,
                Value = value,
                Step = step,
                Height = height,
                ShowTicks = true,
            };
            var ctx = new RecordingDrawingContext();
            slider.PaintContentForTest(ctx, new Rectangle(0, 0, width, height));

            var ticks = ctx.Rects.Where(r => r.Op == "DrawLine").OrderBy(r => r.Y).ToList();
            Assert.Equal(5, ticks.Count);

            var thumbOuter = ctx.Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).Last();
            var thumbCenterY = thumbOuter.Y + thumbOuter.H / 2f;

            // Ticks are ordered top (Max) → bottom (Min); counted from Min the tick index is
            // (value / step), so counted from the top (this ordering) it's (stepCount - that).
            var stepCount = (int)Math.Round((max - min) / step);
            var expectedTickIndex = stepCount - (int)Math.Round(value / step);
            var tickCenterY = ticks[expectedTickIndex].Y + ticks[expectedTickIndex].H / 2f;

            Assert.Equal(thumbCenterY, tickCenterY, 2); // same recording, Value == this exact step
        }
    }

    // ── label thinning: Min/Max always render; interior step labels thin out once dense ──

    [Fact]
    public void ShowTickLabels_SparseSteps_RendersEveryInteriorLabel_WhenTheyFit()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Step = 25,
            Width = 320,
            ShowTickLabels = true,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 320, 32));

        // Min, 25, 50, 75, Max — 5 reachable steps, all fit comfortably on a 320px track.
        Assert.Equal(5, ctx.Texts.Count);
        Assert.Contains(ctx.Texts, t => t.Text == "0");
        Assert.Contains(ctx.Texts, t => t.Text == "100");
    }

    [Fact]
    public void ShowTickLabels_DenseSteps_ThinsInteriorLabels_ButAlwaysShowsMinAndMax()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Step = 5, // 21 reachable steps — one label each would crowd a 240px track illegibly
            Width = 240,
            ShowTickLabels = true,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 240, 32));

        Assert.Contains(ctx.Texts, t => t.Text == "0");
        Assert.Contains(ctx.Texts, t => t.Text == "100");
        Assert.True(ctx.Texts.Count > 2, "expected at least some interior labels to survive thinning");
        Assert.True(ctx.Texts.Count < 21, $"expected fewer than one label per reachable step (21), got {ctx.Texts.Count}");
    }

    // ── review fix: the two assertions above only bound the COUNT of rendered labels — they'd pass
    // just as happily if an interior label like "95" overlapped the always-rendered "100" endpoint
    // (the stride only guarantees spacing between INTERIOR labels, never checked against Min/Max).
    // These two pin the actual pixel geometry: no two rendered label extents may intersect, for
    // either orientation. ──

    [Fact]
    public void ShowTickLabels_DenseSteps_Horizontal_NoRenderedLabelsOverlap()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Step = 5,
            Width = 240,
            ShowTickLabels = true,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 240, 32));

        var labels = ctx.Texts.OrderBy(t => t.X).ToList();
        Assert.True(labels.Count > 2, "expected at least some interior labels to survive thinning");
        for (var i = 0; i < labels.Count - 1; i++)
        {
            var rightEdge = labels[i].X + labels[i].W;
            Assert.True(
                rightEdge <= labels[i + 1].X + 0.01f,
                $"label '{labels[i].Text}' [{labels[i].X}, {rightEdge}] overlaps '{labels[i + 1].Text}' starting at {labels[i + 1].X}"
            );
        }
    }

    [Fact]
    public void ShowTickLabels_DenseSteps_Vertical_NoRenderedLabelsOverlap()
    {
        var slider = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 100,
            Step = 5,
            Height = 240,
            ShowTickLabels = true,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 240));

        var labels = ctx.Texts.OrderBy(t => t.Y).ToList();
        Assert.True(labels.Count > 2, "expected at least some interior labels to survive thinning");
        for (var i = 0; i < labels.Count - 1; i++)
        {
            var bottomEdge = labels[i].Y + labels[i].H;
            Assert.True(
                bottomEdge <= labels[i + 1].Y + 0.01f,
                $"label '{labels[i].Text}' [{labels[i].Y}, {bottomEdge}] overlaps '{labels[i + 1].Text}' starting at {labels[i + 1].Y}"
            );
        }
    }

    [Fact]
    public void ShowTickLabels_Vertical_ThinningUsesFontHeight_NotTextWidth()
    {
        // trackLength = 260 - 2*8 = 244, perStepBudget = 244 * (5/100) = 12.2px — bigger than
        // FontSizeSm (12, the CORRECT vertical along-track extent) but smaller than the widest
        // interior text's WIDTH (e.g. "95" at ~14.4px under the test's fake text-measure formula).
        // Measuring vertical crowding by text width (the bug) would have thinned this track even
        // though the labels — stacked by HEIGHT — all fit without touching each other.
        var slider = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 100,
            Step = 5,
            Height = 260,
            ShowTickLabels = true,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 260));

        // Min, Max, and all 19 interior steps (5..95) — nothing dropped by stride thinning.
        Assert.Equal(21, ctx.Texts.Count);
    }

    [Fact]
    public void MeasureOverride_ShowTickLabelsOn_Vertical_ReservesForWidestRenderedLabel_NotJustMinMax()
    {
        // Step=50 over Min=0/Max=100 reaches exactly one interior step (fraction 0.5, value 50) —
        // ValueFormat makes THAT ONE label deliberately much wider than either endpoint's own text,
        // the same shape as the review's "87.5 wider than 100" example. The old VerticalRulerReserve
        // only ever measured Min/Max, so it would under-reserve here and let this label paint past
        // the box (clipped by an ancestor's ClipChildren).
        var wide = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 100,
            Step = 50,
            Height = 300,
            ShowTickLabels = true,
            ValueFormat = v => v == 50 ? "WIDE-INTERIOR-LABEL" : v.ToString("0", CultureInfo.InvariantCulture),
        };

        // Step defaults to 1 here — 101 reachable steps exceeds TickFractions' 60-tick cap, so
        // TickFractions() (and therefore every interior candidate) yields nothing: only Min/Max
        // ("0"/"100") ever render, giving a clean "Min/Max only" baseline for comparison.
        var narrow = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 100,
            Height = 300,
            ShowTickLabels = true,
        };

        var wideSize = wide.MeasureOverride(new Size(40, 300));
        var narrowSize = narrow.MeasureOverride(new Size(40, 300));

        Assert.True(
            wideSize.Width > narrowSize.Width,
            $"expected reservation to grow for a wide interior label, wide={wideSize.Width} narrow={narrowSize.Width}"
        );
    }

    [Fact]
    public void ShowTickLabels_Off_PaintsNoText()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Step = 25,
            Width = 240,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 240, 32));

        Assert.Empty(ctx.Texts);
    }

    // ── T-3.9 (Slider-3): a short, dense VERTICAL slider must still paint every tick mark, but only
    // a readable, ROUND ("milestone") subset of labels — never an arbitrary stride that lands on
    // odd values like 5/25/45/65/85. Ticks themselves are never thinned (TickFractions has no
    // stride concept at all); RulerLabelEntries' interior stride is now snapped to the nearest
    // {1,2,5,10,20,50,100,...} milestone-ladder value AT OR ABOVE the raw crowding ratio, and
    // anchored at Min (step-index 0) rather than at the first interior candidate — see the fix's
    // doc comment on RulerLabelEntries for why that anchor is what makes the survivors land on
    // round multiples of Step instead of an arbitrary offset stride. ──

    [Fact]
    public void ShowTickLabels_Vertical_TightHeight_KeepsOnlyMilestoneLabels()
    {
        // Fixture: Min=0, Max=100, Step=5, Height=120 (ThumbInset=8 both ends) ->
        //   trackLength = 120 - 2x8 = 104, perStepBudget = 104 x (5/100) = 5.2.
        // LineHeightFakeContext's fixed contract: MeasureText height = fontSize x 1.3, and the
        // vertical along-track extent is ALWAYS that height (AlongTrackLabelExtent ignores text
        // for Orientation.Vertical) -> widest = 12 x 1.3 = 15.6.
        // raw ratio = widest / perStepBudget = 15.6 / 5.2 = 3.0 exactly.
        // Old code: stride = ceil(3.0) = 3 (arbitrary -> would have produced 5/20/35/50/65/80/95-ish
        // non-round survivors, depending on the old first-interior-candidate anchor).
        // New code: stride snaps UP to the nearest milestone-ladder value {1,2,5,10,20,50,100,...}
        // that is >= 3.0, which is 5 - and is anchored at Min (step-index 0), not at the first
        // interior candidate. Surviving interior step-indices are multiples of 5 within the
        // reachable interior range 1..19 (stepCount=20, both ends already yielded separately):
        // step-index 5, 10, 15 -> values 25, 50, 75.
        // Endpoint clearance needs (15.6+15.6)/2 = 15.6px from each end (minExtent = maxExtent =
        // widest = 15.6, all equal for vertical): 25 is 0.25x104=26px from Min and 78px from Max;
        // 50 is 52px from both; 75 is 78px from Min and 26px from Max - all clear 15.6px easily.
        // Expected rendered VALUE set: Min(0), 25, 50, 75, Max(100) - the exact "0/25/50/75/100"
        // milestone pattern the backlog item asks for, never an arbitrary stride.
        var slider = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 100,
            Step = 5,
            Height = 120,
            ShowTickLabels = true,
        };
        var ctx = new LineHeightFakeContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 120));

        var values = ctx
            .Texts.Select(t => t.Text)
            .OrderBy(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture))
            .ToList();
        Assert.Equal(["0", "25", "50", "75", "100"], values);
    }

    // ── review follow-up: RulerLabelEntries is SHARED — the ladder+anchor fix above is not actually
    // vertical-specific, since only AlongTrackLabelExtent's extent SOURCE differs by orientation
    // (vertical always returns the line height; horizontal measures each candidate's own text
    // width). This pin covers the horizontal side of the same shared fix at a narrow width, where
    // thinning is tight enough to bite. ──

    [Fact]
    public void ShowTickLabels_Horizontal_NarrowWidth_KeepsOnlyMilestoneLabels()
    {
        // Fixture: Min=0, Max=100, Step=5, Width=132 (horizontal) -> ThumbInset=8,
        //   trackWidth = 132 - 2x8 = 116, perStepBudget = 116 x (5/100) = 5.8.
        // RecordingDrawingContext's fake MeasureText width = text.Length x fontSize x 0.6 =
        //   text.Length x 12 x 0.6 = text.Length x 7.2. The widest interior candidates are the
        //   2-digit values 10..95 (width = 2 x 7.2 = 14.4); "5" alone is 1 digit (7.2).
        // raw ratio = 14.4 / 5.8 = 2.4828... -> the {1,2,5,10,20,50,100,...} ladder snaps this UP
        //   to 5 (not the old ceil(2.4828)=3, which - anchored at the first interior candidate,
        //   not at Min - produced the non-round survivor set 20/35/50/65/80 after endpoint
        //   clearance dropped its own closest-to-Min/Max candidates 5 and 95).
        // Anchored at Min (step-index 0): survivors at step-index 5, 10, 15 -> values 25, 50, 75.
        // Endpoint clearance: minExtent = width("0") = 7.2, maxExtent = width("100") = 21.6.
        //   25: pixelsFromMin = 0.25x116=29 > (14.4+7.2)/2=10.8; pixelsFromMax = 87 > (14.4+21.6)/2=18 -> survive
        //   50: pixelsFromMin = 58 > 10.8; pixelsFromMax = 58 > 18 -> survive
        //   75: pixelsFromMin = 87 > 10.8; pixelsFromMax = 29 > 18 -> survive
        // Expected rendered VALUE set: Min(0), 25, 50, 75, Max(100) - the same round milestone
        // pattern as the vertical fixture above, confirming the shared fix behaves identically.
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Step = 5,
            Width = 132,
            ShowTickLabels = true,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 132, 32));

        var values = ctx
            .Texts.Select(t => t.Text)
            .OrderBy(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture))
            .ToList();
        Assert.Equal(["0", "25", "50", "75", "100"], values);
    }

    [Fact]
    public void ShowTicks_Vertical_TightHeight_AllReachableStepsStillPaint_EvenWhenLabelsThin()
    {
        // Min=0, Max=100, Step=5 -> stepCount = floor(100/5) = 20 -> 21 reachable tick fractions
        // (0, 5, 10, ..., 100). TickFractions() has no thinning concept at all - the backlog says
        // "show full ticks" - so the exact mark count must hold regardless of how tight the track
        // is or how many labels the SAME geometry causes RulerLabelEntries to drop. 21 is derived
        // purely from Min/Max/Step, independent of Height or the fake's line height.
        var slider = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 100,
            Step = 5,
            Height = 120, // tight enough that ShowTickLabels_Vertical_TightHeight_KeepsOnlyMilestoneLabels
            // above drops most interior labels at this same geometry.
            ShowTicks = true,
            ShowTickLabels = true,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 120));

        var tickMarks = ctx.Rects.Count(r => r.Op == "DrawLine");
        Assert.Equal(21, tickMarks);
    }

    [Fact]
    public void ShowTickLabels_Vertical_TightHeight_NoRenderedLabelsOverlap()
    {
        // Same tight fixture as the milestone-value pin above (Height=120), checked the way the
        // pre-existing ShowTickLabels_DenseSteps_Vertical_NoRenderedLabelsOverlap checks its own
        // (looser, Height=240) fixture: every rendered label's box must end before the next one's
        // box starts, with no hardcoded expectation of which values survive.
        var slider = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 100,
            Step = 5,
            Height = 120,
            ShowTickLabels = true,
        };
        var ctx = new RecordingDrawingContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 120));

        var labels = ctx.Texts.OrderBy(t => t.Y).ToList();
        Assert.True(labels.Count > 2, "expected at least some interior labels to survive thinning");
        for (var i = 0; i < labels.Count - 1; i++)
        {
            var bottomEdge = labels[i].Y + labels[i].H;
            Assert.True(
                bottomEdge <= labels[i + 1].Y + 0.01f,
                $"label '{labels[i].Text}' [{labels[i].Y}, {bottomEdge}] overlaps '{labels[i + 1].Text}' starting at {labels[i + 1].Y}"
            );
        }
    }

    // ── T-3.8 review finding #1 (handed to T-3.9): PaintRulerVertical centers each label at
    // "y - lineHeight/2", and the Max label sits at y = ThumbInset (a density-invariant constant,
    // 8px), while the real line height DOES scale with density - so at Spacious the Min/Max label
    // boxes overhang the control's own [0, Height] bounds by about half a pixel. Fixed by clamping
    // the label's Y to stay within [0, Height] rather than growing the user's explicit Height. ──

    [Fact]
    public void PaintRulerVertical_Spacious_EndpointLabels_ClampToControlBounds()
    {
        try
        {
            ThemeManager.SetDensity(Density.Spacious);
            var t = ThemeManager.Current;

            // Independent measurement primitive (DWriteTextMeasurer is not the code under test -
            // Slider is) rather than a hardcoded pixel: real DirectWrite line height for "0" at
            // FontSizeSm/Spacious on THIS machine, machine-adaptive but exact.
            var realLineHeight = DWriteTextMeasurer.Instance.MeasureText("0", t.FontFamily, t.FontSizeSm, 0).Height;
            var ctx = new LineHeightFakeContext { LineHeightMultiplier = realLineHeight / t.FontSizeSm };

            const int height = 120;
            const int thumbInset = 8; // Slider.ThumbInset = ThumbRadius(8) + ThumbStroke(1)/2(int div) = 8
            var slider = new Slider
            {
                Orientation = Orientation.Vertical,
                Min = 0,
                Max = 100,
                Height = height,
                ShowTickLabels = true,
            };
            slider.PaintContentForTest(ctx, new Rectangle(0, 0, 32, height));

            var minLabel = ctx.Texts.Single(l => l.Text == "0");
            var maxLabel = ctx.Texts.Single(l => l.Text == "100");

            // Pre-fix (uncentred clamp): minLabel.Y = trackBottom - lineHeight/2 =
            // (height - thumbInset) - lineHeight/2, whose bottom edge = that + lineHeight would
            // exceed `height` whenever lineHeight/2 > thumbInset (true at Spacious - measured
            // 8.65 > 8). The fix clamps the box to [0, height].
            var expectedMinY = MathF.Max(0f, MathF.Min(height - thumbInset - realLineHeight / 2f, height - realLineHeight));
            var expectedMaxY = MathF.Max(0f, MathF.Min(thumbInset - realLineHeight / 2f, height - realLineHeight));

            Assert.Equal(expectedMinY, minLabel.Y, 3);
            Assert.Equal(expectedMaxY, maxLabel.Y, 3);
            Assert.True(
                minLabel.Y + minLabel.H <= height + 0.001f,
                $"Min label bottom {minLabel.Y + minLabel.H} exceeds control height {height}"
            );
            Assert.True(maxLabel.Y >= -0.001f, $"Max label top {maxLabel.Y} sits above the control's own top edge (0)");
        }
        finally
        {
            ThemeManager.SetDensity(Density.Comfortable);
        }
    }

    // ── T-3.8 review finding #2 (handed to T-3.9): AlongTrackLabelExtent's vertical branch ignores
    // its `text` argument and always returns TickLabelLineHeight(ctx) - yet RulerLabelEntries called
    // it once for Min, once for Max, once per interior candidate while scanning for the widest, and
    // once more per SURVIVING candidate: on the ctx-less measure path (MeasureOverride /
    // VerticalRulerReserve), each of those was a full COM text-layout create/query/release
    // (DWriteTextMeasurer caches formats, never measurements). Fixed by computing the vertical
    // extent once and reusing it. ──

    [Fact]
    public void RulerLabelEntries_Vertical_DenseSteps_MeasuresLineHeightOnce_NotPerCandidate()
    {
        // Min=10 (not 0) so no rendered label's own text ever collides with the literal "0" that
        // TickLabelLineHeight always measures - every MeasureTextCallsByText["0"] hit is
        // unambiguously a line-height probe, never a coincidental label-width probe.
        // Post-fix count is exactly 2: one from PaintRulerVertical's own (unrelated, pre-existing)
        // `TickLabelLineHeight(ctx)` call before its render loop, and ONE from RulerLabelEntries
        // itself (minExtent's single AlongTrackLabelExtent call, cached and reused for
        // maxExtent/widest/every survivor rather than re-measured 19+ more times).
        var slider = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 10,
            Max = 110,
            Step = 5,
            Height = 260,
            ShowTickLabels = true,
        };
        var ctx = new LineHeightFakeContext();
        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 32, 260));

        Assert.Equal(2, ctx.MeasureTextCallsByText.GetValueOrDefault("0"));
    }

    // ── v0.7b: the drag boundary, published for interactive-session callers ──

    [Fact]
    public void DragCompleted_FiresOnceWithTheFinalValue()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Step = 1,
            Width = 200,
        };
        slider.MeasureOverride(new Size(200, 40));
        var completed = new List<double>();
        slider.DragCompleted += v => completed.Add(v);

        slider.OnMouseDown(MouseButton.Left, 100, 20);
        slider.OnMouseMove(150, 20);
        slider.OnMouseUp(MouseButton.Left, 150, 20);

        Assert.Single(completed);
        Assert.Equal(slider.Value, completed[0]);
    }

    /// <summary>
    /// The distinction the adjustment panel depends on: Escape must NOT look like a release, because a
    /// release commits a history entry and Escape must not write one.
    /// </summary>
    [Fact]
    public void Escape_RaisesDragCancelled_AndNeverDragCompleted()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Step = 1,
            Width = 200,
        };
        slider.MeasureOverride(new Size(200, 40));
        int completed = 0,
            cancelled = 0;
        slider.DragCompleted += _ => completed++;
        slider.DragCancelled += () => cancelled++;

        slider.OnMouseDown(MouseButton.Left, 100, 20);
        slider.OnMouseMove(150, 20);
        Assert.True(slider.OnKeyDown(0x1B, shift: false)); // VK_ESCAPE

        Assert.Equal(0, completed);
        Assert.Equal(1, cancelled);
    }

    /// <summary>
    /// A mouse-up that ends no drag must stay silent. Without this, a stray release over a slider would
    /// commit a history entry for a gesture that never happened.
    /// </summary>
    [Fact]
    public void MouseUp_WithoutADrag_RaisesNothing()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Step = 1,
            Width = 200,
        };
        slider.MeasureOverride(new Size(200, 40));
        int completed = 0,
            cancelled = 0;
        slider.DragCompleted += _ => completed++;
        slider.DragCancelled += () => cancelled++;

        slider.OnMouseUp(MouseButton.Left, 150, 20);

        Assert.Equal(0, completed);
        Assert.Equal(0, cancelled);
    }

    [Fact]
    public void Escape_WithoutADrag_RaisesNothing()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Step = 1,
            Width = 200,
        };
        slider.MeasureOverride(new Size(200, 40));
        int cancelled = 0;
        slider.DragCancelled += () => cancelled++;

        slider.OnKeyDown(0x1B, shift: false);

        Assert.Equal(0, cancelled);
    }

    // ── v0.7c Task 16: an interrupted drag must still complete — capture theft, Enabled = false,
    // and disposal are all drag-ending paths that previously fired neither DragCompleted nor
    // DragCancelled, leaking an open scrub session. ──

    /// <summary>
    /// Capture stolen mid-drag (alt-tab, a popup taking capture) delivers WM_CAPTURECHANGED to this
    /// control's own HandleMessage. Also proves a real mouse-up delivered afterward — the OS still
    /// owes this button press an up-event even though capture already moved elsewhere — cannot then
    /// fire DragCompleted for a drag that was already cancelled.
    /// </summary>
    [Fact]
    public void CaptureLost_MidDrag_RaisesDragCancelledOnce_NeverDragCompleted()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Step = 1,
            Width = 200,
        };
        slider.MeasureOverride(new Size(200, 40));
        int completed = 0,
            cancelled = 0;
        slider.DragCompleted += _ => completed++;
        slider.DragCancelled += () => cancelled++;

        slider.OnMouseDown(MouseButton.Left, 100, 20);
        slider.OnMouseMove(150, 20);
        slider.HandleMessage(NativeConstants.WM_CAPTURECHANGED, IntPtr.Zero, IntPtr.Zero);

        Assert.Equal(1, cancelled);
        Assert.Equal(0, completed);

        slider.OnMouseUp(MouseButton.Left, 150, 20);
        Assert.Equal(1, cancelled);
        Assert.Equal(0, completed);
    }

    /// <summary>
    /// Enabled flipping to false mid-drag must end the drag rather than leave capture (and
    /// _preDragValue) dangling — OnMouseMove/OnMouseDown already gate on Enabled, so nothing else
    /// would ever clear them. Also proves a subsequent real mouse-up cannot fire DragCompleted for
    /// a drag already cancelled by the disable.
    /// </summary>
    [Fact]
    public void EnabledSetFalse_MidDrag_RaisesDragCancelledOnce_NeverDragCompleted()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Step = 1,
            Width = 200,
        };
        slider.MeasureOverride(new Size(200, 40));
        int completed = 0,
            cancelled = 0;
        slider.DragCompleted += _ => completed++;
        slider.DragCancelled += () => cancelled++;

        slider.OnMouseDown(MouseButton.Left, 100, 20);
        slider.OnMouseMove(150, 20);
        slider.Enabled = false;

        Assert.Equal(1, cancelled);
        Assert.Equal(0, completed);

        slider.OnMouseUp(MouseButton.Left, 150, 20);
        Assert.Equal(1, cancelled);
        Assert.Equal(0, completed);
    }

    /// <summary>
    /// Disposal mid-drag must end the drag too — a caller driving an interactive session otherwise
    /// holds its slot open forever once the slider that would have told it is gone.
    /// </summary>
    [Fact]
    public void Disposed_MidDrag_RaisesDragCancelledOnce_NeverDragCompleted()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Step = 1,
            Width = 200,
        };
        slider.MeasureOverride(new Size(200, 40));
        int completed = 0,
            cancelled = 0;
        slider.DragCompleted += _ => completed++;
        slider.DragCancelled += () => cancelled++;

        slider.OnMouseDown(MouseButton.Left, 100, 20);
        slider.OnMouseMove(150, 20);
        slider.Dispose();

        Assert.Equal(1, cancelled);
        Assert.Equal(0, completed);
    }

    // ── Padding: the track paints inside the content box, so the press mapping reads the same box ──

    [Theory]
    [InlineData(Orientation.Horizontal)]
    [InlineData(Orientation.Vertical)]
    public void Padding_APressOnThePaintedThumb_LandsOnItsValue(Orientation orientation)
    {
        bool vertical = orientation == Orientation.Vertical;
        int width = vertical ? 40 : 300;
        int height = vertical ? 300 : 40;
        var slider = new Slider
        {
            Orientation = orientation,
            Min = 0,
            Max = 100,
            Step = 1,
            Value = 25,
            Padding = vertical ? new Padding(4, 40, 4, 20) : new Padding(40, 4, 20, 4),
            BorderThickness = new BorderThickness(2f),
        };
        slider.ArrangeOverride(new Rectangle(0, 0, width, height));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(slider, ctx, width, height);

        var thumb = ctx.Rects.Where(r => r.Op == "FillEllipse").OrderBy(r => r.Sequence).Last();
        int cx = (int)MathF.Round(thumb.X + thumb.W / 2f);
        int cy = (int)MathF.Round(thumb.Y + thumb.H / 2f);
        slider.Value = 0;

        slider.OnMouseDown(MouseButton.Left, cx, cy);

        Assert.Equal(25, slider.Value, 3);
    }

    [Theory]
    [InlineData(Orientation.Horizontal, 64, 12)]
    [InlineData(Orientation.Vertical, 12, 64)]
    public void Padding_UnboundedMeasureGrowsByTheInsets(Orientation orientation, int extraWidth, int extraHeight)
    {
        bool vertical = orientation == Orientation.Vertical;
        var plain = new Slider { Orientation = orientation }.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        var padded = new Slider
        {
            Orientation = orientation,
            Padding = vertical ? new Padding(4, 40, 4, 20) : new Padding(40, 4, 20, 4),
            BorderThickness = new BorderThickness(2f),
        }.MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        Assert.Equal(plain.Width + extraWidth, padded.Width);
        Assert.Equal(plain.Height + extraHeight, padded.Height);
    }

    [Fact]
    public void Padding_BoundedMeasureStillTakesTheOffer_AndTheMinimumGrows()
    {
        var slider = new Slider { Padding = new Padding(40, 4, 20, 4), BorderThickness = new BorderThickness(2f) };

        Assert.Equal(300, slider.MeasureOverride(new Size(300, 40)).Width);
        Assert.Equal(120 + 64, slider.MeasureOverride(new Size(50, 40)).Width);
    }

    [Fact]
    public void Padding_VerticalBoundedMeasureStillTakesTheOffer_AndTheMinimumGrows()
    {
        var slider = new Slider
        {
            Orientation = Orientation.Vertical,
            Padding = new Padding(4, 40, 4, 20),
            BorderThickness = new BorderThickness(2f),
        };

        Assert.Equal(300, slider.MeasureOverride(new Size(40, 300)).Height);
        Assert.Equal(96 + 64, slider.MeasureOverride(new Size(40, 50)).Height);
    }

    [Fact]
    public void Padding_TheVerticalRulerReserveReadsTheContentLength()
    {
        // Both sliders have a 30 px content length, so the same labels render and the same ruler is reserved.
        var plain = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 10,
            Step = 2.5,
            ShowTickLabels = true,
            Height = 30,
        }.MeasureOverride(new Size(400, 400));
        var padded = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 10,
            Step = 2.5,
            ShowTickLabels = true,
            Height = 94,
            Padding = new Padding(4, 40, 4, 20),
            BorderThickness = new BorderThickness(2f),
        }.MeasureOverride(new Size(400, 400));

        Assert.Equal(plain.Width + 12, padded.Width); // 4 + 4 + 2 * 2
    }

    [Fact]
    public void AStrongRail_PaintsInTheBorderToken()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 50,
            StrongRail = true,
            Width = 200,
            Height = 24,
        };
        var ctx = new RecordingDrawingContext();

        slider.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 24));

        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.Border);
    }
}
