namespace Darkraise.Win32UI.Tests;

using Darkraise.Assets;
using Darkraise.Imaging.Pixels;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.ThumbnailGridTestSupport;

[Collection("ThemeManager")]
public sealed class ThumbnailGridThumbnailTests : IDisposable
{
    private readonly ThumbnailGridClock _clock = new();

    public ThumbnailGridThumbnailTests() => ThemeManager.Initialize();

    public void Dispose() => _clock.Dispose();

    private static Task<ThumbnailResult> Pending() => new TaskCompletionSource<ThumbnailResult>().Task;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Disposal_ReleasesUndrainedResults_AndRacingPublication(bool pause)
    {
        using var posting = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var queued = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        var late = new TaskCompletionSource<ThumbnailResult>();
        var loader = new RecordingThumbnailLoader { Result = _ => late.Task };
        using var grid = GridWith(loader, 1);
        grid.PostForTest = callback =>
        {
            posting.Set();
            if (pause && !release.Wait(TimeSpan.FromSeconds(5)))
                throw new TimeoutException();
            queued.Enqueue(callback);
        };
        Settle(grid, _clock);
        var pixels = Pixels(64, 64);
        var completion = Task.Run(() => late.SetResult(new ThumbnailResult { Pixels = pixels }));
        try
        {
            Assert.True(posting.Wait(TimeSpan.FromSeconds(5)));
            if (!pause)
                await completion.WaitAsync(TimeSpan.FromSeconds(5));
            grid.Dispose();
        }
        finally
        {
            release.Set();
        }
        await completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Throws<ObjectDisposedException>(() => pixels.Width);
        while (queued.TryDequeue(out var callback))
            callback();
        Assert.Equal(0, grid.ThumbnailCacheBytes);
    }

    [Fact]
    public void Disposal_DetachesTheGridFromAnUndrainedCallback()
    {
        var queued = new Queue<Action>();
        var weak = QueueAndDispose(queued);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(weak.IsAlive);
        GC.KeepAlive(queued);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private WeakReference QueueAndDispose(Queue<Action> queued)
    {
        var late = new TaskCompletionSource<ThumbnailResult>();
        var loader = new RecordingThumbnailLoader { Result = _ => late.Task };
        var grid = GridWith(loader, 1);
        grid.PostForTest = queued.Enqueue;
        Settle(grid, _clock);
        late.SetResult(new ThumbnailResult { Pixels = Pixels(64, 64) });
        grid.Dispose();
        return new WeakReference(grid);
    }

    [Fact]
    public void CacheBudget_RejectsExcessPixels_AndChangingItReloadsCells()
    {
        var loader = new RecordingThumbnailLoader { Result = _ => Loaded(64, 64) };
        using var grid = GridWith(loader, 3);
        Assert.Equal(256L * 1024 * 1024, grid.ThumbnailCacheBudgetBytes);
        grid.ThumbnailCacheBudgetBytes = 64 * 64 * 4;
        Settle(grid, _clock);
        Assert.Equal(64 * 64 * 4, grid.ThumbnailCacheBytes);
        Assert.Single(Enumerable.Range(0, 3), i => grid.ThumbnailPixelsForTest(i) is not null);
        grid.ThumbnailCacheBudgetBytes *= 3;
        Settle(grid, _clock);
        Assert.Equal(3 * 64 * 64 * 4, grid.ThumbnailCacheBytes);
        grid.ItemCount = 0;
        Assert.Equal(0, grid.ThumbnailCacheBytes);
        grid.ItemCount = 3;
        grid.ThumbnailCacheBudgetBytes = 0;
        Settle(grid, _clock);
        Assert.Equal(0, grid.ThumbnailCacheBytes);
        Assert.Throws<ArgumentOutOfRangeException>(() => grid.ThumbnailCacheBudgetBytes = -1);
    }

    [Fact]
    public void CacheBudget_AppliesToLateResults_AndDisposesRejectedPixels()
    {
        var late = new TaskCompletionSource<ThumbnailResult>();
        var loader = new RecordingThumbnailLoader { Result = _ => late.Task };
        using var grid = GridWith(loader, 1);
        grid.ThumbnailCacheBudgetBytes = 32 * 32 * 4;
        Settle(grid, _clock);
        var pixels = Pixels(64, 64);
        late.SetResult(new ThumbnailResult { Pixels = pixels });
        Assert.Equal(0, grid.ThumbnailCacheBytes);
        Assert.Throws<ObjectDisposedException>(() => pixels.Width);
    }

    private static ThumbnailGrid GridWith(RecordingThumbnailLoader loader, int count, int size = 64)
    {
        var grid = MakeGrid(count, size: size);
        grid.ThumbnailLoader = loader.Load;
        return grid;
    }

    [Fact]
    public void ACell_AsksForItsThumbnailOnce_AfterItHasStayedRealisedFor60Milliseconds()
    {
        var loader = new RecordingThumbnailLoader();
        var grid = GridWith(loader, 150_000);

        Paint(grid);
        _clock.Advance(59);
        Paint(grid);
        Assert.Empty(loader.Calls);

        _clock.Advance(1);
        Paint(grid);
        Assert.Equal(Enumerable.Range(0, 25), loader.Calls.Select(c => c.Index)); // rows 0 to 3, then row 4 kept ready
        Assert.All(loader.Calls, c => Assert.Equal(64, c.Size));

        _clock.Advance(1000);
        Paint(grid);
        Assert.Equal(25, loader.Calls.Count);
    }

    [Fact]
    public void AGridThatIsNotRepainted_AsksOnAFrameTick()
    {
        var loader = new RecordingThumbnailLoader();
        var grid = GridWith(loader, 10);
        Paint(grid);

        _clock.Advance(60);
        ((IFrameTickable)grid).OnFrameTick(16f);

        Assert.Equal(Enumerable.Range(0, 10), loader.Calls.Select(c => c.Index));
    }

    [Fact]
    public void ScrollingPast_AsksForNothing_AndLeaving_CancelsWhatWasAsked()
    {
        var loader = new RecordingThumbnailLoader();
        var grid = GridWith(loader, 150_000);

        Paint(grid); // rows 0 to 4
        _clock.Advance(30);
        grid.SnapScrollForTest(98_004); // rows 999 to 1004: items 4995 to 5024
        Paint(grid);
        _clock.Advance(30);
        Paint(grid);
        Assert.Empty(loader.Calls); // the first rows left before their 60 ms, the new ones have had 30

        _clock.Advance(30);
        Paint(grid);
        Assert.Equal(Enumerable.Range(5000, 20), loader.Calls.Take(20).Select(c => c.Index)); // the visible rows first
        Assert.Equal(
            Enumerable.Range(4995, 5).Concat(Enumerable.Range(5020, 5)),
            loader.Calls.Skip(20).Select(c => c.Index).Order()
        );
        Assert.All(loader.Calls, c => Assert.False(c.Token.IsCancellationRequested));

        grid.SnapScrollForTest(0);
        Paint(grid);
        Assert.All(loader.Calls, c => Assert.True(c.Token.IsCancellationRequested));
    }

    [Theory]
    [InlineData(64, 64, 9f, 8f, 64f, 64f)] // fills the well of item 0, which is at (9, 8) and 64 square
    [InlineData(128, 64, 9f, 24f, 64f, 32f)] // scaled down to the width, centred vertically
    [InlineData(2, 1, 40f, 39.5f, 2f, 1f)] // never scaled up
    [InlineData(10, 640, 40.5f, 8f, 1f, 64f)] // an extreme aspect keeps one pixel of width
    public void ALoadedImage_IsFittedInItsWell_AndNeverUpscaled(int width, int height, float x, float y, float w, float h)
    {
        var loader = new RecordingThumbnailLoader { Result = index => index == 0 ? Loaded(width, height) : Pending() };
        var grid = GridWith(loader, 10);

        var image = Assert.Single(Settle(grid, _clock).Images);

        Assert.Equal((x, y, w, h), (image.DestX, image.DestY, image.DestW, image.DestH));
        Assert.Equal((width, height), (image.PixelWidth, image.PixelHeight));
    }

    [Fact]
    public void AListRow_FitsTheImageInItsSmallWell()
    {
        // The row is at (2, 2) and 32 high; its well is 28 square at (10, 4).
        var loader = new RecordingThumbnailLoader { Result = index => index == 0 ? Loaded(128, 64) : Pending() };
        var grid = MakeGrid(5, view: ThumbnailGridView.List);
        grid.ThumbnailLoader = loader.Load;

        var image = Assert.Single(Settle(grid, _clock).Images);

        Assert.Equal((10f, 11f, 28f, 14f), (image.DestX, image.DestY, image.DestW, image.DestH));
    }

    [Fact]
    public void TheControl_KeepsTheRowsWithoutTheirPadding_AndDisposesTheBuffer()
    {
        byte[] source = [1, 2, 3, 4, 5, 6, 7, 8, 99, 99, 99, 99, 11, 12, 13, 14, 15, 16, 17, 18, 99, 99, 99, 99];
        var buffer = PixelBuffer.Wrap(source, 2, 2, AssetPreview.Format, stride: 12);
        var loader = new RecordingThumbnailLoader
        {
            Result = index => index == 0 ? Task.FromResult(new ThumbnailResult { Pixels = buffer }) : Pending(),
        };
        var grid = GridWith(loader, 10);

        Settle(grid, _clock);

        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 11, 12, 13, 14, 15, 16, 17, 18 }, grid.ThumbnailPixelsForTest(0));
        Assert.Throws<ObjectDisposedException>(() => buffer.Width);
    }

    [Fact]
    public void AResultForACellThatLeft_IsDisposed_AndNotShown()
    {
        var late = new TaskCompletionSource<ThumbnailResult>();
        var loader = new RecordingThumbnailLoader { Result = index => index == 0 ? late.Task : Pending() };
        var grid = GridWith(loader, 150_000);
        Settle(grid, _clock);
        grid.SnapScrollForTest(98_004);
        Paint(grid);

        var buffer = Pixels(64, 64);
        late.SetResult(new ThumbnailResult { Pixels = buffer });

        Assert.Throws<ObjectDisposedException>(() => buffer.Width);
        grid.SnapScrollForTest(0);
        Assert.Empty(Paint(grid).Images);
        Assert.Null(grid.ThumbnailPixelsForTest(0));
    }

    [Fact]
    public void AResultOfARequestTheSizeChangeReplaced_IsDisposed_AndTheNewOneIsShown()
    {
        var first = new TaskCompletionSource<ThumbnailResult>();
        var second = new TaskCompletionSource<ThumbnailResult>();
        var loader = new RecordingThumbnailLoader();
        loader.Result = _ => loader.Calls.Count == 1 ? first.Task : second.Task;
        var grid = GridWith(loader, 1);
        Settle(grid, _clock);
        grid.ThumbnailSize = 128;
        Settle(grid, _clock);
        Assert.Equal([64, 128], loader.Calls.Select(c => c.Size));

        second.SetResult(new ThumbnailResult { Pixels = Pixels(128, 128) });
        var stale = Pixels(64, 64);
        first.SetResult(new ThumbnailResult { Pixels = stale });

        Assert.Throws<ObjectDisposedException>(() => stale.Width);
        var image = Assert.Single(Paint(grid).Images);
        Assert.Equal((128, 128), (image.PixelWidth, image.PixelHeight));
    }

    public static TheoryData<string, string?> Failures =>
        new()
        {
            { "throw", "disk gone" },
            { "fault", "decode failed" },
            { "result", "not an image" },
            { "format", null },
            { "cancel", null }, // the loader gave up by itself: the control did not cancel the request
        };

    [Theory]
    [MemberData(nameof(Failures))]
    public void AFailedLoad_ShowsTheGlyphInTheWell_AndItsReasonInTheTooltip(string kind, string? reason)
    {
        var gray = PixelBuffer.Allocate(4, 4, PixelFormat.Gray8);
        var loader = new RecordingThumbnailLoader
        {
            Result = index =>
                index != 0
                    ? Pending()
                    : kind switch
                    {
                        "throw" => throw new IOException("disk gone"),
                        "fault" => Task.FromException<ThumbnailResult>(new InvalidDataException("decode failed")),
                        "result" => Failed("not an image"),
                        "cancel" => Task.FromCanceled<ThumbnailResult>(new CancellationToken(canceled: true)),
                        _ => Task.FromResult(new ThumbnailResult { Pixels = gray }),
                    },
        };
        var grid = GridWith(loader, 10);
        Hover(grid, 0); // the pointer is already there when the load fails

        var ctx = Settle(grid, _clock);

        Assert.Empty(ctx.Images);
        var glyph = Assert.Single(ctx.Rects, r => r.Op == "StrokePath" && r.Color == ThemeManager.Current.ForegroundMuted);
        Assert.True(
            glyph.X >= 9 && glyph.Y >= 8 && glyph.X + glyph.W <= 73 && glyph.Y + glyph.H <= 72,
            $"the glyph at ({glyph.X}, {glyph.Y}, {glyph.W}, {glyph.H}) is outside the well"
        );
        string tooltip = grid.ItemTooltipForTest?.Text ?? "";
        if (reason is not null)
        {
            Assert.Equal($"item 0\n{reason}", tooltip);
        }
        else
        {
            Assert.StartsWith("item 0\n", tooltip);
            Assert.True(tooltip.Length > "item 0\n".Length, "the control needs a reason of its own");
            if (kind == "format")
                Assert.Throws<ObjectDisposedException>(() => gray.Width);
        }
    }

    [Fact]
    public void ChangingTheThumbnailSize_AsksAgainAtTheNewSize_WhileTheOldImageStays()
    {
        var loader = new RecordingThumbnailLoader { Result = _ => Loaded(64, 64) };
        var grid = GridWith(loader, 10);
        Settle(grid, _clock);
        Assert.Equal(10, loader.Calls.Count);

        // At 128 the tiles are 158 high in 2 columns: rows 0 and 1 are visible and row 2 is kept ready.
        grid.ThumbnailSize = 128;
        var ctx = Paint(grid);

        Assert.Equal(10, loader.Calls.Count);
        Assert.Equal(4, ctx.Images.Count);
        Assert.All(ctx.Images, image => Assert.Equal((64f, 64f), (image.DestW, image.DestH)));

        _clock.Advance(60);
        Paint(grid);
        Assert.Equal(Enumerable.Range(0, 6).Select(i => (i, 128)), loader.Calls.Skip(10).Select(c => (c.Index, c.Size)));
    }

    [Fact]
    public void ChangingTheThumbnailSize_CancelsTheRequestsInFlight()
    {
        var loader = new RecordingThumbnailLoader();
        var grid = GridWith(loader, 10);
        Settle(grid, _clock);
        Assert.Equal(10, loader.Calls.Count);

        grid.ThumbnailSize = 128;

        Assert.All(loader.Calls, c => Assert.True(c.Token.IsCancellationRequested));
    }

    [Theory]
    [InlineData(ThumbnailGridView.Grid, 32, 64)]
    [InlineData(ThumbnailGridView.Grid, 64, 64)]
    [InlineData(ThumbnailGridView.Grid, 65, 128)]
    [InlineData(ThumbnailGridView.Grid, 129, 256)]
    [InlineData(ThumbnailGridView.Grid, 300, 512)]
    [InlineData(ThumbnailGridView.Grid, 512, 512)]
    [InlineData(ThumbnailGridView.List, 64, 64)] // the list asks for what the grid would, so switching the view asks for nothing new
    [InlineData(ThumbnailGridView.List, 256, 256)]
    public void TheRequestedSize_IsTheSmallestStepThatCoversTheThumbnailSize(ThumbnailGridView view, int size, int want)
    {
        var loader = new RecordingThumbnailLoader();
        var grid = MakeGrid(1, size: size, view: view);
        grid.ThumbnailLoader = loader.Load;

        Settle(grid, _clock);

        Assert.Equal(want, Assert.Single(loader.Calls).Size);
    }

    [Fact]
    public void Reload_ReleasesTheCells_SoEachAsksForItsLabelAndThumbnailAgain()
    {
        string prefix = "old";
        var loader = new RecordingThumbnailLoader();
        var grid = GridWith(loader, 3);
        grid.ItemLabel = index => $"{prefix} {index}";
        Settle(grid, _clock);

        prefix = "new";
        grid.Reload();

        Assert.All(loader.Calls, c => Assert.True(c.Token.IsCancellationRequested));
        Assert.Equal(["new 0", "new 1", "new 2"], Settle(grid, _clock).Texts.Select(t => t.Text));
        Assert.Equal([0, 1, 2, 0, 1, 2], loader.Calls.Select(c => c.Index));
    }

    [Fact]
    public void RefreshText_ReadsEachCellsLabelAndDetailAgain_AndKeepsItsThumbnail()
    {
        string detail = "old";
        var loader = new RecordingThumbnailLoader();
        var grid = GridWith(loader, 2);
        grid.View = ThumbnailGridView.List;
        grid.ItemDetail = index => $"{detail} {index}";
        Settle(grid, _clock);

        detail = "new";
        int before = grid.InvalidateCountForTest;
        grid.RefreshText();

        Assert.True(grid.InvalidateCountForTest > before);
        Assert.All(loader.Calls, c => Assert.False(c.Token.IsCancellationRequested));
        Assert.Contains("new 1", Settle(grid, _clock).Texts.Select(t => t.Text));
        Assert.Equal([0, 1], loader.Calls.Select(c => c.Index));
    }

    [Fact]
    public void WithoutALoader_EveryWellStaysEmpty()
    {
        var grid = MakeGrid(10);

        var ctx = Settle(grid, _clock);

        Assert.Equal(
            10,
            ctx.Rects.Count(r => r is { Op: "FillRoundedRect", W: 64f, H: 64f } && r.Color == ThemeManager.Current.Surface2)
        );
        Assert.Empty(ctx.Images);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void AnItemWithAGlyph_ShowsItInItsWell_AndIsNeverAskedForAThumbnail()
    {
        var loader = new RecordingThumbnailLoader();
        var grid = GridWith(loader, 10);
        grid.ItemGlyph = index => index % 2 == 1 ? IconKind.Box : null;
        Hover(grid, 1);

        var ctx = Settle(grid, _clock);

        Assert.Equal([0, 2, 4, 6, 8], loader.Calls.Select(c => c.Index));
        var glyphs = ctx.Rects.Where(r => r.Op == "StrokePath" && r.Color == ThemeManager.Current.ForegroundMuted).ToList();
        Assert.Equal(5, glyphs.Count);
        for (int n = 0; n < glyphs.Count; n++)
        {
            var tile = grid.ItemRectForTest(2 * n + 1);
            var glyph = glyphs[n];
            Assert.True(
                glyph.X >= tile.X && glyph.Y >= tile.Y && glyph.X + glyph.W <= tile.Right && glyph.Y + glyph.H <= tile.Y + 68,
                $"the glyph at ({glyph.X}, {glyph.Y}, {glyph.W}, {glyph.H}) is outside the well of item {2 * n + 1}"
            );
        }
        Assert.Equal("item 1", grid.ItemTooltipForTest?.Text); // a glyph is not a failure: the tooltip gives no reason

        grid.ThumbnailSize = 128;
        Settle(grid, _clock);

        Assert.DoesNotContain(loader.Calls, c => c.Index % 2 == 1);
    }

    [Theory]
    [InlineData(ThumbnailGridView.Grid)]
    [InlineData(ThumbnailGridView.List)]
    public void TheGlyphDrawn_IsTheOneTheItemNames(ThumbnailGridView view)
    {
        IReadOnlyList<(float X, float Y)> Drawn(IconKind kind)
        {
            var grid = MakeGrid(1, view: view);
            grid.ItemGlyph = _ => kind;
            return Assert.Single(Settle(grid, _clock).PathPoints);
        }

        Assert.NotEqual(Drawn(IconKind.Box), Drawn(IconKind.Music));
    }

    [Fact]
    public void Disposing_CancelsTheRequestsInFlight_AndDisposesAResultThatArrivesLater()
    {
        var late = new TaskCompletionSource<ThumbnailResult>();
        var loader = new RecordingThumbnailLoader { Result = _ => late.Task };
        var grid = GridWith(loader, 1);
        Settle(grid, _clock);

        grid.Dispose();
        var buffer = Pixels(64, 64);
        late.SetResult(new ThumbnailResult { Pixels = buffer });

        Assert.True(Assert.Single(loader.Calls).Token.IsCancellationRequested);
        Assert.Throws<ObjectDisposedException>(() => buffer.Width);
    }
}
