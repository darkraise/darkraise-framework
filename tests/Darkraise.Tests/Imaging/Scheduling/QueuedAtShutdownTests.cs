using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Scheduling;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Scheduling;

file sealed class FillTileCommand(byte value, Action? beforeFill = null) : DocumentCommand
{
    public override string DisplayName => "Fill Tile";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        beforeFill?.Invoke();
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        using var writer = ctx.OpenWriter(node.Surface);
        writer.GetTileSpan(new TileIndex(0, 0)).Fill(value);
        var surface = writer.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(0, 0, 256, 256));
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(surface, node.Offset)));
    }
}

// Work that has not started when its document closes or its engine is disposed can no longer run. Whoever awaits it is
// told so, and no worker is lost to it.
public sealed class QueuedAtShutdownTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-imaging-shutdown-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Output => Path.Combine(_folder, "output");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task A_save_queued_when_its_document_closes_fails_and_gives_its_worker_back()
    {
        var engine = NewEngine(workers: 1);
        var doc = await OpenEditedAsync(engine);
        Task save;
        using (new HeldWorkers(engine))
        {
            save = engine.Documents.SaveAsync(doc, Output, ct: Ct);
            await engine.Documents.CloseAsync(doc.Id).WaitAsync(HangGuard.Timeout, Ct);
        }

        await Assert.ThrowsAsync<ObjectDisposedException>(() => save.WaitAsync(HangGuard.Timeout, Ct));

        Assert.False(File.Exists(Output));
        Assert.Equal(0, engine.Store.Pool.ResidentBytes);
        await OpenEditedAsync(engine).WaitAsync(HangGuard.Timeout, Ct); // the engine's only worker still works
        await engine.DisposeAsync();
    }

    [Theory]
    [InlineData("save")]
    [InlineData("recovery snapshot")]
    [InlineData("host snapshot")]
    [InlineData("scan")]
    public async Task Work_queued_when_the_engine_is_disposed_fails(string operation)
    {
        var engine = NewEngine(workers: 2);
        var doc = await OpenEditedAsync(engine);
        Task dispose;
        using (new HeldWorkers(engine))
        {
            Task queued = operation switch
            {
                "save" => engine.Documents.SaveAsync(doc, Output, ct: Ct),
                "recovery snapshot" => engine.Recovery.SnapshotNowAsync(doc.Id, Ct),
                "host snapshot" => engine.Recovery.WriteSnapshotAsync(doc.Id, Output, Ct),
                "scan" => engine.Recovery.ScanAsync(Ct),
                _ => throw new ArgumentOutOfRangeException(nameof(operation)),
            };
            dispose = Task.Run(async () => await engine.DisposeAsync(), Ct);

            await Assert.ThrowsAsync<ObjectDisposedException>(() => queued.WaitAsync(HangGuard.Timeout, Ct));
        }

        await dispose.WaitAsync(HangGuard.Timeout, Ct);
        Assert.False(Path.Exists(Output));
    }

    [Fact]
    public async Task A_save_that_finishes_while_the_engine_is_disposed_succeeds()
    {
        var engine = NewEngine(workers: 2);
        var doc = await OpenEditedAsync(engine);
        using var writing = new ManualResetEventSlim();
        var options = new DfpSaveOptions
        {
            WriteFlattened = (_, _) =>
            {
                writing.Set();
                WaitForDispose(engine.Workers);
                return "fingerprint";
            },
        };
        var save = engine.Documents.SaveAsync(doc, Output, options, ct: Ct);
        Assert.True(writing.Wait(HangGuard.Timeout, Ct));

        await engine.DisposeAsync();

        await save.WaitAsync(HangGuard.Timeout, Ct);
        Assert.True(File.Exists(Output));
    }

    [Fact]
    public async Task A_stroke_with_input_queued_when_the_engine_is_disposed_can_still_be_disposed()
    {
        var engine = NewEngine(workers: 2);
        var doc = await OpenEditedAsync(engine);
        var stroke = doc.BeginBrushStroke(
            new BrushStrokeDescriptor
            {
                Tool = BrushToolKind.Brush,
                Target = new PaintTarget(doc.CurrentRevision.Root.Children[0].Id, PaintTargetKind.LayerPixels),
                Foreground = new ColorRgba(255, 0, 0, 255),
                Brush = new BrushParameters { DiameterPx = 60, Hardness = 1 },
            }
        );
        Task dispose;
        using (new HeldWorkers(engine))
        {
            stroke.Update(InteractiveInput.Stroke(new StrokePoint(new PointD(80, 80), 1f, PointerKind.Mouse, 0)));
            dispose = Task.Run(async () => await engine.DisposeAsync(), Ct);
            await Task.Run(stroke.Dispose, Ct).WaitAsync(HangGuard.Timeout, Ct);
        }
        await dispose.WaitAsync(HangGuard.Timeout, Ct);
    }

    [Theory]
    [InlineData("execute")]
    [InlineData("undo")]
    [InlineData("preview")]
    [InlineData("close")]
    public async Task An_operation_waiting_behind_a_close_fails(string operation)
    {
        await using var engine = NewEngine(workers: 2);
        var doc = await OpenEditedAsync(engine);
        var baseline = doc.CurrentRevision;
        using var release = new ManualResetEventSlim();
        var running = doc.ExecuteAsync(new FillTileCommand(3, () => release.Wait(CancellationToken.None)), ct: Ct);
        var close = engine.Documents.CloseAsync(doc.Id);

        Task waiting = operation switch
        {
            "execute" => doc.ExecuteAsync(new FillTileCommand(4), ct: Ct),
            "undo" => doc.History.UndoAsync(Ct),
            "preview" => doc.PreviewInteractiveAsync(new FillTileCommand(4), baseline, Ct),
            "close" => doc.CloseAsync(),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
        release.Set();

        Assert.True((await running.WaitAsync(HangGuard.Timeout, Ct)).Succeeded);
        await close.WaitAsync(HangGuard.Timeout, Ct);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => waiting.WaitAsync(HangGuard.Timeout, Ct));
        Assert.Equal(0, engine.Store.Pool.ResidentBytes);
    }

    [Fact]
    public async Task A_rollback_waiting_behind_a_close_has_nothing_left_to_do()
    {
        await using var engine = NewEngine(workers: 2);
        var doc = await OpenEditedAsync(engine);
        doc.BeginInteractive(new LayerOpacityScrubDescriptor(doc.CurrentRevision.Root.Children[0].Id));
        using var release = new ManualResetEventSlim();
        var running = doc.ExecuteAsync(new FillTileCommand(3, () => release.Wait(CancellationToken.None)), ct: Ct);
        var close = engine.Documents.CloseAsync(doc.Id);

        var rollback = doc.RollbackInteractiveAsync();
        release.Set();

        await running.WaitAsync(HangGuard.Timeout, Ct);
        await close.WaitAsync(HangGuard.Timeout, Ct);
        await rollback.WaitAsync(HangGuard.Timeout, Ct);
        Assert.Equal(0, engine.Store.Pool.ResidentBytes);
    }

    [Fact]
    public async Task A_sliced_job_unfinished_when_the_pool_is_disposed_is_abandoned()
    {
        var pool = new WorkerPool(threadCount: 1, ImagingProcess.DefaultApplicationName);
        var abandoned = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var started = new ManualResetEventSlim();
        pool.Enqueue(
            EngineJob.Sliced(
                JobLane.Background,
                _ =>
                {
                    started.Set();
                    WaitForDispose(pool);
                    return false;
                },
                abandoned.SetResult
            ),
            CancellationToken.None
        );
        Assert.True(started.Wait(HangGuard.Timeout, Ct));

        pool.Dispose();

        Assert.IsType<ObjectDisposedException>(await abandoned.Task.WaitAsync(HangGuard.Timeout, Ct));
    }

    private static void WaitForDispose(WorkerPool pool)
    {
        bool open = true;
        while (open)
        {
            try
            {
                pool.Enqueue(EngineJob.FromAction(JobLane.Interactive, _ => { }), CancellationToken.None);
                Thread.Sleep(1);
            }
            catch (ObjectDisposedException)
            {
                open = false;
            }
        }
    }

    private EngineRuntime NewEngine(int workers) =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = workers,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = Path.Combine(_folder, "recovery") },
            }
        );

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
        return doc;
    }
}
