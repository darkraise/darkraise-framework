namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Reproduces the user's crash headlessly: <see cref="DWriteTextMeasurer.MeasureText"/> and its
/// Direct2DDrawingContext twin pass <c>maxWidth</c> straight into DirectWrite's
/// <c>CreateTextLayout</c>. A control squeezed below its minimum size (TextBox shrinking its
/// DockPane below the sum of its padding and affix widths) can compute a negative content width,
/// which DirectWrite rejects with E_INVALIDARG — surfacing as
/// <c>System.ArgumentException: Value does not fall within the expected range.</c>
///
/// <see cref="RecordingDrawingContext.MeasureText"/> never calls DirectWrite, so it cannot
/// reproduce this; these tests go straight at the process-singleton <see cref="DWriteTextMeasurer"/>
/// (no GPU/render-target needed, already exercised headless by Field auto-measure and
/// <see cref="MenuMeasurerReuseTests"/>). The <see cref="Direct2DDrawingContext"/> copy of the
/// clamp is the identical expression at the identical boundary — verified by inspection, not a
/// live render target, per the task's stated approach.
///
/// Empirically verified (not assumed) before writing the fix: a finite negative maxWidth, NaN, and
/// -Infinity all throw; maxWidth of exactly 0 or a tiny positive value do NOT throw today but
/// produce a degenerate word-per-line wrap; +Infinity does NOT throw and measures as an
/// effectively unconstrained box (same result as the 10000f default) — so the clamp leaves
/// +Infinity untouched by design (see the floor's `< 1f` bound, not `!IsFinite`).
/// </summary>
[Collection("ThemeManager")]
public class TextMeasureClampTests
{
    public TextMeasureClampTests() => ThemeManager.Initialize();

    private static string Font => ThemeManager.Current.FontFamily;

    [Theory]
    [InlineData(-42f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.NegativeInfinity)]
    public void MeasureText_RejectedByDirectWrite_NoLongerThrows(float maxWidth)
    {
        // RED before the clamp: DWriteTextMeasurer.Instance.MeasureText("Hello", Font, 13f, 0, maxWidth)
        // threw System.ArgumentException for every value in this theory. GREEN after: the boundary
        // clamp floors these to 1px before they ever reach CreateTextLayout.
        var (width, height) = DWriteTextMeasurer.Instance.MeasureText("Hello", Font, 13f, 0, maxWidth);

        Assert.True(float.IsFinite(width), $"width was {width} for maxWidth={maxWidth}");
        Assert.True(float.IsFinite(height), $"height was {height} for maxWidth={maxWidth}");
        Assert.True(width >= 0f);
        Assert.True(height > 0f);
    }

    [Fact]
    public void MeasureText_NegativeWidth_MatchesFlooredResult()
    {
        // The clamp collapses every degenerate input onto the same 1px floor, so a negative call
        // must reproduce exactly what an explicit maxWidth: 1f call would (not just "some" finite
        // value) — pins the floor's magnitude, not merely its sign.
        var floored = DWriteTextMeasurer.Instance.MeasureText("Hello", Font, 13f, 0, maxWidth: 1f);
        var negative = DWriteTextMeasurer.Instance.MeasureText("Hello", Font, 13f, 0, maxWidth: -42f);

        Assert.Equal(floored, negative);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.5f)]
    public void MeasureText_ZeroOrTinyPositiveWidth_ClampsToOnePixelFloor(float maxWidth)
    {
        // Zero and a small positive width do not throw today (verified), but a floor is still
        // applied so both collapse onto the same degenerate-but-valid 1px measurement as an
        // explicit 1f call, rather than each producing its own distinct (and, for wordWrap text,
        // increasingly degenerate) word-per-line layout.
        var floored = DWriteTextMeasurer.Instance.MeasureText("Hello", Font, 13f, 0, maxWidth: 1f);
        var actual = DWriteTextMeasurer.Instance.MeasureText("Hello", Font, 13f, 0, maxWidth);

        Assert.Equal(floored, actual);
    }

    [Fact]
    public void MeasureText_PositiveInfinity_IsLeftUnclampedAndMatchesUnconstrainedDefault()
    {
        // +Infinity never throws (verified) and DirectWrite measures it exactly like a very large
        // finite box, so the clamp intentionally leaves it alone — flooring it to 1px would turn a
        // perfectly well-behaved "unconstrained" measurement into the most degenerate one possible.
        var unconstrained = DWriteTextMeasurer.Instance.MeasureText("Hello", Font, 13f, 0, maxWidth: 10000f);
        var infinite = DWriteTextMeasurer.Instance.MeasureText("Hello", Font, 13f, 0, maxWidth: float.PositiveInfinity);

        Assert.Equal(unconstrained, infinite);
    }

    [Fact]
    public void MeasureText_DefaultMaxWidth_IsUnaffectedByTheClamp()
    {
        var (width, height) = DWriteTextMeasurer.Instance.MeasureText("Hello", Font, 13f, 0);

        Assert.True(width > 0f);
        Assert.True(height > 0f);
    }

    [Fact]
    public void MeasureText_EmptyText_WithNegativeWidth_NoLongerThrows()
    {
        // The empty-text path recurses into MeasureText("M", ...) with the caller's maxWidth
        // unchanged — confirms the clamp runs before that recursive call, not only on the
        // non-empty-text path.
        var (width, height) = DWriteTextMeasurer.Instance.MeasureText(string.Empty, Font, 13f, 0, maxWidth: -42f);

        Assert.Equal(0f, width);
        Assert.True(float.IsFinite(height));
        Assert.True(height > 0f);
    }
}
