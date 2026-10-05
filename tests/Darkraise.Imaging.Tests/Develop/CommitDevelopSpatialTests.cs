using Darkraise.Imaging.Develop;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class CommitDevelopSpatialTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DevelopParameters Everything =>
        DevelopParameters.Defaults with
        {
            Tone = new ToneSettings { ExposureEv = 0.3 },
            Presence = new PresenceSettings { Clarity = 40, Dehaze = 30 },
            Detail = new DetailSettings
            {
                Sharpening = new SharpeningSettings { Amount = 80, Masking = 10 },
                NoiseReduction = new NoiseReductionSettings { Luminance = 40, Color = 30 },
            },
        };

    [Fact]
    public async Task TheBake_IsThePreview_TileForTile()
    {
        using var h = DevelopTestHarness.TexturedDocument(900, 600);
        var tiles = new[] { new TileIndex(0, 0), new TileIndex(1, 0), new TileIndex(2, 1) };

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(Everything, Ct);
        var previews = tiles.Select(t => DevelopTestHarness.PreviewTileOf(h.Document, t)).ToArray();
        var result = await session.CommitAsync(Ct);

        Assert.True(result.Succeeded, result.Failure?.Message ?? "the develop commit failed");
        for (int i = 0; i < tiles.Length; i++)
            Assert.Equal(previews[i], DevelopTestHarness.SampleBaseTileOf(h.Document, tiles[i]));
    }

    [Fact]
    public async Task ABakeOnOneEngineWorker_Completes()
    {
        using var h = DevelopTestHarness.TexturedDocument(520, 520, workerThreads: 1);

        var result = await h.CommitDevelopAsync(Everything)
            .WaitAsync(TimeSpan.FromSeconds(120), Ct);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Bands_AreKeptInOrder_AfterTheyAreDeveloped_WithProgressRisingToOne()
    {
        var kept = new List<TileIndex>();
        var progress = new List<double>();

        CommitDevelopCommand.DevelopInBands(
            3,
            4,
            16,
            (index, tile) => tile.AsSpan().Fill((byte)(index.Y * 3 + index.X + 1)),
            (index, tile) =>
            {
                Assert.All(tile, v => Assert.Equal((byte)(index.Y * 3 + index.X + 1), v));
                kept.Add(index);
            },
            progress.Add,
            Ct
        );

        Assert.Equal(Enumerable.Range(0, 12).Select(i => new TileIndex(i % 3, i / 3)), kept);
        Assert.Equal(12, progress.Count);
        Assert.True(progress.Zip(progress.Skip(1)).All(p => p.Second > p.First));
        Assert.Equal(1.0, progress[^1]);
    }

    [Fact]
    public void AnEngineFailureInATile_ComesOutUnwrapped()
    {
        Assert.Throws<ScratchStorageException>(() =>
            CommitDevelopCommand.DevelopInBands(
                3,
                2,
                16,
                (index, _) =>
                {
                    if (index == new TileIndex(1, 0))
                        throw new ScratchStorageException("spill read failed");
                },
                (_, _) => { },
                null,
                Ct
            )
        );
    }

    [Fact]
    public void Cancelling_StopsBeforeTheNextBand()
    {
        using var cts = new CancellationTokenSource();
        var developed = new List<TileIndex>();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            CommitDevelopCommand.DevelopInBands(
                3,
                4,
                16,
                (index, _) =>
                {
                    lock (developed)
                        developed.Add(index);
                    cts.Cancel();
                },
                (_, _) => { },
                null,
                cts.Token
            )
        );

        Assert.All(developed, index => Assert.Equal(0, index.Y));
    }
}
