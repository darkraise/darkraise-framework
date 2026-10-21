namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class BreadcrumbTests
{
    public BreadcrumbTests() => ThemeManager.Initialize();

    private static Breadcrumb Trail(int count)
    {
        var items = Enumerable.Range(0, count).Select(i => new BreadcrumbItem($"Level {i}", Tag: i)).ToList();
        return new Breadcrumb { Items = items };
    }

    [Fact]
    public void WideEnoughShowsEveryItem()
    {
        var crumb = Trail(5);

        var slots = crumb.SlotsForTest(4000);

        Assert.Equal([0, 1, 2, 3, 4], slots.Select(s => s.ItemIndex));
    }

    [Fact]
    public void NarrowKeepsTheRootTheEllipsisAndTheCurrentItem()
    {
        var crumb = Trail(5);

        var slots = crumb.SlotsForTest(1);

        Assert.Equal([0, -1, 4], slots.Select(s => s.ItemIndex));
    }

    [Fact]
    public void OverflowMenuListsExactlyTheHiddenItemsInOrder()
    {
        var crumb = Trail(5);
        crumb.ArrangeOverride(new Rectangle(0, 0, 1, 32));
        int ellipsis = crumb.SlotsForTest(1).ToList().FindIndex(s => s.ItemIndex == -1);

        crumb.ActivateSlotForTest(ellipsis);

        var menu = crumb.OverflowMenuForTest!;
        Assert.True(menu.IsOpen);
        Assert.Equal(["Level 1", "Level 2", "Level 3"], menu.ItemsForTest.Select(i => i.Text));
    }

    [Fact]
    public void ChoosingAnOverflowRowRaisesItsItem()
    {
        BreadcrumbItem? clicked = null;
        var crumb = Trail(5);
        crumb.ItemClicked += item => clicked = item;
        crumb.ArrangeOverride(new Rectangle(0, 0, 1, 32));
        int ellipsis = crumb.SlotsForTest(1).ToList().FindIndex(s => s.ItemIndex == -1);
        crumb.ActivateSlotForTest(ellipsis);

        crumb.OverflowMenuForTest!.ItemsForTest[1].Command!.Execute(null);

        Assert.Equal(2, clicked?.Tag);
    }

    [Fact]
    public void ACollapsedTrailPaintsTheEllipsisBetweenTheRootAndTheCurrentItem()
    {
        var crumb = Trail(5);

        var ctx = Paint(crumb, width: 1);

        Assert.Equal(["Level 0", "…", "Level 4"], ctx.Texts.Select(t => t.Text));
        Assert.Equal(ThemeManager.Current.ForegroundMuted, Assert.Single(ctx.Texts, t => t.Text == "…").Color);
    }

    [Fact]
    public void ActivatingTheEllipsisAgainClosesItsMenuInsteadOfStackingAnother()
    {
        var crumb = Trail(5);
        crumb.ArrangeOverride(new Rectangle(0, 0, 1, 32));
        int ellipsis = crumb.SlotsForTest(1).ToList().FindIndex(s => s.ItemIndex == -1);

        crumb.ActivateSlotForTest(ellipsis);
        var first = crumb.OverflowMenuForTest!;
        crumb.ActivateSlotForTest(ellipsis);

        Assert.False(first.IsOpen);

        crumb.ActivateSlotForTest(ellipsis);

        Assert.True(crumb.OverflowMenuForTest!.IsOpen);
        Assert.True(first.IsDisposed);
    }

    [Fact]
    public void DisposingTheBreadcrumbDisposesItsOverflowMenu()
    {
        var crumb = Trail(5);
        crumb.ArrangeOverride(new Rectangle(0, 0, 1, 32));
        int ellipsis = crumb.SlotsForTest(1).ToList().FindIndex(s => s.ItemIndex == -1);
        crumb.ActivateSlotForTest(ellipsis);
        var menu = crumb.OverflowMenuForTest!;

        crumb.Dispose();

        Assert.True(menu.IsDisposed);
    }

    [Fact]
    public void ClickingASegmentRaisesItsItem()
    {
        BreadcrumbItem? clicked = null;
        var crumb = Trail(3);
        crumb.ItemClicked += item => clicked = item;
        crumb.ArrangeOverride(new Rectangle(0, 0, 4000, 32));

        crumb.ActivateSlotForTest(1);

        Assert.Equal(1, clicked?.Tag);
    }

    [Fact]
    public void AMousePressDraggedOntoAnotherSegmentActivatesNeither()
    {
        var clicked = new List<object?>();
        var crumb = Trail(3);
        crumb.ItemClicked += item => clicked.Add(item.Tag);
        crumb.ArrangeOverride(new Rectangle(0, 0, 4000, 32));
        var slots = crumb.SlotsForTest(4000);
        int first = (int)(slots[0].X + slots[0].Width / 2);
        int second = (int)(slots[1].X + slots[1].Width / 2);

        crumb.OnMouseDown(MouseButton.Left, first, 16);
        crumb.OnMouseUp(MouseButton.Left, second, 16);
        Assert.Empty(clicked);

        crumb.OnMouseDown(MouseButton.Left, second, 16);
        crumb.OnMouseUp(MouseButton.Left, second, 16);
        Assert.Equal([1], clicked);
    }

    [Fact]
    public void WithPaddingAPressOnThePaintedItemActivatesIt()
    {
        BreadcrumbItem[] items = [new("Home"), new("Docs"), new("Page")];
        var crumb = new Breadcrumb { Items = items, Padding = new Padding(120, 3, 5, 4) };
        BreadcrumbItem? clicked = null;
        crumb.ItemClicked += item => clicked = item;
        crumb.ArrangeOverride(new Rectangle(0, 0, 600, 40));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(crumb, ctx, 600, 40);

        var docs = Assert.Single(ctx.Texts, t => t.Text == "Docs");
        int x = (int)docs.X + 1;
        crumb.OnMouseDown(MouseButton.Left, x, 20);
        crumb.OnMouseUp(MouseButton.Left, x, 20);

        Assert.Same(items[1], clicked);
    }

    [Fact]
    public void WithPaddingTheMeasureGrowsByTheInsets()
    {
        var plain = Trail(3).MeasureOverride(new Size(4000, 200));
        var padded = Trail(3);
        padded.Padding = new Padding(120, 3, 5, 4);

        var size = padded.MeasureOverride(new Size(4000, 200));

        Assert.Equal(plain.Width + 125, size.Width);
        Assert.Equal(plain.Height + 7, size.Height);
    }

    [Fact]
    public void WithPaddingTheOverflowMenuAnchorsUnderThePaintedEllipsis()
    {
        var crumb = Trail(5);
        crumb.Padding = new Padding(120, 3, 5, 4);
        crumb.ArrangeOverride(new Rectangle(0, 0, 126, 32)); // a 1 px content box: root, ellipsis, current item
        var slots = crumb.SlotsForTest(1);
        int ellipsis = slots.ToList().FindIndex(s => s.ItemIndex == -1);

        crumb.ActivateSlotForTest(ellipsis);

        var anchor = crumb.OverflowMenuForTest!.AnchorRect!.Value;
        Assert.Equal(120 + (int)slots[ellipsis].X, anchor.X);
    }

    [Fact]
    public void WithPaddingAnEmptyTrailMeasuresToTheInsetsAlone()
    {
        var plain = new Breadcrumb().MeasureOverride(new Size(4000, 200));
        var padded = new Breadcrumb { Padding = new Padding(120, 3, 5, 4) }.MeasureOverride(new Size(4000, 200));

        Assert.Equal(0, plain.Width);
        Assert.Equal((125, plain.Height + 7), (padded.Width, padded.Height));
    }

    [Fact]
    public void TheCurrentItemRaisesNothing()
    {
        int clicked = 0;
        var crumb = Trail(3);
        crumb.ItemClicked += _ => clicked++;
        crumb.ArrangeOverride(new Rectangle(0, 0, 4000, 32));

        crumb.ActivateSlotForTest(2);

        Assert.Equal(0, clicked);
    }

    [Fact]
    public void LongLabelsAreMiddleTruncated()
    {
        var crumb = new Breadcrumb { Items = [new BreadcrumbItem(new string('W', 80)), new BreadcrumbItem("End")] };

        var label = crumb.SlotsForTest(4000)[0].Display;

        Assert.Contains("…", label);
        Assert.True(Graphics.ThemeRenderer.MeasureText(label, ThemeManager.Current.FontSizeMd).Width <= Breadcrumb.MaxLabelWidth);
    }

    [Fact]
    public void TruncateMiddleKeepsBothEnds()
    {
        string result = Breadcrumb.TruncateMiddle("abcdefghij", 55, s => s.Length * 10);

        Assert.Equal("ab…ij", result);
    }

    [Fact]
    public void ArrowsMoveFocusBetweenClickableSegments()
    {
        var crumb = Trail(4);
        crumb.ArrangeOverride(new Rectangle(0, 0, 4000, 32));
        crumb.OnGotFocus();

        Assert.Equal(2, crumb.FocusedSlotForTest);
        crumb.OnKeyDown(VirtualKeys.Left);
        Assert.Equal(1, crumb.FocusedSlotForTest);
        crumb.OnKeyDown(VirtualKeys.Home);
        Assert.Equal(0, crumb.FocusedSlotForTest);
        crumb.OnKeyDown(VirtualKeys.End);
        Assert.Equal(2, crumb.FocusedSlotForTest);
        crumb.OnKeyDown(VirtualKeys.Right);
        Assert.Equal(2, crumb.FocusedSlotForTest);
    }

    [Fact]
    public void FocusFollowsItsItemIntoTheEllipsisWhenTheTrailCollapses()
    {
        var crumb = Trail(5);
        crumb.ArrangeOverride(new Rectangle(0, 0, 4000, 32));
        crumb.OnGotFocus();
        crumb.OnKeyDown(VirtualKeys.Left);
        Assert.Equal(2, crumb.FocusedSlotForTest);

        crumb.ArrangeOverride(new Rectangle(0, 0, 1, 32));

        Assert.Equal([0, -1, 4], crumb.SlotsForTest(1).Select(s => s.ItemIndex));
        Assert.Equal(1, crumb.FocusedSlotForTest);
    }

    [Fact]
    public void FocusStaysOnItsItemWhenTheTrailWidens()
    {
        var crumb = Trail(5);
        crumb.ArrangeOverride(new Rectangle(0, 0, 1, 32));
        crumb.OnGotFocus();
        crumb.OnKeyDown(VirtualKeys.Home);
        Assert.Equal(0, crumb.FocusedSlotForTest);

        crumb.ArrangeOverride(new Rectangle(0, 0, 4000, 32));

        Assert.Equal(0, crumb.FocusedSlotForTest);
    }

    [Fact]
    public void EnterActivatesTheFocusedSegment()
    {
        BreadcrumbItem? clicked = null;
        var crumb = Trail(3);
        crumb.ItemClicked += item => clicked = item;
        crumb.ArrangeOverride(new Rectangle(0, 0, 4000, 32));
        crumb.OnGotFocus();

        crumb.OnKeyDown(VirtualKeys.Return);

        Assert.Equal(1, clicked?.Tag);
    }

    [Fact]
    public void EmptyItemsMeasureToNothing()
    {
        var crumb = new Breadcrumb();

        Assert.Equal(0, crumb.Measure(new Size(400, 100)).Width);
    }

    [Fact]
    public void SmallIsShorterThanMedium()
    {
        var medium = Trail(2).Measure(new Size(4000, 100));
        var small = new Breadcrumb { Items = Trail(2).Items, Size = BreadcrumbSize.Sm }.Measure(new Size(4000, 100));

        Assert.Equal(ThemeManager.Current.Cell, medium.Height);
        Assert.Equal(ThemeManager.Current.CellSm, small.Height);
    }

    private static RecordingDrawingContext Paint(Breadcrumb crumb, int width = 4000)
    {
        crumb.ArrangeOverride(new Rectangle(0, 0, width, 32));
        var ctx = new RecordingDrawingContext();
        crumb.OnPaintContent(ctx, new Rectangle(0, 0, width, 32));
        return ctx;
    }

    [Theory]
    [InlineData(BreadcrumbSize.Md)]
    [InlineData(BreadcrumbSize.Sm)]
    public void TheCurrentItemIsDrawnAtTheEmphasisSize(BreadcrumbSize size)
    {
        var crumb = Trail(3);
        crumb.Size = size;
        var tokens = ThemeManager.Current;

        var ctx = Paint(crumb);

        var first = Assert.Single(ctx.Texts, t => t.Text == "Level 0");
        var last = Assert.Single(ctx.Texts, t => t.Text == "Level 2");
        Assert.Equal(tokens.FontSizeEmphasis, last.FontSize);
        Assert.Equal(size == BreadcrumbSize.Sm ? tokens.FontSizeSm : tokens.FontSizeMd, first.FontSize);
        Assert.NotEqual(first.FontStyle, last.FontStyle);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HoverPillAndTextColourFollowEnabled(bool enabled)
    {
        var crumb = Trail(3);
        crumb.Enabled = enabled;
        var tokens = ThemeManager.Current;
        Paint(crumb);
        crumb.OnMouseMove(4, 16);

        var ctx = Paint(crumb);

        bool pill = ctx.Rects.Any(r => r.Op == "FillRoundedRect" && r.Color == tokens.HoverStepFor(crumb.HostSurface));
        var first = Assert.Single(ctx.Texts, t => t.Text == "Level 0");
        Assert.Equal(enabled, pill);
        Assert.Equal(enabled ? tokens.Foreground : tokens.ForegroundMuted, first.Color);
    }

    [Fact]
    public void TheCurrentSlotIsMeasuredAtTheEmphasisSize()
    {
        var crumb = Trail(3);
        var tokens = ThemeManager.Current;

        var slot = crumb.SlotsForTest(4000)[2];

        float text = ThemeRenderer.MeasureText("Level 2", tokens.FontSizeEmphasis, tokens.FontWeightBold).Width;
        Assert.Equal(2 * tokens.SpacingXs + text, slot.Width, 0.01f);
    }

    [Fact]
    public void TheCurrentItemIsTruncatedWithTheEmphasisMeasure()
    {
        var crumb = new Breadcrumb { Items = [new BreadcrumbItem("Root"), new BreadcrumbItem(new string('W', 80))] };
        var tokens = ThemeManager.Current;

        var label = crumb.SlotsForTest(4000)[1].Display;

        Assert.Contains("…", label);
        Assert.True(
            ThemeRenderer.MeasureText(label, tokens.FontSizeEmphasis, tokens.FontWeightBold).Width <= Breadcrumb.MaxLabelWidth
        );
    }

    [Fact]
    public void TheSlotsFollowTheItemsTheWidthTheSizeAndTheTheme()
    {
        var items = Enumerable.Range(0, 3).Select(i => new BreadcrumbItem($"Level {i}", Tag: i)).ToList();
        var crumb = new Breadcrumb { Items = items };

        Assert.Equal([0, 1, 2], crumb.SlotsForTest(4000).Select(s => s.ItemIndex));
        Assert.Equal([0, -1, 2], crumb.SlotsForTest(1).Select(s => s.ItemIndex));

        items.Add(new BreadcrumbItem("Level 3", Tag: 3));
        Assert.Equal([0, 1, 2, 3], crumb.SlotsForTest(4000).Select(s => s.ItemIndex));

        items[1] = new BreadcrumbItem("Renamed", Tag: 1); // same count: only the per-item check sees it
        Assert.Equal("Renamed", crumb.SlotsForTest(4000)[1].Display);

        float mediumSecondX = crumb.SlotsForTest(4000)[1].X;
        crumb.Size = BreadcrumbSize.Sm;
        Assert.NotEqual(mediumSecondX, crumb.SlotsForTest(4000)[1].X);

        float firstWidth = crumb.SlotsForTest(4000)[0].Width;
        try
        {
            ThemeManager.SetDensity(Density.Spacious);
            Assert.NotEqual(firstWidth, crumb.SlotsForTest(4000)[0].Width);
        }
        finally
        {
            ThemeManager.SetDensity(Density.Comfortable);
        }
    }
}
