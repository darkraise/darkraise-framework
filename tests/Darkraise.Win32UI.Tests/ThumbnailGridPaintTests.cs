namespace Darkraise.Win32UI.Tests;

using System.Diagnostics;
using System.Reflection;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.ThumbnailGridTestSupport;

/// <summary>
/// What a paint draws. At 400 by 300 with 64 pixel thumbnails item 0 is the tile (4, 4, 75, 94): its well is
/// (9, 8, 64, 64) and its name is in (8, 72, 67, 22). Item 1 is the tile (83, 4, 75, 94).
/// </summary>
[Collection("ThemeManager")]
public sealed class ThumbnailGridPaintTests : IDisposable
{
    private readonly ThumbnailGridClock _clock = new();

    public ThumbnailGridPaintTests() => ThemeManager.Initialize();

    public void Dispose() => _clock.Dispose();

    private static ThemeTokens Tokens => ThemeManager.Current;

    private static IEnumerable<RecordingDrawingContext.RecordedRect> FillsAt(
        RecordingDrawingContext ctx,
        float x,
        float y,
        float w,
        float h
    ) => ctx.Rects.Where(r => r.Op == "FillRoundedRect" && (r.X, r.Y, r.W, r.H) == (x, y, w, h));

    [Fact]
    public void ATile_ShowsItsWell_AndItsNameBelowIt()
    {
        var grid = MakeGrid(10);

        var ctx = Paint(grid);

        var well = Assert.Single(FillsAt(ctx, 9, 8, 64, 64));
        Assert.Equal((Tokens.Surface2, (float)Tokens.RadiusSm), (well.Color, well.Radius));
        Assert.Equal(10, ctx.Texts.Count);
        var name = ctx.Texts[0];
        Assert.Equal("item 0", name.Text);
        Assert.Equal((8f, 72f, 67f, 22f), (name.X, name.Y, name.W, name.H));
        Assert.Equal((Tokens.FontSizeSm, Tokens.Foreground), (name.FontSize, name.Color));
        Assert.Equal((1, 1, true), (name.HAlign, name.VAlign, name.Trim));
    }

    [Fact]
    public void OnlyTheVisibleRows_ArePainted_Over150000Items()
    {
        var grid = MakeGrid(150_000);

        Assert.Equal(Enumerable.Range(0, 20).Select(i => $"item {i}"), Paint(grid).Texts.Select(t => t.Text));

        grid.SnapScrollForTest(98_004);
        Assert.Equal(Enumerable.Range(5000, 20).Select(i => $"item {i}"), Paint(grid).Texts.Select(t => t.Text));
    }

    [Fact]
    public void ASelectedTile_IsFilledOverItsHoverStep_AndNoOtherTileIs()
    {
        var grid = MakeGrid(10);
        Click(grid, 1); // the pointer is still over it

        var ctx = Paint(grid);

        var tileFills = FillsAt(ctx, 83, 4, 75, 94).ToList();
        Assert.Equal([Tokens.HoverStepFor(grid.HostSurface), Tokens.SelectionFill], tileFills.Select(r => r.Color));
        Assert.Empty(FillsAt(ctx, 4, 4, 75, 94));

        grid.OnMouseLeave();
        Assert.Equal([Tokens.SelectionFill], FillsAt(Paint(grid), 83, 4, 75, 94).Select(r => r.Color));
    }

    [Fact]
    public void TheCurrentTile_IsOutlined_OnlyWhileFocusIsKeyboardVisible()
    {
        var grid = MakeGrid(10);
        grid.Select(1);
        Assert.DoesNotContain(Paint(grid).Rects, r => r.Op == "DrawRoundedRect" && r.Color == Tokens.BorderFocus);

        grid.IsFocusVisible = true;

        var outline = Assert.Single(Paint(grid).Rects, r => r.Op == "DrawRoundedRect" && r.Color == Tokens.BorderFocus);
        Assert.Equal((83.5f, 4.5f, 74f, 93f, 1f), (outline.X, outline.Y, outline.W, outline.H, outline.Thickness));
    }

    [Fact]
    public void AGridWithoutItems_ShowsTheHostsEmptyText_OrNothing()
    {
        var grid = MakeGrid(0);
        Assert.Empty(Paint(grid).Texts);

        grid.EmptyText = "No assets here";

        var text = Assert.Single(Paint(grid).Texts);
        Assert.Equal("No assets here", text.Text);
        Assert.Equal((0f, 0f, 400f, 300f), (text.X, text.Y, text.W, text.H));
        Assert.Equal((Tokens.FontSizeMd, Tokens.ForegroundMuted), (text.FontSize, text.Color));
        Assert.Equal((1, 1), (text.HAlign, text.VAlign));
    }

    [Theory]
    [InlineData(0)] // the first load: the host has no items yet
    [InlineData(10)]
    public void ABusyGrid_ShowsSkeletonTiles_AndAsksForNothing(int count)
    {
        var loader = new RecordingThumbnailLoader();
        var grid = MakeGrid(count);
        grid.ThumbnailLoader = loader.Load;
        grid.EmptyText = "No assets here";

        grid.IsBusy = true;
        var ctx = Settle(grid, _clock);

        // 5 columns and the 3 whole rows that fit in 300: wells where the tiles' wells would be.
        var wells = ctx.Rects.Where(r => r is { Op: "FillRoundedRect", W: 64f, H: 64f }).ToList();
        Assert.Equal(15, wells.Count);
        Assert.Equal((9f, 8f, Tokens.Surface3), (wells[0].X, wells[0].Y, wells[0].Color));
        Assert.Empty(ctx.Texts);
        Assert.Empty(loader.Calls);
    }

    [Fact]
    public void ABusyList_ShowsSkeletonRows()
    {
        var grid = MakeGrid(0, view: ThumbnailGridView.List);

        grid.IsBusy = true;
        var ctx = Paint(grid);

        // Rows every 34 from y 2: 8 whole rows fit in 300.
        var wells = ctx.Rects.Where(r => r is { Op: "FillRoundedRect", W: 28f, H: 28f }).ToList();
        Assert.Equal(8, wells.Count);
        Assert.Equal((10f, 4f, Tokens.Surface3), (wells[0].X, wells[0].Y, wells[0].Color));
        Assert.Empty(ctx.Texts);
    }

    [Fact]
    public void AListRow_ShowsItsWell_ItsName_AndItsDetailAtTheEnd()
    {
        // Row 0 is (2, 2, 396, 32). The well is 28 square at x 10; the name starts 8 after it, at 46. The detail ends
        // 8 before the row does, at 390; the recording context measures "0 KB" in Small 12 as 28.8 wide, so 29.
        var grid = MakeGrid(5, view: ThumbnailGridView.List);
        grid.ItemDetail = index => index == 1 ? null : $"{index} KB";

        var ctx = Paint(grid);

        var well = Assert.Single(FillsAt(ctx, 10, 4, 28, 28));
        Assert.Equal(Tokens.Surface2, well.Color);

        var name = Assert.Single(ctx.Texts, t => t.Text == "item 0");
        Assert.Equal((46f, 2f, 307f, 32f), (name.X, name.Y, name.W, name.H));
        Assert.Equal((Tokens.FontSizeMd, Tokens.Foreground), (name.FontSize, name.Color));
        Assert.Equal((0, 1, true), (name.HAlign, name.VAlign, name.Trim));

        var detail = Assert.Single(ctx.Texts, t => t.Text == "0 KB");
        Assert.Equal((361f, 2f, 29f, 32f), (detail.X, detail.Y, detail.W, detail.H));
        Assert.Equal((Tokens.FontSizeSm, Tokens.ForegroundMuted), (detail.FontSize, detail.Color));
        Assert.Equal((2, 1), (detail.HAlign, detail.VAlign));

        var alone = Assert.Single(ctx.Texts, t => t.Text == "item 1"); // no detail: the name has the row
        Assert.Equal((46f, 36f, 344f, 32f), (alone.X, alone.Y, alone.W, alone.H));
        Assert.Equal(9, ctx.Texts.Count);
    }

    [Fact]
    public void HoveringAnItem_ShowsItsNameInATooltip_UntilThePointerLeavesIt()
    {
        var grid = MakeGrid(10);

        Hover(grid, 3);
        Assert.Equal("item 3", grid.ItemTooltipForTest?.Text);
        Assert.Same(grid, grid.ItemTooltipForTest!.Target);

        Hover(grid, 4);
        Assert.Equal("item 4", grid.ItemTooltipForTest.Text);
        Assert.Same(grid, grid.ItemTooltipForTest.Target);

        grid.OnMouseMove(80, 10); // the gap between item 0 and item 1
        Assert.Null(grid.ItemTooltipForTest.Target);

        Hover(grid, 3);
        grid.OnMouseLeave();
        Assert.Null(grid.ItemTooltipForTest.Target);
        Assert.Equal(-1, grid.HoveredIndexForTest);
    }

    [Fact]
    public void HoveringAnItemWhoseThumbnailFailed_AddsTheReasonOnASecondLine()
    {
        var grid = MakeGrid(10);
        grid.ThumbnailLoader = (index, _, _) => index == 2 ? Failed("not an image") : Loaded(8, 8);
        Settle(grid, _clock);

        Hover(grid, 2);
        Assert.Equal("item 2\nnot an image", grid.ItemTooltipForTest?.Text);

        Hover(grid, 3);
        Assert.Equal("item 3", grid.ItemTooltipForTest?.Text);
    }

    // The grid is the one target of every item's tooltip, and a click on the target cancels the tooltip's dwell.
    [Fact]
    public void AfterAClick_HoveringAnotherItem_StartsItsTooltipAgain()
    {
        var grid = MakeGrid(10);
        Click(grid, 3);
        Assert.False(grid.ItemTooltipForTest!.IsHoverPendingForTest);

        Hover(grid, 4);

        Assert.True(grid.ItemTooltipForTest.IsHoverPendingForTest);
    }

    // An open popup never reads its text again, so the next item's name needs the tooltip to close and open.
    [Fact]
    public void AnOpenTooltip_OpensAgainWithTheNextItemsName_WhenThePointerMovesOn()
    {
        var grid = MakeGrid(10);
        try
        {
            Hover(grid, 3);
            var tooltip = grid.ItemTooltipForTest!;
            tooltip.HwndFreeOpenForTest = true;
            var shown = new List<string?>();
            tooltip.Opened += () => shown.Add(tooltip.Text);
            tooltip.AdvanceHoverClockForTest(500);

            Hover(grid, 4);
            tooltip.AdvanceHoverClockForTest(500); // the whole dwell, in case the 300 ms warm window has passed

            Assert.Equal(["item 3", "item 4"], shown);
            Assert.Equal(IntPtr.Zero, tooltip.Handle);
        }
        finally
        {
            grid.OnMouseLeave();
            Tooltip.ResetWarmChainForTest();
        }
    }

    // R18. The budget is the control's own share of a frame: the drawing context here records and draws nothing.
    [Fact]
    [Trait("Category", "Timing")]
    public void PaintingAScrollScene_Over150000Items_TakesAMedianOf16MillisecondsOrLess()
    {
        Assert.SkipWhen(
            typeof(ThumbnailGrid).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The 16 ms budget is measured in Release: run tools/test.sh --project win32ui -c Release PaintingAScrollScene"
        );
        var grid = MakeGrid(150_000, width: 1280, height: 800, size: 128, mode: ListSelectionMode.Multiple);
        grid.ThumbnailLoader = (_, size, _) => Loaded(size, size);
        grid.SelectAll();
        for (int warmUp = 0; warmUp < 20; warmUp++)
        {
            _clock.Advance(16);
            Paint(grid);
        }

        // 300 frames of a slow scroll, where every new row gets to load, then 300 of a scrollbar drag through the list.
        var times = new List<double>();
        for (int frame = 0; frame < 600; frame++)
        {
            grid.SnapScrollForTest(frame < 300 ? frame * 40 : 12_000 + (frame - 300) * 8_000);
            _clock.Advance(16);
            long start = Stopwatch.GetTimestamp();
            Paint(grid);
            times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        times.Sort();
        // DARKRAISE_BUDGETS_OUT names the file the asset viewer's scripts/budgets.ps1 reads the measured median from.
        if (Environment.GetEnvironmentVariable("DARKRAISE_BUDGETS_OUT") is { Length: > 0 } budgets)
            File.AppendAllText(
                budgets,
                FormattableString.Invariant($"r18-median-ms\t{times[times.Count / 2]:F2}\nr18-worst-ms\t{times[^1]:F2}\n")
            );
        Assert.True(times[times.Count / 2] <= 16, $"median {times[times.Count / 2]:F2} ms, worst {times[^1]:F2} ms");
    }
}
