namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.ThumbnailGridTestSupport;

[Collection("ThemeManager")]
public class ThumbnailGridLayoutTests
{
    public ThumbnailGridLayoutTests() => ThemeManager.Initialize();

    [Fact]
    public void Grid_LaysItemsOutInColumnsThatFillTheWidth()
    {
        // 400 wide, tiles at least 72: (400 - 4) / 76 = 5 columns, each (400 - 8 - 4 * 4) / 5 = 75 wide.
        var grid = MakeGrid(10);

        Assert.Equal(5, grid.ColumnsForTest);
        Assert.Equal(new Rectangle(4, 4, 75, 94), grid.ItemRectForTest(0));
        Assert.Equal(new Rectangle(320, 4, 75, 94), grid.ItemRectForTest(4));
        Assert.Equal(new Rectangle(4, 102, 75, 94), grid.ItemRectForTest(5));
        Assert.Equal(0, grid.MaxScrollForTest);
    }

    [Fact]
    public void Grid_LeavesTheScrollbarItsStrip_WhenTheItemsOverflow()
    {
        // 100 items in 5 columns are 20 rows: 20 * 98 + 4 = 1964 high in a 300 high view.
        // The strip takes 14, so the tiles share 386: (386 - 8 - 16) / 5 = 72 each.
        var grid = MakeGrid(100);

        Assert.Equal(5, grid.ColumnsForTest);
        Assert.Equal(new Rectangle(308, 4, 72, 94), grid.ItemRectForTest(4));
        Assert.True(grid.ItemRectForTest(4).Right <= 400 - ScrollbarPainter.StripWidth);
        Assert.Equal(1664, grid.MaxScrollForTest);
    }

    [Theory]
    [InlineData(32, 9)] // (400 - 4) / 44
    [InlineData(64, 5)] // (400 - 4) / 76
    [InlineData(128, 2)] // overflowing: (386 - 4) / 140
    [InlineData(512, 1)] // wider than the view: one column all the same
    public void ThumbnailSize_DecidesTheColumnCount(int size, int wantColumns)
    {
        var grid = MakeGrid(4, size: size);

        Assert.Equal(wantColumns, grid.ColumnsForTest);
    }

    [Fact]
    public void AViewNarrowerThanTheThumbnail_ShrinksTheTileToFitIt()
    {
        // 4 tiles of 512 overflow, so the tiles have 386 less the padding of 4 on each side: the well is 378 less
        // the tile's own 4 on each side, 370, and the tile is that plus the 30 of its padding and label.
        var grid = MakeGrid(4, size: 512);

        Assert.Equal(new Rectangle(4, 4, 378, 400), grid.ItemRectForTest(0));
        Assert.Equal(new Rectangle(4, 408, 378, 400), grid.ItemRectForTest(1));
    }

    [Theory]
    [InlineData(8, 32)]
    [InlineData(100, 100)]
    [InlineData(9999, 512)]
    public void ThumbnailSize_IsClampedToItsRange(int set, int want)
    {
        var grid = MakeGrid(4);

        grid.ThumbnailSize = set;

        Assert.Equal(want, grid.ThumbnailSize);
    }

    [Fact]
    public void ThumbnailSizeChanged_IsRaisedOncePerChange()
    {
        var grid = MakeGrid(4);
        var raised = new List<int>();
        grid.ThumbnailSizeChanged += raised.Add;

        grid.ThumbnailSize = 96;
        grid.ThumbnailSize = 96;
        grid.ThumbnailSize = 9999;

        Assert.Equal([96, 512], raised);
    }

    [Theory]
    [InlineData(64)]
    [InlineData(256)]
    public void List_IsOneFullWidthRowPerItem_WhateverTheThumbnailSize(int size)
    {
        var grid = MakeGrid(5, size: size, view: ThumbnailGridView.List);

        Assert.Equal(1, grid.ColumnsForTest);
        Assert.Equal(new Rectangle(2, 2, 396, 32), grid.ItemRectForTest(0));
        Assert.Equal(new Rectangle(2, 36, 396, 32), grid.ItemRectForTest(1));
    }

    [Fact]
    public void RealizedCells_StayBoundedByTheViewport_Over150000Items()
    {
        // A 300 high view shows 4 rows of 98, or 5 at the one offset in 98 where the last pixel of one row and the first
        // of another are both in view (1 + 4 + 3 * 98 + 1 = 300). With one row kept ready above and below the control
        // never holds more than (5 + 2) * 5 = 35 cells, wherever it is scrolled.
        var grid = MakeGrid(150_000);

        Paint(grid);
        Assert.Equal(25, grid.RealizedCellCountForTest); // rows 0 to 3 visible, row 4 kept ready

        grid.SnapScrollForTest(98_004); // row 1000 at the top
        Paint(grid);
        Assert.Equal(30, grid.RealizedCellCountForTest); // rows 999 to 1004

        Assert.Equal(2_939_704, grid.MaxScrollForTest); // 30000 rows: 30000 * 98 + 4 - 300
        grid.SnapScrollForTest(2_939_704);
        Paint(grid);
        Assert.Equal(25, grid.RealizedCellCountForTest); // rows 29995 to 29999

        for (int offset = 0; offset <= 2_939_704; offset += 14_717)
        {
            grid.SnapScrollForTest(offset);
            Paint(grid);
            Assert.InRange(grid.RealizedCellCountForTest, 1, 35);
        }

        grid.SnapScrollForTest(98_195); // the last pixel of row 1001 and the first of row 1005
        Paint(grid);
        Assert.Equal(35, grid.RealizedCellCountForTest); // rows 1000 to 1006
    }

    [Fact]
    public void RealizedRows_StayBoundedByTheViewport_InListView()
    {
        // Rows of 32 every 34: a 300 high view shows rows 0 to 8, and row 9 is kept ready.
        var grid = MakeGrid(150_000, view: ThumbnailGridView.List);

        Paint(grid);
        Assert.Equal(10, grid.RealizedCellCountForTest);

        for (int offset = 0; offset <= grid.MaxScrollForTest; offset += 25_013)
        {
            grid.SnapScrollForTest(offset);
            Paint(grid);
            Assert.InRange(grid.RealizedCellCountForTest, 1, 12);
        }
    }

    [Fact]
    public void LoweringTheItemCount_ReleasesTheCellsPastTheEnd_AndClampsTheScroll()
    {
        var grid = MakeGrid(100);
        grid.SnapScrollForTest(1664);
        Paint(grid);

        grid.ItemCount = 3;
        Paint(grid);

        Assert.Equal(0, grid.ScrollOffsetForTest);
        Assert.Equal(3, grid.RealizedCellCountForTest);
    }

    [Theory]
    [InlineData(90, 10, 1)] // item 1 spans x 83 to 158
    [InlineData(80, 10, -1)] // the 4 wide gap between item 0 and item 1
    [InlineData(10, 100, -1)] // the gap between the two rows
    [InlineData(10, 110, 5)] // the second row starts at 102
    [InlineData(10, 250, -1)] // below the last row
    public void ThePointer_IsOverTheItemWhoseTileHoldsIt(int x, int y, int want)
    {
        var grid = MakeGrid(10);

        grid.OnMouseMove(x, y);

        Assert.Equal(want, grid.HoveredIndexForTest);
    }

    [Fact]
    public void ThePointer_IsOverNoItem_WhereTheLastRowIsNotFull()
    {
        var grid = MakeGrid(7); // the second row holds items 5 and 6

        grid.OnMouseMove(4 + 2 * 79 + 10, 110); // third column of the second row

        Assert.Equal(-1, grid.HoveredIndexForTest);
    }

    // The input router withholds clicks and keys from a disabled control but still forwards pointer moves.
    [Fact]
    public void ADisabledGrid_DropsItsHoverAndItsTooltip_AndTakesNoneFromALaterMove()
    {
        var grid = MakeGrid(10);
        Hover(grid, 3);

        grid.Enabled = false;

        Assert.Equal(-1, grid.HoveredIndexForTest);
        Assert.Null(grid.ItemTooltipForTest!.Target);

        Hover(grid, 4);

        Assert.Equal(-1, grid.HoveredIndexForTest);
        Assert.Null(grid.ItemTooltipForTest.Target);
    }

    [Fact]
    public void TheWheel_ScrollsByARow_WhenTheItemsOverflow()
    {
        long now = 100_000;
        SmoothScroller.ClockForTests = () => now;
        try
        {
            var grid = MakeGrid(100);

            bool consumed = ((IScrollable)grid).HandleScroll(-120, horizontal: false);
            now += 5_000; // well past the ease

            Assert.True(consumed);
            Assert.Equal(98, grid.ScrollOffsetForTest);
        }
        finally
        {
            SmoothScroller.ClockForTests = null;
        }
    }

    [Theory]
    [InlineData(10, false)] // everything fits: the wheel is the parent's
    [InlineData(100, true)] // a sideways wheel is the parent's too
    public void TheWheel_IsLeftToTheParent_WhenThereIsNothingToScroll(int count, bool horizontal)
    {
        var grid = MakeGrid(count);

        Assert.False(((IScrollable)grid).HandleScroll(-120, horizontal));
        Assert.Equal(0, grid.ScrollOffsetForTest);
    }

    [Fact]
    public void DraggingTheScrollbar_Scrolls_AndSelectsNothing()
    {
        // The strip is x 386 to 400. Below the 14 high stepper the thumb starts at y 14.
        var grid = MakeGrid(100);
        Paint(grid);

        grid.OnMouseDown(MouseButton.Left, 393, 20);
        grid.OnMouseMove(393, 120);
        grid.OnMouseUp(MouseButton.Left, 393, 120);
        grid.ClickItem(ctrl: false, shift: false);

        Assert.True(grid.ScrollOffsetForTest > 0, $"offset {grid.ScrollOffsetForTest}");
        Assert.Equal(0, grid.SelectedCount);
    }

    [Fact]
    public void ChangingTheThumbnailSize_KeepsTheFirstVisibleItemAtTheTop()
    {
        var grid = MakeGrid(150_000);
        grid.SnapScrollForTest(98_004); // item 5000 opens the first visible row, flush with the top
        Assert.Equal(0, grid.ItemRectForTest(5000).Y);

        grid.ThumbnailSize = 128;

        Assert.Equal(0, grid.ItemRectForTest(5000).Y);
    }

    [Fact]
    public void SwitchingTheView_KeepsTheCurrentItemWhereItWas()
    {
        // Selecting item 5000 scrolls its row (98004 to 98098) to the bottom of the view: 98098 + 4 - 300 = 97802.
        var grid = MakeGrid(150_000);
        grid.Select(5000);
        Assert.Equal(202, grid.ItemRectForTest(5000).Y);

        grid.View = ThumbnailGridView.List;

        Assert.Equal(202, grid.ItemRectForTest(5000).Y);
    }

    [Fact]
    public void CtrlAndTheWheel_StepTheThumbnailSize()
    {
        var grid = MakeGrid(100);

        bool up = grid.OnMouseWheel(new MouseWheelInput(120, false, KeyModifiers.Ctrl, 0, 0));
        Assert.True(up);
        Assert.Equal(96, grid.ThumbnailSize);

        grid.OnMouseWheel(new MouseWheelInput(-120, false, KeyModifiers.Ctrl, 0, 0));
        grid.OnMouseWheel(new MouseWheelInput(-120, false, KeyModifiers.Ctrl, 0, 0));
        Assert.Equal(48, grid.ThumbnailSize);
    }

    [Fact]
    public void CtrlAndTheWheel_AreConsumedAtTheLargestSize_AndThePlainWheelNever()
    {
        var grid = MakeGrid(100, size: 512);

        Assert.True(grid.OnMouseWheel(new MouseWheelInput(120, false, KeyModifiers.Ctrl, 0, 0)));
        Assert.Equal(512, grid.ThumbnailSize);
        Assert.False(grid.OnMouseWheel(new MouseWheelInput(120, false, KeyModifiers.None, 0, 0)));
    }

    [Fact]
    public void CtrlAndTheWheel_AreConsumedInTheListView_WhichTheThumbnailSizeDoesNotChange()
    {
        var grid = MakeGrid(100, view: ThumbnailGridView.List);

        Assert.True(grid.OnMouseWheel(new MouseWheelInput(120, false, KeyModifiers.Ctrl, 0, 0)));

        Assert.Equal(64, grid.ThumbnailSize);
    }

    [Theory]
    [InlineData(0, 0, 1000, 1000, 400, 300)] // room to spare: the default size
    [InlineData(0, 0, 250, 180, 250, 180)] // less than the default: what is offered
    [InlineData(640, 480, 1000, 1000, 640, 480)] // an explicit size is kept
    public void TheGrid_MeasuresToItsExplicitSize_OrElseToADefaultThatFitsWhatIsOffered(
        int width,
        int height,
        int offeredWidth,
        int offeredHeight,
        int wantWidth,
        int wantHeight
    )
    {
        var grid = new ThumbnailGrid { ItemCount = 150_000 };
        if (width > 0)
        {
            grid.Width = width;
            grid.Height = height;
        }

        Assert.Equal(new Size(wantWidth, wantHeight), grid.MeasureOverride(new Size(offeredWidth, offeredHeight)));
    }

    [Fact]
    public void ResizingTheGrid_KeepsTheFirstVisibleItemAtTheTop()
    {
        var grid = MakeGrid(150_000);
        grid.SnapScrollForTest(98_004); // item 5000 opens the first visible row, flush with the top

        grid.ArrangeOverride(new Rectangle(0, 0, 800, 300)); // 10 columns: item 5000 opens row 500

        Assert.Equal(10, grid.ColumnsForTest);
        Assert.Equal(0, grid.ItemRectForTest(5000).Y);
    }

    [Fact]
    public void LosingTheMouseCapture_EndsAScrollbarDrag()
    {
        var grid = MakeGrid(100);
        grid.OnMouseDown(MouseButton.Left, 393, 20);
        grid.OnMouseMove(393, 60);
        int dragged = grid.ScrollOffsetForTest;
        Assert.True(dragged > 0, $"offset {dragged}");

        grid.OnMouseCaptureLost();
        grid.OnMouseMove(393, 120);

        Assert.Equal(dragged, grid.ScrollOffsetForTest);
    }
}
