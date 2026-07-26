using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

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
        // 80px cannot fit five chips + chevrons at any reasonable font, so the middle collapses.
        var items = bar.VisibleItemsForTest(80f);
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
}
