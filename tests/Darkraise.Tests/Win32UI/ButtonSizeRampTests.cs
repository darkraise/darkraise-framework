namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Phase 7.2 (A-7): the Button size ramp — Sm/Md/Lg per-size height/padding/label-step resolution,
/// the 64px min text-button width clamp, and the paint-vs-measure font-size agreement. Covers
/// acceptance tests (a)-(h) from docs/superpowers/specs/2026-07-13-button-size-ramp-design.md
/// §Tests; (d) is the pre-existing BasicControlsTests Button_* pins, left untouched and verified by
/// the full run.
/// </summary>
[Collection("ThemeManager")]
public class ButtonSizeRampTests
{
    public ButtonSizeRampTests() => ThemeManager.Initialize();

    private static void Arrange(Button button)
    {
        button.IsVisualNode = true;
        var size = button.Measure(new Size(2000, 2000));
        button.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
    }

    // ── (a) per-size measure: height 24/32/40, width shifts with per-size padding + font step ──

    [Theory]
    [InlineData(ButtonSize.Sm, 24)]
    [InlineData(ButtonSize.Md, 32)]
    [InlineData(ButtonSize.Lg, 40)]
    public void PerSize_Measure_HeightMatchesSizeToken(ButtonSize size, int expectedHeight)
    {
        var btn = new Button { Text = "Continue", Size = size };
        var measured = btn.MeasureOverride(new Size(400, 400));
        Assert.Equal(expectedHeight, measured.Height);
    }

    [Fact]
    public void PerSize_Measure_WidthShiftsWithPaddingAndFontStep()
    {
        var tokens = ThemeManager.Current;

        int ExpectedWidth(int padX, float fontSize) =>
            Math.Max(
                (int)ThemeRenderer.Instance.MeasureText("Continue", fontSize, tokens.FontWeightBold).Width + padX * 2,
                tokens.Cell * 2
            );

        var smW = new Button { Text = "Continue", Size = ButtonSize.Sm }
            .MeasureOverride(new Size(400, 400))
            .Width;
        var mdW = new Button { Text = "Continue", Size = ButtonSize.Md }
            .MeasureOverride(new Size(400, 400))
            .Width;
        var lgW = new Button { Text = "Continue", Size = ButtonSize.Lg }
            .MeasureOverride(new Size(400, 400))
            .Width;

        Assert.Equal(ExpectedWidth(tokens.ButtonPaddingXSm, tokens.FontSizeSmall), smW);
        Assert.Equal(ExpectedWidth(tokens.ButtonPaddingX, tokens.FontSizeBody), mdW);
        Assert.Equal(ExpectedWidth(tokens.ButtonPaddingXLg, tokens.FontSizeEmphasis), lgW);

        // Widening padding (8 -> 12 -> 16) and label step (12 -> 13 -> 14) together must
        // strictly widen the button at each step up the ramp.
        Assert.True(smW < mdW, $"{smW} !< {mdW}");
        Assert.True(mdW < lgW, $"{mdW} !< {lgW}");
    }

    // ── (b) min text width: 64px clamp at every size; icon-only is exempt (square) ──

    [Theory]
    [InlineData(ButtonSize.Sm)]
    [InlineData(ButtonSize.Md)]
    [InlineData(ButtonSize.Lg)]
    public void MinTextWidth_ShortLabel_ClampsToTwiceCell(ButtonSize size)
    {
        var btn = new Button { Text = "Go", Size = size };
        var measured = btn.MeasureOverride(new Size(400, 400));
        Assert.True(measured.Width >= ThemeManager.Current.Cell * 2, $"{measured.Width} !>= {ThemeManager.Current.Cell * 2}");
    }

    [Fact]
    public void MinTextWidth_IconPlusShortText_AtSm_HitsFloor()
    {
        // Icon + text is still a TEXT button (Text non-empty) — the clamp applies. At Sm, a short
        // label plus the 16px icon, 8px gap, and 8px padding still measures under 2 x Cell.
        var tokens = ThemeManager.Current;
        int rawContentW =
            (int)ThemeRenderer.Instance.MeasureText("Go", tokens.FontSizeSmall, tokens.FontWeightBold).Width
            + 16 // IconSize
            + tokens.SpacingSm
            + tokens.ButtonPaddingXSm * 2;
        Assert.True(rawContentW < tokens.Cell * 2, $"precondition: raw content {rawContentW} !< {tokens.Cell * 2}");

        var btn = new Button
        {
            Text = "Go",
            Icon = IconKind.Plus,
            Size = ButtonSize.Sm,
        };
        Assert.Equal(tokens.Cell * 2, btn.MeasureOverride(new Size(400, 400)).Width);
    }

    [Theory]
    [InlineData(ButtonSize.Sm, 24)]
    [InlineData(ButtonSize.Md, 32)]
    [InlineData(ButtonSize.Lg, 40)]
    public void MinTextWidth_IconOnly_IsExempt_StaysSquare(ButtonSize size, int expectedHeight)
    {
        var btn = new Button { Icon = IconKind.Plus, Size = size };
        var measured = btn.MeasureOverride(new Size(400, 400));
        Assert.Equal(expectedHeight, measured.Height);
        Assert.Equal(measured.Height, measured.Width); // square, not clamped to 2xCell
    }

    // ── (c) paint: the label text op records the per-size font size, same value measurement used ──

    [Theory]
    [InlineData(ButtonSize.Sm)]
    [InlineData(ButtonSize.Md)]
    [InlineData(ButtonSize.Lg)]
    public void Paint_TextOp_RecordsPerSizeFontSize_MatchingMeasurement(ButtonSize size)
    {
        var btn = new Button { Text = "Save", Size = size };
        Arrange(btn);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(btn, ctx, btn.Width, btn.Height);

        var expectedFontSize = size switch
        {
            ButtonSize.Sm => ThemeManager.Current.FontSizeSmall,
            ButtonSize.Lg => ThemeManager.Current.FontSizeEmphasis,
            _ => ThemeManager.Current.FontSizeBody,
        };

        var textOp = Assert.Single(ctx.Texts);
        Assert.Equal(expectedFontSize, textOp.FontSize);
    }

    // The RecordingDrawingContext measures text as length * fontSize * 0.6 — the DrawText op's
    // recorded width (cached measurement + 1) is therefore the observable that catches a STALE
    // cache: DrawText's fontSize parameter is always read live from SizeMetrics(), so only the
    // width betrays a measurement taken at an outdated font size.
    private static float ExpectedRecordedTextWidth(RecordingDrawingContext ctx, string text, float fontSize) =>
        ctx.MeasureText(text, ThemeManager.Current.FontFamily, fontSize, 1).Width + 1;

    [Fact]
    public void Paint_SizeChangeAfterFirstPaint_InvalidatesCachedTextMeasurement()
    {
        // Regression guard: the text-measurement cache must be keyed on the resolved font size,
        // not just Text — otherwise a stale Md-sized measurement survives into the Lg paint and
        // the measure/paint font sizes disagree (the DWrite agreement rule).
        var btn = new Button { Text = "Save", Size = ButtonSize.Md };
        Arrange(btn);
        var ctxMd = new RecordingDrawingContext();
        VisualTreeRenderer.Render(btn, ctxMd, btn.Width, btn.Height);
        var mdOp = Assert.Single(ctxMd.Texts);

        btn.Size = ButtonSize.Lg;
        Arrange(btn);
        var ctxLg = new RecordingDrawingContext();
        VisualTreeRenderer.Render(btn, ctxLg, btn.Width, btn.Height);
        var lgOp = Assert.Single(ctxLg.Texts);

        Assert.Equal(ThemeManager.Current.FontSizeBody, mdOp.FontSize);
        Assert.Equal(ThemeManager.Current.FontSizeEmphasis, lgOp.FontSize);
        Assert.Equal(ExpectedRecordedTextWidth(ctxLg, "Save", ThemeManager.Current.FontSizeEmphasis), lgOp.W);
    }

    [Fact]
    public void Paint_DensityChangeAfterFirstPaint_InvalidatesCachedTextMeasurement()
    {
        // Same stale-cache bug, second vector: a live density change rewrites the FontSize* tokens
        // without touching Text or Size, so a Text-keyed (or setter-cleared) cache paints the old
        // density's measurement at the new density's font size. Keying on (Text, fontSize) closes
        // this structurally.
        var btn = new Button { Text = "Save" };
        Arrange(btn);
        var ctxBefore = new RecordingDrawingContext();
        VisualTreeRenderer.Render(btn, ctxBefore, btn.Width, btn.Height);
        var beforeOp = Assert.Single(ctxBefore.Texts);
        Assert.Equal(ThemeManager.Current.FontSizeBody, beforeOp.FontSize);

        try
        {
            ThemeManager.SetDensity(Density.Spacious); // Body 13 -> 14 at the Spacious font scale
            Arrange(btn);
            var ctxAfter = new RecordingDrawingContext();
            VisualTreeRenderer.Render(btn, ctxAfter, btn.Width, btn.Height);
            var afterOp = Assert.Single(ctxAfter.Texts);

            Assert.Equal(ThemeManager.Current.FontSizeBody, afterOp.FontSize);
            Assert.NotEqual(beforeOp.FontSize, afterOp.FontSize);
            Assert.Equal(ExpectedRecordedTextWidth(ctxAfter, "Save", ThemeManager.Current.FontSizeBody), afterOp.W);
        }
        finally
        {
            ThemeManager.SetDensity(Density.Comfortable);
        }
    }

    // ── (d) default regression: covered by the pre-existing BasicControlsTests Button_* pins ──

    [Fact]
    public void Default_Size_IsMd()
    {
        var btn = new Button { Text = "OK" };
        Assert.Equal(ButtonSize.Md, btn.Size);
    }

    // ── (e) explicit Width/Height still win over the size ramp and the min-width clamp ──

    [Fact]
    public void ExplicitWidthAndHeight_WinOverSizeRamp()
    {
        var btn = new Button
        {
            Text = "Go",
            Size = ButtonSize.Lg,
            Width = 50,
            Height = 50,
        };
        Assert.Equal(new Size(50, 50), btn.MeasureOverride(new Size(400, 400)));
    }

    [Fact]
    public void ExplicitWidthOnly_WinsOverMinWidthClamp()
    {
        var btn = new Button
        {
            Text = "Go",
            Size = ButtonSize.Md,
            Width = 50,
        };
        var measured = btn.MeasureOverride(new Size(400, 400));
        Assert.Equal(50, measured.Width); // explicit width beats the 64px clamp
        Assert.Equal(ThemeManager.Current.Cell, measured.Height); // height still resolves from the size token
    }

    // ── (f) builder chain sets Size ──

    [Fact]
    public void Builder_Size_SetsControlSize()
    {
        var btn = View.Button("Go").Size(ButtonSize.Sm).Build();
        Assert.Equal(ButtonSize.Sm, btn.Size);
    }

    // ── (g) ButtonPaddingXLg == SpacingLg pinned in DensityTests (see DensityTests.cs) ──

    // ── (h) setter guarded (no-op same value) + requests layout on an actual change ──

    [Fact]
    public void Size_Setter_GuardedNoOpOnSameValue_AndTakesEffectOnChange()
    {
        var btn = new Button { Text = "Continue" };
        var mdWidth = btn.MeasureOverride(new Size(400, 400)).Width;

        btn.Size = ButtonSize.Md; // same as current value — guarded no-op
        Assert.Equal(ButtonSize.Md, btn.Size);
        Assert.Equal(mdWidth, btn.MeasureOverride(new Size(400, 400)).Width);

        btn.Size = ButtonSize.Lg; // real change — must be visible on the next measure pass
        Assert.Equal(ButtonSize.Lg, btn.Size);
        var lgWidth = btn.MeasureOverride(new Size(400, 400)).Width;
        Assert.NotEqual(mdWidth, lgWidth);
    }
}
