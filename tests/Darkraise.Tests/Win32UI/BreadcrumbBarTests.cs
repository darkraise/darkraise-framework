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
}
