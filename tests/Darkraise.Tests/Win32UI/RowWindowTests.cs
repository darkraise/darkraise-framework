namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls.Scrolling;

public class RowWindowTests
{
    [Theory]
    // offset 0, viewport shorter than one full extra row: only the whole rows that fit are windowed.
    [InlineData(0, 90, 20, 50, 0, 4)]
    // offset 0, viewport exactly a whole number of rows: the boundary row (touches but does not
    // overlap the bottom edge) is still included — a floor-division quirk every original call site
    // already had; RowWindow preserves it rather than "fixing" it (zero-behaviour-change refactor).
    [InlineData(0, 100, 20, 50, 0, 5)]
    // partial row: a 90px viewport fully fits 4 rows (80px) plus 10px of row 4 — row 4 is only
    // partially visible and must still be included so painting/clipping doesn't leave a gap.
    [InlineData(0, 100, 30, 50, 0, 3)]
    // scrolled mid-row: offset 10 into row 0 (rowH 20) still floors to row 0.
    [InlineData(10, 100, 20, 50, 0, 5)]
    // scrolled well down: first = 200/20 = 10; last = (200+60)/20 = 13.
    [InlineData(200, 60, 20, 50, 10, 13)]
    // viewport taller than content (3 rows only): the helper does NOT clamp Last to count-1 — that is
    // the caller's job (its own Math.Min(count, ...) or loop bound), so Last legitimately exceeds it.
    [InlineData(0, 500, 20, 3, 0, 25)]
    // count 0: empty window regardless of offset — First > Last so an inclusive loop skips it.
    [InlineData(0, 100, 20, 0, 0, -1)]
    [InlineData(50, 100, 20, 0, 0, -1)]
    // non-positive rowH guarded defensively (never hit by a real call site — every ItemHeight is
    // Math.Max(1, ...) — but a pure helper should not divide by zero).
    [InlineData(0, 100, 0, 10, 0, -1)]
    public void Compute_ReturnsExpectedInclusiveRange(
        int offset,
        int viewportH,
        int rowH,
        int count,
        int expectedFirst,
        int expectedLast
    )
    {
        var (first, last) = RowWindow.Compute(offset, viewportH, rowH, count);

        Assert.Equal(expectedFirst, first);
        Assert.Equal(expectedLast, last);
    }

    // ── Call-site adaptation proofs: the "+1 overscan" ComboBox/MultiSelect/CascadeLevelRows family
    // used before this refactor (first = Max(0, offset/rowH); last = Min(count, first + maxVisible +
    // 1); loop i < last) is reproduced exactly by RowWindow's inclusive Last plus a "+1, then
    // Math.Min(count, ...)" adjustment at the call site — proving the adoption is behaviour-preserving.

    [Theory]
    [InlineData(0, 8, 32, 100)] // scrolling regime: count (100) > maxVisible (8)
    [InlineData(256, 8, 32, 100)] // scrolled partway down, still scrolling regime
    [InlineData(0, 8, 32, 5)] // non-scrolling regime: count (5) <= maxVisible (8), everything fits
    public void CallSiteAdaptation_MatchesOriginalOverscanFormula(int offset, int maxVisibleRows, int itemHeight, int count)
    {
        int visibleHeight = Math.Min(count, maxVisibleRows) * itemHeight;

        var (first, last) = RowWindow.Compute(offset, visibleHeight, itemHeight, count);
        int adaptedLast = Math.Min(count, last + 1);

        int originalFirst = Math.Max(0, offset / itemHeight);
        int originalLast = Math.Min(count, originalFirst + maxVisibleRows + 1);

        Assert.Equal(originalFirst, first);
        Assert.Equal(originalLast, adaptedLast);
    }
}
