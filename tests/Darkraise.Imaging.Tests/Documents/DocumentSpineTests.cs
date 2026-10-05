using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

file sealed class FillTileCommand(TileIndex tile, byte value) : DocumentCommand
{
    public override string DisplayName => "Fill Tile";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        ctx.EnsureUnlocked(node, LayerMutationKind.Pixels);
        using var w = ctx.OpenWriter(node.Surface);
        w.GetTileSpan(tile).Fill(value);
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(tile.X * 256, tile.Y * 256, 256, 256));
        return ctx.With(
            root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset))
        );
    }
}

file sealed class FailingCommand : DocumentCommand
{
    public override string DisplayName => "Failing";

    protected internal override DocumentRevision Apply(CommandContext ctx) =>
        throw new ScratchStorageException("scratch drive is full");
}

file sealed class ThrowingCommand : DocumentCommand
{
    public override string DisplayName => "Throwing";

    protected internal override DocumentRevision Apply(CommandContext ctx) =>
        throw new InvalidOperationException("boom");
}

file sealed class GatedCommand(
    ManualResetEventSlim started,
    ManualResetEventSlim release,
    TileIndex tile
) : DocumentCommand
{
    public override string DisplayName => "Gated";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        started.Set(); // command is now inside Apply, holding the write gate
        release.Wait(); // hold the gate until the test releases us
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        using var w = ctx.OpenWriter(node.Surface);
        w.GetTileSpan(tile).Fill(0x33);
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(tile.X * 256, tile.Y * 256, 256, 256));
        return ctx.With(
            root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset))
        );
    }
}

public sealed class DocumentSpineTests
{
    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    [Fact]
    public async Task CreateAsync_BuildsRevisionZero_AndEnumerates()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(2048, 2048),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(new SizeI(2048, 2048), doc.CurrentRevision.CanvasSize);
        Assert.Equal(TileFormat.Bgra8, doc.CurrentRevision.Format);
        var background = (RasterLayer)doc.CurrentRevision.Root.Children[0];
        Assert.True(background.Surface.TryGetUniform(new TileIndex(0, 0), out var v));
        Assert.Equal(0xFFFFFFFFul, v); // opaque white
        Assert.Single(engine.Documents.OpenDocuments);
    }

    [Fact]
    public async Task ExecuteAsync_PublishesRevision_RaisesChangedWithDirtyRegion()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(1024, 1024),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            TestContext.Current.CancellationToken
        );
        DocumentChangedEventArgs? seen = null;
        doc.Changed += (_, e) => seen = e;
        var result = await doc.ExecuteAsync(
            new FillTileCommand(new TileIndex(1, 1), 0x40),
            ct: TestContext.Current.CancellationToken
        );
        Assert.True(result.Succeeded);
        Assert.Equal(1, doc.CurrentRevision.Id.Value);
        Assert.NotNull(seen);
        Assert.Equal(new RectI(256, 256, 256, 256), seen!.DirtyRegion);
        var background = (RasterLayer)doc.CurrentRevision.Root.Children[0];
        using var lease = background.Surface.ReadTile(new TileIndex(1, 1));
        Assert.Equal(0x40, lease.Pixels[0]);
    }

    [Fact]
    public async Task FailingCommand_LeavesDocumentUnchanged_ReturnsTypedFailure()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(512, 512),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        var before = doc.CurrentRevision;
        var result = await doc.ExecuteAsync(
            new FailingCommand(),
            ct: TestContext.Current.CancellationToken
        );
        Assert.False(result.Succeeded);
        Assert.Equal(nameof(ScratchStorageException), result.Failure!.Code);
        Assert.Same(before, doc.CurrentRevision); // single-writer: no partial publish
    }

    [Fact]
    public async Task ConcurrentExecute_IsSerialized_RevisionsAreSequential()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(1024, 1024),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            TestContext.Current.CancellationToken
        );
        var a = doc.ExecuteAsync(
            new FillTileCommand(new TileIndex(0, 0), 1),
            ct: TestContext.Current.CancellationToken
        );
        var b = doc.ExecuteAsync(
            new FillTileCommand(new TileIndex(1, 0), 2),
            ct: TestContext.Current.CancellationToken
        );
        await Task.WhenAll(a, b);
        Assert.Equal(2, doc.CurrentRevision.Id.Value); // two commits, serialized
    }

    [Fact]
    public async Task UnexpectedThrow_SurfacesOnAwait_AndReleasesWriteGate()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(512, 512),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        // a non-ImagingException must surface on await, not hang:
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            doc.ExecuteAsync(new ThrowingCommand(), ct: TestContext.Current.CancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)
        );
        // gate must have been released — a follow-up command still works:
        var ok = await doc.ExecuteAsync(
                new FillTileCommand(new TileIndex(0, 0), 1),
                ct: TestContext.Current.CancellationToken
            )
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(ok.Succeeded);
    }

    [Fact]
    public async Task ThrowingChangedHandler_DoesNotBreakTheCommand()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(512, 512),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        doc.Changed += (_, _) => throw new InvalidOperationException("handler boom");
        var r = await doc.ExecuteAsync(
                new FillTileCommand(new TileIndex(0, 0), 1),
                ct: TestContext.Current.CancellationToken
            )
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(r.Succeeded); // handler throw swallowed, command still succeeds
        Assert.Equal(1, doc.CurrentRevision.Id.Value);
    }

    [Fact]
    public async Task CloseWhileCommandInFlight_DrainsWriteGate_NoObjectDisposed()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(1024, 1024),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            TestContext.Current.CancellationToken
        );
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();

        // Start a command that blocks inside Apply while holding the write gate.
        var task = doc.ExecuteAsync(
            new GatedCommand(started, release, new TileIndex(0, 0)),
            ct: TestContext.Current.CancellationToken
        );
        Assert.True(started.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)); // command holds the write gate

        // Close must drain: it acquires the write gate, so it cannot finish while the command holds it.
        var closeTask = engine.Documents.CloseAsync(doc.Id);

        release.Set(); // command completes → releases the gate → Close's drain proceeds

        var result = await task.WaitAsync(
            TimeSpan.FromSeconds(5),
            TestContext.Current.CancellationToken
        );
        Assert.True(result.Succeeded); // pre-fix: gate disposed under us → ObjectDisposedException
        await closeTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }
}
