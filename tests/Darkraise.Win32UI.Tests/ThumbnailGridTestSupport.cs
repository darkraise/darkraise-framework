namespace Darkraise.Win32UI.Tests;

using Darkraise.Assets;
using Darkraise.Imaging.Pixels;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Shared setup of the <see cref="ThumbnailGrid"/> tests. Every grid is borderless, so its content box is its bounds,
/// and the arithmetic in the tests reads the default theme: spacing 4, list row height 22, cell height 32.
/// At a thumbnail size of 64 a tile is at least 72 wide and 94 tall (4 + 64 + 22 + 4), one row every 98.
/// </summary>
internal static class ThumbnailGridTestSupport
{
    public const int VkPageUp = 0x21;
    public const int VkPageDown = 0x22;
    public const int VkEnd = 0x23;
    public const int VkHome = 0x24;
    public const int VkLeft = 0x25;
    public const int VkUp = 0x26;
    public const int VkRight = 0x27;
    public const int VkDown = 0x28;
    public const int VkSpace = 0x20;
    public const int VkReturn = 0x0D;
    public const int VkA = 0x41;

    public static ThumbnailGrid MakeGrid(
        int count,
        int width = 400,
        int height = 300,
        int size = 64,
        ThumbnailGridView view = ThumbnailGridView.Grid,
        ListSelectionMode mode = ListSelectionMode.One
    )
    {
        // A tooltip closed by an earlier test within the 300 ms warm window would open this grid's at once, with a window.
        Tooltip.ResetWarmChainForTest();
        var grid = new ThumbnailGrid
        {
            Width = width,
            Height = height,
            ShowBorder = false,
            ThumbnailSize = size,
            View = view,
            SelectionMode = mode,
            ItemCount = count,
            ItemLabel = index => $"item {index}",
            PostForTest = action => action(),
        };
        grid.IsVisualNode = true;
        grid.ArrangeOverride(new Rectangle(0, 0, width, height));
        return grid;
    }

    public static RecordingDrawingContext Paint(ThumbnailGrid grid)
    {
        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, grid.LocalContentBox());
        return ctx;
    }

    /// <summary>Moves the pointer to the middle of an item, as a real pointer would reach it.</summary>
    public static void Hover(ThumbnailGrid grid, int index)
    {
        Rectangle rect = grid.ItemRectForTest(index);
        grid.OnMouseMove(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
    }

    public static void Click(ThumbnailGrid grid, int index, bool ctrl = false, bool shift = false)
    {
        Hover(grid, index);
        grid.ClickItem(ctrl, shift);
    }

    public static bool Key(ThumbnailGrid grid, int keyCode, bool ctrl = false, bool shift = false) =>
        grid.OnKeyDown(keyCode, ctrl, shift);

    /// <summary>
    /// Realises the visible cells, lets them stay the 60 ms a cell waits before it asks for its thumbnail, and
    /// returns the paint after the loader was asked.
    /// </summary>
    public static RecordingDrawingContext Settle(ThumbnailGrid grid, ThumbnailGridClock clock)
    {
        Paint(grid);
        clock.Advance(60);
        Paint(grid);
        return Paint(grid);
    }

    public static PixelBuffer Pixels(int width, int height) => PixelBuffer.Allocate(width, height, AssetPreview.Format);

    public static Task<ThumbnailResult> Loaded(int width, int height) =>
        Task.FromResult(new ThumbnailResult { Pixels = Pixels(width, height) });

    public static Task<ThumbnailResult> Failed(string reason) => Task.FromResult(new ThumbnailResult { FailureReason = reason });
}

/// <summary>Pins the clock a grid reads to decide that a cell has stayed realised long enough to ask for its thumbnail.</summary>
internal sealed class ThumbnailGridClock : IDisposable
{
    private long _now = 100_000;

    public ThumbnailGridClock() => ThumbnailGrid.ClockForTests = () => _now;

    public void Advance(long ms) => _now += ms;

    public void Dispose() => ThumbnailGrid.ClockForTests = null;
}

/// <summary>A thumbnail loader that records what it was asked for; a request stays pending unless <see cref="Result"/> answers it.</summary>
internal sealed class RecordingThumbnailLoader
{
    public List<(int Index, int Size, CancellationToken Token)> Calls { get; } = [];

    public Func<int, Task<ThumbnailResult>> Result { get; set; } = _ => new TaskCompletionSource<ThumbnailResult>().Task;

    public Task<ThumbnailResult> Load(int index, int size, CancellationToken token)
    {
        Calls.Add((index, size, token));
        return Result(index);
    }
}
