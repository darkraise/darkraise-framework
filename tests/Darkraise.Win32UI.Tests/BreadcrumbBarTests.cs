using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class BreadcrumbBarTests
{
    public BreadcrumbBarTests() => ThemeManager.Initialize();

    private static BreadcrumbBar FiveSegments()
    {
        var bar = new BreadcrumbBar();
        bar.SetSegments(
            new (string, string)[]
            {
                ("This PC", ""),
                ("C:", @"C:\"),
                ("Users", @"C:\Users"),
                ("me", @"C:\Users\me"),
                ("Docs", @"C:\Users\me\Docs"),
            }
        );
        return bar;
    }

    [Fact]
    public void WideWidth_ShowsEverySegment()
    {
        var bar = FiveSegments();
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, bar.VisibleItemsForTest(4000f));
    }

    [Fact]
    public void NarrowWidth_CollapsesTheMiddle()
    {
        var bar = FiveSegments();
        // Three quarters of what the five chips + chevrons need: room for "root › … › tail", not for
        // all five, so the middle collapses. Derived rather than a literal because the reserved tail
        // (EditAffordanceWidth) and the theme's font both move that boundary. A bar too narrow for
        // even "root › … › last" is a different case, pinned by
        // DeepPathInANarrowBar_KeepsTheReservedTailChipFree_AndOpensTheEditor.
        float width = LaidOutWidth(bar.ItemGeometryForTest(10_000f)) * 0.75f + BreadcrumbBar.EditAffordanceWidth;
        var items = bar.VisibleItemsForTest(width);
        Assert.Equal(0, items[0]); // root is always kept and first
        Assert.Contains(-1, items); // a collapsed-middle ellipsis chip is present
        Assert.True(items.Count < 5, $"expected fewer than 5 items, got {items.Count}");
    }

    [Fact]
    public void SegmentClicked_FiresWithSegmentPath()
    {
        var bar = FiveSegments();
        bar.Width = 4000; // wide enough that every segment is its own hit target
        bar.Height = 28;
        string? clicked = null;
        bar.SegmentClicked += p => clicked = p;

        var root = bar.ItemGeometryForTest(bar.Width).First(i => i.SegIndex == 0);
        int midX = (int)(root.X + root.Width / 2f);
        bar.OnMouseDown(MouseButton.Left, midX, 14);

        Assert.Equal("", clicked); // the root ("This PC") path
    }

    [Fact]
    public void ComputeBoxStyle_PaintsSurfaceFieldWithNoBorder()
    {
        var bar = new BreadcrumbBar();
        var t = ThemeManager.Current;

        Assert.Equal(t.Surface1, bar.CurrentBoxStyle.Background);
        Assert.Equal(t.RadiusMd, bar.CurrentBoxStyle.Radius.TopLeft);
        // Zero border width keeps ComputeContentArea's inset at 0, so the local-space
        // origin ComputeItems/OnPaintContent/HitItem all share is never disturbed.
        Assert.Equal(0f, bar.CurrentBoxStyle.EffectiveBorderThickness.Left);
    }

    [Fact]
    public void AllowsChromeOverrides_IsFalse_BorderColorOverrideIsIgnored()
    {
        // A consumer setting the universal BorderColor knob must not synthesise a real border —
        // that would inset ComputeContentArea and desync paint from hit (see ComputeBoxStyle).
        var bar = new BreadcrumbBar { BorderColor = ThemeManager.Current.Destructive.Base };
        Assert.Null(bar.CurrentBoxStyle.BorderColor);
        Assert.Equal(0f, bar.CurrentBoxStyle.EffectiveBorderThickness.Left);
    }

    [Fact]
    public void OnMouseDown_HitsChipAtBoundariesNotBeyond()
    {
        var segments = new (string Label, string Path)[]
        {
            ("This PC", ""),
            ("C:", @"C:\"),
            ("Users", @"C:\Users"),
            ("me", @"C:\Users\me"),
            ("Docs", @"C:\Users\me\Docs"),
        };
        var bar = new BreadcrumbBar();
        bar.SetSegments(segments);
        bar.Width = 4000; // every segment its own chip, none collapsed
        bar.Height = 28;

        var chips = bar.ItemGeometryForTest(bar.Width).Where(i => i.SegIndex >= 0).ToList();
        Assert.NotEmpty(chips); // sanity: geometry actually has hit targets

        string? clicked = null;
        bar.SegmentClicked += p => clicked = p;

        for (int k = 0; k < chips.Count; k++)
        {
            var item = chips[k];
            float end = item.X + item.Width;
            // it.X/it.Width are measured-text floats, so the true right edge is rarely an
            // integer; truncating (int)end can round DOWN into the chip's interior. Ceiling
            // gives the actual first pixel that fails HitItem's "x < it.X + it.Width" test.
            int firstInside = (int)MathF.Ceiling(item.X);
            int lastInside = (int)MathF.Ceiling(end) - 1;
            int firstOutside = (int)MathF.Ceiling(end);

            // Left boundary: the chip's first pixel fires its own path.
            clicked = null;
            bar.OnMouseDown(MouseButton.Left, firstInside, 14);
            Assert.Equal(segments[item.SegIndex].Path, clicked);

            // Right boundary: the chip's last pixel still fires its own path.
            clicked = null;
            bar.OnMouseDown(MouseButton.Left, lastInside, 14);
            Assert.Equal(segments[item.SegIndex].Path, clicked);

            // One pixel past the chip's right edge must not fire this chip anymore
            // (it lands in the separator gap or, with no gap, the next chip).
            clicked = null;
            bar.OnMouseDown(MouseButton.Left, firstOutside, 14);
            Assert.NotEqual(segments[item.SegIndex].Path, clicked);

            // The middle of the separator gap after this chip hits nothing at all.
            if (k < chips.Count - 1)
            {
                float gapMid = (end + chips[k + 1].X) / 2f;
                clicked = null;
                bar.OnMouseDown(MouseButton.Left, (int)gapMid, 14);
                Assert.Null(clicked);
            }
        }

        // Past the last chip's right edge — the T-6.22 reserved-tail hazard — fires nothing.
        var last = chips[^1];
        clicked = null;
        bar.OnMouseDown(MouseButton.Left, (int)MathF.Ceiling(last.X + last.Width) + 5, 14);
        Assert.Null(clicked);
    }

    // ── Reserved tail + click-to-edit ──

    private static BreadcrumbBar DeepSegments()
    {
        var bar = new BreadcrumbBar();
        bar.SetSegments(
            new (string, string)[]
            {
                ("This PC", ""),
                ("C:", @"C:\"),
                ("Users", @"C:\Users"),
                ("me", @"C:\Users\me"),
                ("Pictures", @"C:\Users\me\Pictures"),
                ("Screenshots 2026", @"C:\Users\me\Pictures\Screenshots 2026"),
            }
        );
        return bar;
    }

    /// <summary>The x where the last laid-out item ends — the whole width the chips occupy.</summary>
    private static float LaidOutWidth(IReadOnlyList<(int SegIndex, float X, float Width)> items) =>
        items.Count == 0 ? 0f : items[^1].X + items[^1].Width;

    [Fact]
    public void ReservedTail_ShrinksTheCollapseBudget_ByExactlyTheAffordanceWidth()
    {
        var bar = FiveSegments();

        // The exact width the five chips + four chevrons need, measured where nothing collapses.
        var full = bar.ItemGeometryForTest(10_000f);
        Assert.Equal(5, full.Count); // precondition: 10000px collapses nothing
        float fullWidth = LaidOutWidth(full);

        // One pixel short of "everything fits PLUS the reserved tail". Without the reserve this bar is
        // fullWidth + 27 wide and every chip fits comfortably; with it the budget is fullWidth - 1.
        float tight = fullWidth + BreadcrumbBar.EditAffordanceWidth - 1f;
        Assert.Contains(-1, bar.VisibleItemsForTest(tight));

        // Two pixels wider — budget fullWidth + 1 — and the middle comes back. The pair pins the
        // boundary at exactly EditAffordanceWidth: a reserve of 0 fails the first, a larger one the second.
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, bar.VisibleItemsForTest(tight + 2f));
    }

    [Fact]
    public void DeepPathInANarrowBar_KeepsTheReservedTailChipFree_AndOpensTheEditor()
    {
        var bar = DeepSegments();
        bar.Width = 160;
        bar.Height = 28;
        float available = bar.Width - BreadcrumbBar.EditAffordanceWidth;

        // Precondition: this width forces BreadcrumbCollapse.Collapse's overflow branch, whose "root › … ›
        // current" layout is WIDER than `available` by construction — the branch that lays the last
        // chip straight through the reserved tail. Proven from the uncollapsed geometry: even the
        // root chip + two chevrons + the current-folder chip (ellipsis width omitted, so this is a
        // lower bound on `minimal`) already exceeds the budget.
        var full = bar.ItemGeometryForTest(10_000f);
        Assert.Equal(6, full.Count);
        float sep = full[1].X - (full[0].X + full[0].Width);
        float minimalLowerBound = full[0].Width + sep + sep + full[^1].Width;
        Assert.True(
            minimalLowerBound > available,
            $"precondition: root + chevrons + current ({minimalLowerBound}) must not fit the reserved budget ({available})"
        );

        // No item may extend into the reserved tail, however the collapse decided to lay them out.
        foreach (var it in bar.ItemGeometryForTest(bar.Width))
            Assert.True(it.X + it.Width <= available + 0.01f, $"item {it.SegIndex} ends at {it.X + it.Width}, past {available}");

        string? clicked = null;
        bool editRequested = false;
        bar.SegmentClicked += p => clicked = p;
        bar.EditRequested += () => editRequested = true;

        bar.OnMouseDown(MouseButton.Left, (int)available + 2, 14);

        Assert.True(editRequested, "a click in the reserved tail must open the path editor");
        Assert.Null(clicked); // and must NOT also navigate — asserting only the former misses a double-fire
    }

    [Fact]
    public void TailClick_RaisesEditRequested_AndNotSegmentClicked()
    {
        var bar = FiveSegments();
        bar.Width = 4000;
        bar.Height = 28;

        string? clicked = null;
        bool editRequested = false;
        bar.SegmentClicked += p => clicked = p;
        bar.EditRequested += () => editRequested = true;

        bar.OnMouseDown(MouseButton.Left, bar.Width - 1, 14);

        Assert.True(editRequested);
        Assert.Null(clicked);
    }

    [Fact]
    public void ChipClick_RaisesSegmentClicked_AndNotEditRequested()
    {
        var bar = FiveSegments();
        bar.Width = 4000;
        bar.Height = 28;

        string? clicked = null;
        bool editRequested = false;
        bar.SegmentClicked += p => clicked = p;
        bar.EditRequested += () => editRequested = true;

        var chip = bar.ItemGeometryForTest(bar.Width).First(i => i.SegIndex == 3);
        bar.OnMouseDown(MouseButton.Left, (int)(chip.X + chip.Width / 2f), 14);

        Assert.Equal(@"C:\Users\me", clicked);
        Assert.False(editRequested, "a chip click navigates; it must not also swap in the path editor");
    }

    [Fact]
    public void EllipsisClick_RaisesNeitherEvent()
    {
        var bar = FiveSegments();
        var full = bar.ItemGeometryForTest(10_000f);
        // Wide enough for "root › … › tail" (so an ellipsis chip is laid out), too narrow for all five.
        bar.Width = (int)(LaidOutWidth(full) * 0.75f + BreadcrumbBar.EditAffordanceWidth);
        bar.Height = 28;

        var ellipsis = bar.ItemGeometryForTest(bar.Width).Single(i => i.SegIndex < 0); // precondition

        string? clicked = null;
        bool editRequested = false;
        bar.SegmentClicked += p => clicked = p;
        bar.EditRequested += () => editRequested = true;

        bar.OnMouseDown(MouseButton.Left, (int)(ellipsis.X + ellipsis.Width / 2f), 14);

        // The chevron is a collapsed-segments affordance, not free space: it is neither a navigation
        // target nor the click-to-edit gesture.
        Assert.Null(clicked);
        Assert.False(editRequested);
    }

    [Fact]
    public void Cursor_IsHandOverAChip_ArrowOverTheEllipsis_IBeamOverTheTail()
    {
        var bar = FiveSegments();
        var full = bar.ItemGeometryForTest(10_000f);
        bar.Width = (int)(LaidOutWidth(full) * 0.75f + BreadcrumbBar.EditAffordanceWidth);
        bar.Height = 28;

        var items = bar.ItemGeometryForTest(bar.Width);
        var chip = items.First(i => i.SegIndex == 0);
        var ellipsis = items.Single(i => i.SegIndex < 0);

        bar.OnMouseMove((int)(chip.X + chip.Width / 2f), 14);
        Assert.Equal(CursorType.Hand, bar.Cursor);

        bar.OnMouseMove((int)(ellipsis.X + ellipsis.Width / 2f), 14);
        Assert.Equal(CursorType.Arrow, bar.Cursor);

        bar.OnMouseMove(bar.Width - 1, 14);
        Assert.Equal(CursorType.IBeam, bar.Cursor);
    }
}
