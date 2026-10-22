using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

// v0.38 spec §3.5: a develop tile render takes its render's token, and the coarse build stops only when no
// live render still wants it.
public sealed class DevelopProviderCancellationTests
{
    private const int S = TileFormat.TileSize;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static readonly DevelopParameters Colour = DevelopParameters.Defaults with
    {
        Tone = new ToneSettings { ExposureEv = 0.3 },
    };

    internal static readonly DevelopParameters Spatial = Colour with
    {
        Presence = new PresenceSettings { Clarity = 30 },
        Detail = new DetailSettings { NoiseReduction = new NoiseReductionSettings { Luminance = 30 } },
    };

    internal static DevelopParameters Look(string name) =>
        name switch
        {
            "colour" => Colour,
            "spatial" => Spatial,
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "no such look"),
        };

    internal static DevelopCompositeProvider ProviderOver(DevelopTestHarness h, PlanePool pool) =>
        new(h.BaseSurface, h.Store, Matrix3.SRgbToXyz, pool: pool);

    internal static byte[] Render(DevelopCompositeProvider provider, DocumentRevision revision, CancellationToken ct)
    {
        var dst = new byte[S * S * 4];
        Assert.True(provider.TryRenderLevelTile(revision, 0, new TileIndex(0, 0), dst, ct));
        return dst;
    }

    [Theory]
    [InlineData("colour")]
    [InlineData("spatial")]
    public void ARenderCancelledBeforeItStarts_ThrowsAndDoesNoWork(string look)
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        var pool = new PlanePool();
        using var provider = ProviderOver(h, pool);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => Render(provider, h.RevisionWithDevelop(Look(look)), cancelled.Token));
        Assert.Equal(0, provider.CompileCount);
        Assert.Equal(0, provider.CoarseBuildCount);
        Assert.Equal(0, pool.Outstanding);
    }

    [Theory]
    [InlineData("colour")]
    [InlineData("spatial")]
    public void ALiveToken_RendersWhatTheDefaultTokenRenders(string look)
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        var revision = h.RevisionWithDevelop(Look(look));
        using var withToken = ProviderOver(h, new PlanePool());
        using var withoutToken = ProviderOver(h, new PlanePool());
        var dst = new byte[S * S * 4];
        Assert.True(withoutToken.TryRenderLevelTile(revision, 0, new TileIndex(0, 0), dst));

        Assert.Equal(dst, Render(withToken, revision, Ct));
    }

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    // Contrast is not in the coarse key, exposure is (CoarseKey.For).
    private static DevelopParameters SameKey => Spatial with { Tone = Spatial.Tone with { Contrast = 40 } };

    private static DevelopParameters OtherKey => Spatial with { Tone = Spatial.Tone with { ExposureEv = 1.0 } };

    [Fact]
    public void WhenEveryRenderIsCancelled_TheBuildStops_StoresNothing_AndTheNextRenderBuildsAfresh()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        var pool = new PlanePool();
        using var provider = ProviderOver(h, pool);
        var revision = h.RevisionWithDevelop(Spatial);
        using var cts = new CancellationTokenSource();
        int starts = 0;
        provider.CoarseBuildStartedForTests = () =>
        {
            starts++;
            cts.Cancel();
        };

        Assert.ThrowsAny<OperationCanceledException>(() => Render(provider, revision, cts.Token));
        Assert.Equal(1, starts);
        Assert.Equal(0, provider.CoarseBuildCount);
        Assert.Equal(0, provider.CoarseLiveForTests);
        Assert.Equal(0, pool.Outstanding);

        provider.CoarseBuildStartedForTests = null;
        var after = Render(provider, revision, Ct);
        Assert.Equal(1, provider.CoarseBuildCount);
        using var fresh = ProviderOver(h, new PlanePool());
        Assert.Equal(Render(fresh, revision, Ct), after);
    }

    [Fact]
    public void ABuildThatFails_LeavesNoRequestBehind_AndTheNextRenderBuildsAfresh()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        var pool = new PlanePool();
        using var provider = ProviderOver(h, pool);
        var revision = h.RevisionWithDevelop(Spatial);
        provider.CoarseBuildStartedForTests = () => throw new InvalidOperationException("build failed");

        Assert.ThrowsAny<Exception>(() => Render(provider, revision, Ct));
        Assert.Equal(0, provider.CoarseBuildCount);
        Assert.Equal(0, provider.CoarseLiveForTests);
        Assert.Equal(0, pool.Outstanding);

        provider.CoarseBuildStartedForTests = null;
        Render(provider, revision, Ct);
        Assert.Equal(1, provider.CoarseBuildCount);
    }

    [Fact]
    public void ABuildThatFinishesAfterItsLastRenderWasCancelled_IsStored()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        var pool = new PlanePool();
        using var provider = ProviderOver(h, pool);
        var revision = h.RevisionWithDevelop(Spatial);
        using var cts = new CancellationTokenSource();
        provider.CoarseBuildFinishedForTests = () => cts.Cancel();

        // The build completes; the tile render after it takes the cancelled token and throws.
        Assert.ThrowsAny<OperationCanceledException>(() => Render(provider, revision, cts.Token));
        Assert.Equal(1, provider.CoarseBuildCount);

        provider.CoarseBuildFinishedForTests = null;
        Render(provider, revision, Ct);
        Assert.Equal(1, provider.CoarseBuildCount);
        Assert.Equal(0, pool.Outstanding);
    }

    // The same-key drag: each frame cancels the last, and the coarse key does not change.
    [Fact]
    public async Task ACancelledRender_DoesNotStopABuildALaterRenderOfTheSameKeyWants()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        using var provider = ProviderOver(h, new PlanePool());
        using var first = new CancellationTokenSource();
        using var started = new ManualResetEventSlim();
        using var proceed = new ManualResetEventSlim();
        int starts = 0;
        provider.CoarseBuildStartedForTests = () =>
        {
            Interlocked.Increment(ref starts);
            started.Set();
            Assert.True(proceed.Wait(Bound));
        };
        try
        {
            var render1 = Task.Run(() => Render(provider, h.RevisionWithDevelop(Spatial), first.Token), Ct);
            Assert.True(started.Wait(Bound, Ct));
            var render2 = Task.Run(() => Render(provider, h.RevisionWithDevelop(SameKey), Ct), Ct);
            Assert.True(SpinWait.SpinUntil(() => provider.CoarseLiveForTests == 2, Bound));

            first.Cancel();
            proceed.Set();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => render1);
            await render2;
            Assert.Equal(1, starts);
            Assert.Equal(1, provider.CoarseBuildCount);
        }
        finally
        {
            proceed.Set();
        }
    }

    [Fact]
    public async Task ARenderCancelledWhileWaitingForTheGate_DoesNotBuild()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        using var provider = ProviderOver(h, new PlanePool());
        using var waiter = new CancellationTokenSource();
        using var started = new ManualResetEventSlim();
        using var proceed = new ManualResetEventSlim();
        int starts = 0;
        provider.CoarseBuildStartedForTests = () =>
        {
            if (Interlocked.Increment(ref starts) > 1)
                return;
            started.Set();
            Assert.True(proceed.Wait(Bound));
        };
        try
        {
            var render1 = Task.Run(() => Render(provider, h.RevisionWithDevelop(Spatial), Ct), Ct);
            Assert.True(started.Wait(Bound, Ct));
            var render2 = Task.Run(() => Render(provider, h.RevisionWithDevelop(OtherKey), waiter.Token), Ct);
            Assert.True(SpinWait.SpinUntil(() => provider.CoarseLiveForTests == 2, Bound));

            waiter.Cancel();
            proceed.Set();

            await render1;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => render2);
            Assert.Equal(1, starts);
            Assert.Equal(1, provider.CoarseBuildCount);
        }
        finally
        {
            proceed.Set();
        }
    }

    [Fact]
    public async Task ARenderCancelledBeforeItStarts_ReturnsWhileAnotherHoldsTheGate()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        using var provider = ProviderOver(h, new PlanePool());
        using var started = new ManualResetEventSlim();
        using var proceed = new ManualResetEventSlim();
        provider.CoarseBuildStartedForTests = () =>
        {
            started.Set();
            Assert.True(proceed.Wait(Bound));
        };
        try
        {
            var render1 = Task.Run(() => Render(provider, h.RevisionWithDevelop(Spatial), Ct), Ct);
            Assert.True(started.Wait(Bound, Ct));
            using var dead = new CancellationTokenSource();
            dead.Cancel();
            var render2 = Task.Run(() => Render(provider, h.RevisionWithDevelop(Spatial), dead.Token), Ct);

            var done = await Task.WhenAny(render2, Task.Delay(TimeSpan.FromSeconds(5), Ct));
            Assert.Same(render2, done);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => render2);

            proceed.Set();
            await render1;
        }
        finally
        {
            proceed.Set();
        }
    }
}
