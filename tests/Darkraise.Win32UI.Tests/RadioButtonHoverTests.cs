namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// RadioButton's unselected ring fill/stroke across rest/hover/pressed — the host-relative twin of
/// <see cref="CheckBoxHoverTests"/> (S-10 mirrors S-9): the circle rests at <c>Surface1</c>, so its
/// steps come from <c>Tokens.HoverStepFor(HostSurface, restFill: SurfaceLevel.Surface1)</c>.
/// The ring is painted as two ellipses: the outer one is the stroke, the inner one the fill.
/// </summary>
[Collection("ThemeManager")]
public class RadioButtonHoverTests
{
    public RadioButtonHoverTests() => ThemeManager.Initialize();

    private static bool ColorEq(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B && a.A == b.A;

    private static RadioButton Hosted(SurfaceLevel surface, RadioButton rb)
    {
        var host = new Panel { Surface = surface };
        host.Add(rb);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 60, 40));
        return rb;
    }

    private static RecordingDrawingContext PaintIndicator(RadioButton rb)
    {
        var ctx = new RecordingDrawingContext();
        rb.OnPaintContent(ctx, new Rectangle(0, 0, 18, 18));
        return ctx;
    }

    [Fact]
    public void Unselected_RestFill_IsSurface1()
    {
        var t = ThemeManager.Current;
        var ctx = PaintIndicator(Hosted(SurfaceLevel.Base, new RadioButton()));

        Assert.Contains(ctx.Rects, r => r.Op == "FillEllipse" && ColorEq(r.Color, t.Surface1));
    }

    [Fact]
    public void Unselected_OnBaseHost_HoverFill_IsSurface2()
    {
        var t = ThemeManager.Current;
        var rb = Hosted(SurfaceLevel.Base, new RadioButton());
        rb.IsHovered = true;

        Assert.Contains(PaintIndicator(rb).Rects, r => r.Op == "FillEllipse" && ColorEq(r.Color, t.Surface2));
    }

    [Fact]
    public void Unselected_OnOverlayHost_HoverFill_IsSurface3()
    {
        // The popover/menu case the old hardcode was written for — still Surface3, now resolved.
        var t = ThemeManager.Current;
        var rb = Hosted(SurfaceLevel.Overlay, new RadioButton());
        rb.IsHovered = true;

        Assert.Contains(PaintIndicator(rb).Rects, r => r.Op == "FillEllipse" && ColorEq(r.Color, t.Surface3));
    }

    [Fact]
    public void Unselected_PressedStroke_IsBorderHover_NotBorderFocus()
    {
        // §6: pressed is a neutral state — the accent BorderFocus stroke is reserved for
        // focus-visible (S-10's accent leak). The stroke ellipse paints first.
        var t = ThemeManager.Current;
        var rb = Hosted(SurfaceLevel.Base, new RadioButton());
        rb.IsHovered = true;
        rb.IsPressed = true;

        var stroke = PaintIndicator(rb).Rects.Find(r => r.Op == "FillEllipse");
        Assert.True(ColorEq(stroke.Color, t.BorderHover));
    }

    // ── T-5.2: the RadioButton size ramp — Sm/Md/Lg per-size indicator/gap/font resolution via
    // SizeMetrics(), the identical recipe to CheckBoxSizeRampTests (T-2.1). Md must reproduce the
    // pre-ramp RadioButton exactly (18px indicator, SpacingSm gap, FontSizeMd label); a manual
    // RadioButton.IndicatorSize/IndicatorGap override still beats the ramp at every ControlSize.

    [Fact]
    public void Default_Size_IsMd() => Assert.Equal(ControlSize.Md, new RadioButton().Size);

    [Fact]
    public void Md_IndicatorSize_Is18_ByteForByte() => Assert.Equal(18, new RadioButton().IndicatorSize);

    [Fact]
    public void Md_IndicatorGap_Is8_ByteForByte()
    {
        Assert.Equal(ThemeManager.Current.SpacingSm, new RadioButton().IndicatorGap);
        Assert.Equal(8, new RadioButton().IndicatorGap);
    }

    [Theory]
    [InlineData(ControlSize.Sm, 14)]
    [InlineData(ControlSize.Md, 18)]
    [InlineData(ControlSize.Lg, 22)]
    public void PerSize_IndicatorSize_MatchesRamp(ControlSize size, int expected) =>
        Assert.Equal(expected, new RadioButton { Size = size }.IndicatorSize);

    [Fact]
    public void PerSize_IndicatorSize_StrictlyIncreases()
    {
        var sm = new RadioButton { Size = ControlSize.Sm }.IndicatorSize;
        var md = new RadioButton { Size = ControlSize.Md }.IndicatorSize;
        var lg = new RadioButton { Size = ControlSize.Lg }.IndicatorSize;
        Assert.True(sm < md, $"{sm} !< {md}");
        Assert.True(md < lg, $"{md} !< {lg}");
    }

    [Fact]
    public void PerSize_IndicatorGap_StrictlyIncreases()
    {
        var sm = new RadioButton { Size = ControlSize.Sm }.IndicatorGap;
        var md = new RadioButton { Size = ControlSize.Md }.IndicatorGap;
        var lg = new RadioButton { Size = ControlSize.Lg }.IndicatorGap;
        Assert.True(sm < md, $"{sm} !< {md}");
        Assert.True(md < lg, $"{md} !< {lg}");
    }

    [Theory]
    [InlineData(ControlSize.Sm)]
    [InlineData(ControlSize.Md)]
    [InlineData(ControlSize.Lg)]
    public void PerSize_FontSize_MatchesToken(ControlSize size)
    {
        var tokens = ThemeManager.Current;
        var expected = size switch
        {
            ControlSize.Sm => tokens.FontSizeSm,
            ControlSize.Lg => tokens.FontSizeLg,
            _ => tokens.FontSizeMd,
        };

        var rb = new RadioButton { Text = "Label", Size = size };
        var ctx = new RecordingDrawingContext();
        rb.OnPaintContent(ctx, new Rectangle(0, 0, 200, 40));
        var textOp = Assert.Single(ctx.Texts);
        Assert.Equal(expected, textOp.FontSize);
    }

    // ── Measure/paint agreement: the same SizeMetrics() lookup drives both passes ──

    [Theory]
    [InlineData(ControlSize.Sm)]
    [InlineData(ControlSize.Md)]
    [InlineData(ControlSize.Lg)]
    public void Paint_TextOp_FontSize_MatchesMeasureFontSize(ControlSize size)
    {
        var tokens = ThemeManager.Current;
        var expectedFontSize = size switch
        {
            ControlSize.Sm => tokens.FontSizeSm,
            ControlSize.Lg => tokens.FontSizeLg,
            _ => tokens.FontSizeMd,
        };

        var rb = new RadioButton { Text = "Notify me", Size = size };
        var measuredWidth = rb.MeasureOverride(new Size(400, 400)).Width;
        var expectedTextWidth = (int)ThemeRenderer.Instance.MeasureText("Notify me", expectedFontSize).Width;
        Assert.Equal(rb.IndicatorSize + rb.IndicatorGap + expectedTextWidth, measuredWidth);

        var ctx = new RecordingDrawingContext();
        rb.OnPaintContent(ctx, new Rectangle(0, 0, measuredWidth, 40));
        var textOp = Assert.Single(ctx.Texts);
        Assert.Equal(expectedFontSize, textOp.FontSize);
    }

    // ── Manual override beats the ramp at every Size (the existing sentinel mechanism) ──

    [Theory]
    [InlineData(ControlSize.Sm)]
    [InlineData(ControlSize.Md)]
    [InlineData(ControlSize.Lg)]
    public void ManualIndicatorSize_WinsOverRamp(ControlSize size)
    {
        var rb = new RadioButton { Size = size, IndicatorSize = 30 };
        Assert.Equal(30, rb.IndicatorSize);
    }

    [Theory]
    [InlineData(ControlSize.Sm)]
    [InlineData(ControlSize.Md)]
    [InlineData(ControlSize.Lg)]
    public void ManualIndicatorGap_WinsOverRamp(ControlSize size)
    {
        var rb = new RadioButton { Size = size, IndicatorGap = 20 };
        Assert.Equal(20, rb.IndicatorGap);
    }

    // ── Setter guard + change effect ──

    // Mirrors InvalidationHygieneTests' CountingHost: RequestHostLayout() (not Invalidate(), which
    // has no HWND-free observable) is the guard's one observable side effect, so a host that counts
    // PerformLayout calls is what actually proves the same-value branch short-circuits.
    private sealed class CountingHost : Panel
    {
        public int Layouts;

        public override void PerformLayout()
        {
            Layouts++;
            base.PerformLayout();
        }
    }

    [Fact]
    public void Size_Setter_GuardedNoOpOnSameValue_AndTakesEffectOnChange()
    {
        var rb = new RadioButton { Text = "Continue" };
        var host = new CountingHost();
        host.Add(rb);
        var mdWidth = rb.MeasureOverride(new Size(400, 400)).Width;

        int baseline = host.Layouts;
        rb.Size = ControlSize.Md; // same as current value — guarded no-op
        Assert.Equal(ControlSize.Md, rb.Size);
        Assert.Equal(baseline, host.Layouts); // guard: no relayout requested
        Assert.Equal(mdWidth, rb.MeasureOverride(new Size(400, 400)).Width);

        rb.Size = ControlSize.Lg; // real change — must be visible on the next measure pass
        Assert.Equal(ControlSize.Lg, rb.Size);
        Assert.Equal(baseline + 1, host.Layouts); // changed value requests a relayout
        var lgWidth = rb.MeasureOverride(new Size(400, 400)).Width;
        Assert.NotEqual(mdWidth, lgWidth);
    }

    // ── Builder chain sets Size ──

    [Fact]
    public void Builder_Size_SetsControlSize()
    {
        var rb = Darkraise.Win32UI.Builder.View.RadioButton("Go").Size(ControlSize.Sm).Build();
        Assert.Equal(ControlSize.Sm, rb.Size);
    }
}
