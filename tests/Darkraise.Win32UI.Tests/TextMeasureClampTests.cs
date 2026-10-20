namespace Darkraise.Win32UI.Tests;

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
/// clamp now calls the same <see cref="DWriteTextMeasurer.ClampLayoutMaxWidth"/> helper this file
/// tests directly, so there is no longer a second, untested copy of the expression to verify only
/// by inspection.
///
/// Empirically verified (not assumed) before writing the fix: a finite negative maxWidth, NaN, and
/// -Infinity all throw; maxWidth of exactly 0 or a tiny positive value do NOT throw today but
/// produce a degenerate word-per-line wrap; +Infinity does NOT throw and measures as an
/// effectively unconstrained box (same result as the 10000f default) — so the clamp leaves
/// +Infinity untouched by design (see the floor's `< 1f` bound, not `!IsFinite`).
///
/// A second empirical finding from fix round 1's review: under the default <c>wordWrap: false</c>,
/// DirectWrite ignores <c>maxWidth</c> entirely for the measured extent (NoWrap mode always
/// returns the text's natural width), and even under <c>wordWrap: true</c> every value in [0, 1]
/// collapses onto the identical "emergency break" wrap DirectWrite performs once no glyph cluster
/// fits — DirectWrite's layout granularity is a glyph cluster, not a sub-pixel width, so 0 and 1
/// are indistinguishable to it for any realistic text. No DirectWrite-output comparison can
/// therefore pin the floor's exact magnitude or prove the clamp ran for those inputs — that
/// precision instead comes from testing <see cref="DWriteTextMeasurer.ClampLayoutMaxWidth"/>
/// directly, which every "matches the floor" assertion below now does in addition to its
/// DirectWrite round-trip.
/// </summary>
[Collection("ThemeManager")]
public class TextMeasureClampTests
{
    public TextMeasureClampTests() => ThemeManager.Initialize();

    private static string Font => ThemeManager.Current.FontFamily;

    // Text with several words, each individually far wider than a 1px layout box — used to make
    // wordWrap: true comparisons observable: at maxWidth: 1f every word forces its own emergency
    // break (many short lines), while an unconstrained width keeps it on one line. This is what
    // makes the +Infinity test below able to fail if +Infinity were ever wrongly clamped.
    private const string WideText = "Hello World foo bar";

    [Theory]
    [InlineData(-42f, 1f)]
    [InlineData(-1f, 1f)]
    [InlineData(0f, 1f)]
    [InlineData(0.5f, 1f)]
    [InlineData(0.999999f, 1f)]
    [InlineData(float.NaN, 1f)]
    [InlineData(float.NegativeInfinity, 1f)]
    [InlineData(1f, 1f)]
    [InlineData(2f, 2f)]
    [InlineData(10000f, 10000f)]
    [InlineData(float.PositiveInfinity, float.PositiveInfinity)]
    public void ClampLayoutMaxWidth_FloorsOnlyValuesBelowOnePixel(float input, float expected)
    {
        // Direct, DirectWrite-independent pin of the exact floor value. Unlike a DirectWrite
        // output comparison, this fails immediately if the floor changes to anything but 1f, or if
        // +Infinity/other already-valid values ever start getting clamped.
        Assert.Equal(expected, DWriteTextMeasurer.ClampLayoutMaxWidth(input));
    }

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
        // Pins the floor's exact magnitude directly against the production helper — this is what
        // actually fails if the floor value or its logic regresses; the DirectWrite round-trip
        // below only confirms MeasureText's real call site reaches the same result, which (per the
        // class doc) would also hold for any other non-negative floor since NoWrap ignores
        // maxWidth for the extent.
        Assert.Equal(1f, DWriteTextMeasurer.ClampLayoutMaxWidth(-42f));

        var floored = DWriteTextMeasurer.Instance.MeasureText("Hello", Font, 13f, 0, maxWidth: 1f);
        var negative = DWriteTextMeasurer.Instance.MeasureText("Hello", Font, 13f, 0, maxWidth: -42f);

        Assert.Equal(floored, negative);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.5f)]
    public void MeasureText_ZeroOrTinyPositiveWidth_ClampsToOnePixelFloor(float maxWidth)
    {
        // As above: the helper assertion is what actually fails if this input stops flooring to
        // 1f; the DirectWrite comparison after it is supplementary integration evidence, not proof
        // on its own (0f and 0.5f do not throw pre-fix and produce the same NoWrap extent
        // regardless of any clamp).
        Assert.Equal(1f, DWriteTextMeasurer.ClampLayoutMaxWidth(maxWidth));

        var floored = DWriteTextMeasurer.Instance.MeasureText("Hello", Font, 13f, 0, maxWidth: 1f);
        var actual = DWriteTextMeasurer.Instance.MeasureText("Hello", Font, 13f, 0, maxWidth);

        Assert.Equal(floored, actual);
    }

    [Fact]
    public void MeasureText_PositiveInfinity_NoLongerThrowsAndMatchesUnconstrainedDefault()
    {
        // +Infinity never throws (verified) and DirectWrite measures it exactly like a very large
        // finite box under NoWrap. This comparison alone is vacuous for proving "unclamped" (see
        // the wordWrap: true test below for that) — it only proves +Infinity is safe to pass
        // through, which is still worth pinning on its own.
        var unconstrained = DWriteTextMeasurer.Instance.MeasureText("Hello", Font, 13f, 0, maxWidth: 10000f);
        var infinite = DWriteTextMeasurer.Instance.MeasureText("Hello", Font, 13f, 0, maxWidth: float.PositiveInfinity);

        Assert.Equal(unconstrained, infinite);
    }

    [Fact]
    public void MeasureText_PositiveInfinity_WithWordWrap_StaysUnclampedNotDegenerate()
    {
        // Non-vacuous version of the test above: with wordWrap: true and WideText (each word wider
        // than a 1px box), a wrongly-clamped +Infinity would force the same multi-line emergency
        // wrap as any other floored input, while genuinely-unclamped +Infinity stays single-line
        // like the 10000f baseline. This is what would actually fail if the clamp condition were
        // ever widened to `!float.IsFinite(maxWidth) || maxWidth < 1f`.
        var unconstrained = DWriteTextMeasurer.Instance.MeasureText(WideText, Font, 13f, 0, maxWidth: 10000f, wordWrap: true);
        var infinite = DWriteTextMeasurer.Instance.MeasureText(
            WideText,
            Font,
            13f,
            0,
            maxWidth: float.PositiveInfinity,
            wordWrap: true
        );
        var wronglyFloored = DWriteTextMeasurer.Instance.MeasureText(WideText, Font, 13f, 0, maxWidth: 1f, wordWrap: true);

        Assert.Equal(unconstrained, infinite);
        Assert.NotEqual(wronglyFloored, infinite);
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

    [Theory]
    [InlineData(-42f)]
    [InlineData(float.NaN)]
    public void HitTestPoint_RejectedByDirectWrite_NoLongerThrows(float maxWidth)
    {
        // ThemeRenderer.HitTestPoint is public and forwards its own maxWidth straight to this
        // overload, so it is reachable with a negative/NaN value from any framework consumer even
        // though today's two internal call sites (TextBox, Textarea) both use the default.
        int index = DWriteTextMeasurer.Instance.HitTestPoint("Hello", Font, 13f, 0, pointX: 5f, pointY: 0f, maxWidth: maxWidth);

        Assert.InRange(index, 0, "Hello".Length);
    }

    // HitTestPoint reads DirectWrite's hit-test metrics and its trailing-hit flag; a misread struct or flag moves
    // the caret, which InRange alone cannot see.
    [Fact]
    public void HitTestPoint_OnTheTrailingHalfOfTheFirstGlyph_IsAfterIt()
    {
        var (glyphWidth, _) = DWriteTextMeasurer.Instance.MeasureText("H", "Segoe UI", 13f, 0);

        int index = DWriteTextMeasurer.Instance.HitTestPoint("Hello", "Segoe UI", 13f, 0, pointX: glyphWidth * 0.75f, pointY: 0f);

        Assert.Equal(1, index);
    }

    [Fact]
    public void HitTestPoint_PastTheText_IsTheTextLength()
    {
        int index = DWriteTextMeasurer.Instance.HitTestPoint("Hello", "Segoe UI", 13f, 0, pointX: 1000f, pointY: 0f);

        Assert.Equal(5, index);
    }
}
