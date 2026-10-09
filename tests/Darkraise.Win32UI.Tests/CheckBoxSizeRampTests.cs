namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// T-2.1: the CheckBox size ramp — Sm/Md/Lg per-size indicator/gap/font resolution via
/// <c>SizeMetrics()</c>, modelled on <c>ButtonSizeRampTests</c>. <c>Md</c> must reproduce the
/// pre-ramp CheckBox exactly (18px indicator, <c>SpacingSm</c> gap, <c>FontSizeMd</c> label); a
/// manual <see cref="CheckBox.IndicatorSize"/>/<see cref="CheckBox.IndicatorGap"/> override still
/// beats the ramp at every <see cref="ControlSize"/>.
/// </summary>
[Collection("ThemeManager")]
public class CheckBoxSizeRampTests
{
    public CheckBoxSizeRampTests() => ThemeManager.Initialize();

    private static void Arrange(CheckBox cb)
    {
        cb.IsVisualNode = true;
        var size = cb.Measure(new Size(2000, 2000));
        cb.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
    }

    // ── Md reproduces today's rendering byte-for-byte ──

    [Fact]
    public void Default_Size_IsMd() => Assert.Equal(ControlSize.Md, new CheckBox().Size);

    [Fact]
    public void Md_IndicatorSize_Is18_ByteForByte() => Assert.Equal(18, new CheckBox().IndicatorSize);

    [Fact]
    public void Md_IndicatorGap_Is8_ByteForByte()
    {
        Assert.Equal(ThemeManager.Current.SpacingSm, new CheckBox().IndicatorGap);
        Assert.Equal(8, new CheckBox().IndicatorGap);
    }

    // ── Per-size ramp: indicator 14/18/22 ──

    [Theory]
    [InlineData(ControlSize.Sm, 14)]
    [InlineData(ControlSize.Md, 18)]
    [InlineData(ControlSize.Lg, 22)]
    public void PerSize_IndicatorSize_MatchesRamp(ControlSize size, int expected) =>
        Assert.Equal(expected, new CheckBox { Size = size }.IndicatorSize);

    [Fact]
    public void PerSize_IndicatorSize_StrictlyIncreases()
    {
        var sm = new CheckBox { Size = ControlSize.Sm }.IndicatorSize;
        var md = new CheckBox { Size = ControlSize.Md }.IndicatorSize;
        var lg = new CheckBox { Size = ControlSize.Lg }.IndicatorSize;
        Assert.True(sm < md, $"{sm} !< {md}");
        Assert.True(md < lg, $"{md} !< {lg}");
    }

    [Fact]
    public void PerSize_IndicatorGap_StrictlyIncreases()
    {
        var sm = new CheckBox { Size = ControlSize.Sm }.IndicatorGap;
        var md = new CheckBox { Size = ControlSize.Md }.IndicatorGap;
        var lg = new CheckBox { Size = ControlSize.Lg }.IndicatorGap;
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

        var cb = new CheckBox { Text = "Label", Size = size };
        Arrange(cb);
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cb, ctx, cb.Width, cb.Height);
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

        var cb = new CheckBox { Text = "Remember me", Size = size };
        var measuredWidth = cb.MeasureOverride(new Size(400, 400)).Width;
        var expectedTextWidth = (int)ThemeRenderer.Instance.MeasureText("Remember me", expectedFontSize).Width;
        Assert.Equal(cb.IndicatorSize + cb.IndicatorGap + expectedTextWidth, measuredWidth);

        Arrange(cb);
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cb, ctx, cb.Width, cb.Height);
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
        var cb = new CheckBox { Size = size, IndicatorSize = 30 };
        Assert.Equal(30, cb.IndicatorSize);
    }

    [Theory]
    [InlineData(ControlSize.Sm)]
    [InlineData(ControlSize.Md)]
    [InlineData(ControlSize.Lg)]
    public void ManualIndicatorGap_WinsOverRamp(ControlSize size)
    {
        var cb = new CheckBox { Size = size, IndicatorGap = 20 };
        Assert.Equal(20, cb.IndicatorGap);
    }

    // ── Setter guard + change effect ──

    [Fact]
    public void Size_Setter_GuardedNoOpOnSameValue_AndTakesEffectOnChange()
    {
        var cb = new CheckBox { Text = "Continue" };
        var mdWidth = cb.MeasureOverride(new Size(400, 400)).Width;

        cb.Size = ControlSize.Md; // same as current value — guarded no-op
        Assert.Equal(ControlSize.Md, cb.Size);
        Assert.Equal(mdWidth, cb.MeasureOverride(new Size(400, 400)).Width);

        cb.Size = ControlSize.Lg; // real change — must be visible on the next measure pass
        Assert.Equal(ControlSize.Lg, cb.Size);
        var lgWidth = cb.MeasureOverride(new Size(400, 400)).Width;
        Assert.NotEqual(mdWidth, lgWidth);
    }

    // ── Builder chain sets Size ──

    [Fact]
    public void Builder_Size_SetsControlSize()
    {
        var cb = Darkraise.Win32UI.Builder.View.CheckBox("Go").Size(ControlSize.Sm).Build();
        Assert.Equal(ControlSize.Sm, cb.Size);
    }
}
