using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Scheduling;

file sealed class FillTileCommand(byte value) : DocumentCommand
{
    public override string DisplayName => "Fill Tile";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        using var writer = ctx.OpenWriter(node.Surface);
        writer.GetTileSpan(new TileIndex(0, 0)).Fill(value);
        var surface = writer.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(0, 0, 256, 256));
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(surface, node.Offset)));
    }
}

// The worker pool drops an entry whose own token is cancelled without running it, so work that completes a task from
// inside its job must still get there: a caller that cancels while every worker is busy sees the task end, and the
// document stays usable and can be closed.
public sealed class QueuedCancellationTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-imaging-queued-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Output => Path.Combine(_folder, "output");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("execute")]
    [InlineData("undo")]
    [InlineData("redo")]
    [InlineData("jump")]
    [InlineData("preview")]
    [InlineData("save")]
    [InlineData("recovery snapshot")]
    [InlineData("host snapshot")]
    public async Task Cancelled_while_queued_it_ends_cancelled_and_the_document_closes(string operation)
    {
        // Disposed only once the document has closed: disposing first would wait for ever on a document that cannot.
        var engine = NewEngine();
        var doc = await OpenEditedAsync(engine);
        var before = doc.CurrentRevision;
        using var cancellation = new CancellationTokenSource();
        Task queued;
        using (new HeldWorkers(engine))
        {
            queued = Start(operation, engine, doc, cancellation.Token);
            Assert.False(queued.IsCompleted);
            await cancellation.CancelAsync();
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued.WaitAsync(HangGuard.Timeout, Ct));

        Assert.Same(before, doc.CurrentRevision);
        Assert.False(Path.Exists(Output));
        var next = await doc.ExecuteAsync(new FillTileCommand(3), ct: Ct).WaitAsync(HangGuard.Timeout, Ct);
        Assert.True(next.Succeeded);
        await engine.Documents.CloseAsync(doc.Id).WaitAsync(HangGuard.Timeout, Ct);
        Assert.Equal(0, engine.Store.Pool.ResidentBytes);
        await engine.DisposeAsync();
    }

    [Theory]
    [InlineData("execute")]
    [InlineData("undo")]
    [InlineData("preview")]
    [InlineData("save")]
    [InlineData("recovery snapshot")]
    [InlineData("host snapshot")]
    public async Task Given_a_cancelled_token_it_ends_cancelled(string operation)
    {
        await using var engine = NewEngine();
        var doc = await OpenEditedAsync(engine);

        var started = Start(operation, engine, doc, new CancellationToken(canceled: true));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => started.WaitAsync(HangGuard.Timeout, Ct));
        Assert.False(Path.Exists(Output));
    }

    private Task Start(string operation, EngineRuntime engine, Document doc, CancellationToken ct) =>
        operation switch
        {
            "execute" => doc.ExecuteAsync(new FillTileCommand(2), ct: ct),
            "undo" => doc.History.UndoAsync(ct),
            "redo" => doc.History.RedoAsync(ct),
            "jump" => doc.History.JumpToAsync(doc.History.Snapshot.Entries[0].Id, ct),
            "preview" => doc.PreviewInteractiveAsync(new FillTileCommand(2), doc.CurrentRevision, ct),
            "save" => engine.Documents.SaveAsync(doc, Output, ct: ct),
            "recovery snapshot" => engine.Recovery.SnapshotNowAsync(doc.Id, ct),
            "host snapshot" => engine.Recovery.WriteSnapshotAsync(doc.Id, Output, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

    private EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = Path.Combine(_folder, "recovery") },
            }
        );

    // One edit done and one undone, so there is a step to take either way.
    private static async Task<Document> OpenEditedAsync(EngineRuntime engine)
    {
        var doc = await engine.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        await doc.ExecuteAsync(new FillTileCommand(1), ct: Ct);
        await doc.ExecuteAsync(new FillTileCommand(2), ct: Ct);
        await doc.History.UndoAsync(Ct);
        return doc;
    }
}
