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
        bar.RaiseClickAtFirstSegmentForTest();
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
    public void OnMouseDown_HitsExactChipReportedByGeometry()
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

        var geometry = bar.ItemGeometryForTest(bar.Width);
        Assert.Contains(geometry, i => i.SegIndex >= 0); // sanity: geometry actually has hit targets

        string? clicked = null;
        bar.SegmentClicked += p => clicked = p;

        foreach (var item in geometry)
        {
            if (item.SegIndex < 0)
                continue; // the ellipsis chip has no hit target

            clicked = null;
            int midX = (int)(item.X + item.Width / 2f);
            bar.OnMouseDown(MouseButton.Left, midX, 14);
            Assert.Equal(segments[item.SegIndex].Path, clicked);
        }
    }
}
