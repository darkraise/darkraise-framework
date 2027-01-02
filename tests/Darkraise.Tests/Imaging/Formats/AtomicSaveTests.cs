using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// Fills a whole tile with a single byte and marks its canvas-space dirty rect (the default document's
// single background layer sits at Offset (0,0), so surface-local and canvas-space coincide) — a minimal
// edit that produces one undo entry, mirroring the history tests' helper.
file sealed class FillTileCommand(TileIndex tile, byte value) : DocumentCommand
{
    public override string DisplayName => "Fill Tile";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        using var w = ctx.OpenWriter(node.Surface);
        w.GetTileSpan(tile).Fill(value);
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(tile.X * 256, tile.Y * 256, 256, 256));
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset)));
    }
}

// Invokes the callback SYNCHRONOUSLY on the reporting thread — unlike System.Progress<T>, which marshals
// to a captured SynchronizationContext (absent under xUnit) and would run asynchronously. Running inline
// lets a test block the save's worker thread at a progress point to interleave an edit deterministically.
file sealed class InlineProgress(Action<OperationProgress> onReport) : IProgress<OperationProgress>
{
    public void Report(OperationProgress value) => onReport(value);
}

// Runs a continuation on the thread that completes the task before it: that thread queues it, whatever
// TaskCreationOptions.RunContinuationsAsynchronously says. So the continuation sees the state at the first
// instant any caller could.
file sealed class CompletingThreadScheduler : TaskScheduler
{
    protected override void QueueTask(Task task) => TryExecuteTask(task);

    protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;

    protected override IEnumerable<Task> GetScheduledTasks() => [];
}

// SaveAsync's atomic temp-then-rename path (doc 10 §Atomic & incremental save). Covers the happy path
// (valid .dfp, history marked clean, no stray temp file), a typed failure that leaves the
// previously-saved file byte-identical, and a write-time failure (via fault injection) that proves the
// temp file is cleaned up even when the failure happens before rename — the read-only case only exercises
// cleanup after rename fails, with the temp file already fully written and closed.
[Collection("VerificationHooks")]
public sealed class AtomicSaveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SaveAsync_WritesValidDfp_MarksHistoryClean()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(512, 512),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        try
        {
            var result = await engine.Documents.SaveAsync(doc, path, ct: Ct);
            Assert.True(File.Exists(path) && result.BytesWritten > 0);
            Assert.False(doc.History.IsDirty); // MarkSaved cleared the dirty flag
            Assert.Empty(Directory.GetFiles(Path.GetTempPath(), $"{Path.GetFileName(path)}.tmp-*")); // temp cleaned up
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Save_OnReadOnlyDestination_ThrowsTyped_LeavesOriginalIntact()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a Unix rename replaces a read-only destination");
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        await engine.Documents.SaveAsync(doc, path, ct: Ct);
        byte[] original = await File.ReadAllBytesAsync(path, Ct);
        try
        {
            File.SetAttributes(path, FileAttributes.ReadOnly);
            await Assert.ThrowsAsync<ReadOnlyDestinationException>(() => engine.Documents.SaveAsync(doc, path, ct: Ct));
            File.SetAttributes(path, FileAttributes.Normal);
            Assert.Equal(original, await File.ReadAllBytesAsync(path, Ct)); // untouched
            Assert.Empty(Directory.GetFiles(Path.GetTempPath(), $"{Path.GetFileName(path)}.tmp-*")); // temp cleaned up
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Save_OnInjectedWriteFault_ThrowsDiskFull_AndCleansUpTemp()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(128, 128),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        VerificationHooks.ResetForTests(
            new Dictionary<string, string?>
            {
                // Scoped to THIS engine: unscoped, any parallel save consumed the injection.
                ["DARKRAISE_IMAGING_FAULT"] = $"save.temp-write@{engine.SessionId}={IoErrors.DiskFullError}:1",
            }
        );
        try
        {
            await Assert.ThrowsAsync<DiskFullException>(() => engine.Documents.SaveAsync(doc, path, ct: Ct));
            Assert.False(File.Exists(path)); // no destination was ever created
            Assert.Empty(Directory.GetFiles(Path.GetTempPath(), $"{Path.GetFileName(path)}.tmp-*"));
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>());
            File.Delete(path);
        }
    }

    // The save pins one revision and writes it off the document queue. An edit that commits during the
    // write is NOT in the file, so the document must stay dirty. Deterministic: the InlineProgress fires
    // on the save's own worker thread at the first serialize checkpoint and blocks it until the edit
    // commits on the Refine lane, so MarkSaved runs with the cursor already advanced past the pinned
    // revision — the concurrent-edit interleaving, forced without timing. Pre-fix (MarkSaved keyed to the
    // live cursor) this reads clean, silently losing the edit; the assertion below is what discriminates.
    [Fact]
    public async Task SaveAsync_EditCommittedDuringWrite_LeavesDocumentDirty()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 4, Gpu = GpuMode.Off }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(512, 512),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct); // the state to save
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        int triggered = 0;
        var probe = new InlineProgress(_ =>
        {
            if (Interlocked.Exchange(ref triggered, 1) != 0)
                return;
            doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 2), ct: Ct).GetAwaiter().GetResult();
        });
        try
        {
            await engine.Documents.SaveAsync(doc, path, progress: probe, ct: Ct);
            Assert.Equal(1, triggered); // the interleaved edit actually ran
            Assert.True(File.Exists(path));
            Assert.True(doc.History.IsDirty); // the edit during the write is unsaved
        }
        finally
        {
            File.Delete(path);
        }
    }

    // The revision-keyed marker on the real save path: saving an EDITED (non-base) state marks that
    // entry clean, and undoing below it reads dirty again — the entry-match path the fresh-document test
    // above (base-anchor match) does not reach.
    [Fact]
    public async Task SaveAsync_ThenUndo_ReportsDirty()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(512, 512),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        try
        {
            await engine.Documents.SaveAsync(doc, path, ct: Ct);
            Assert.False(doc.History.IsDirty); // saved at the edited state
            Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
            Assert.True(doc.History.IsDirty); // undone below the saved marker
        }
        finally
        {
            File.Delete(path);
        }
    }

    // A host that awaits the save and closes the document gets every tile back: the save lets go of its revision
    // before it reports its end, however it ends.
    [Theory]
    [InlineData(TaskStatus.RanToCompletion)]
    [InlineData(TaskStatus.Faulted)]
    [InlineData(TaskStatus.Canceled)]
    public async Task SaveAsync_HoldsNoTilesOnceItHasEnded(TaskStatus ending)
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var pool = engine.Store.Pool;
        var doc = await engine.Documents.CreateAsync(
            new SizeI(512, 512),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        Assert.True(pool.ResidentBytes > 0);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        using var watched = new ManualResetEventSlim();
        var options = new DfpSaveOptions
        {
            WriteFlattened = (_, _) =>
            {
                watched.Wait(Ct);
                return ending switch
                {
                    TaskStatus.Faulted => throw new IOException("The disk is full."),
                    TaskStatus.Canceled => throw new OperationCanceledException(),
                    _ => null,
                };
            },
        };
        try
        {
            var save = engine.Documents.SaveAsync(doc, path, options, ct: Ct);
            var left = save.ContinueWith(
                _ =>
                {
                    engine.Documents.CloseAsync(doc.Id).GetAwaiter().GetResult();
                    return pool.ResidentBytes;
                },
                CancellationToken.None,
                TaskContinuationOptions.None,
                new CompletingThreadScheduler()
            );
            watched.Set();

            Assert.Equal(0, await left);
            Assert.Equal(ending, save.Status);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static Task<Document> NewDocument(EngineRuntime engine) =>
        engine.Documents.CreateAsync(
            new SizeI(512, 512),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        );

    [Fact]
    public async Task SaveAsync_WritesThroughTheTemporaryFile()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await NewDocument(engine);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 0x55), ct: Ct);
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-save-").FullName;
        string path = Path.Combine(dir, "a.dfp");
        int temporaries = 0;
        var progress = new InlineProgress(report =>
        {
            if (report.Phase == "Writing tiles")
                temporaries = Directory.GetFiles(dir, "a.dfp.tmp-*").Length;
        });

        var result = await engine.Documents.SaveAsync(doc, path, progress: progress, ct: Ct);

        Assert.Equal(1, temporaries);
        Assert.Equal([path], Directory.GetFiles(dir));
        Assert.Equal(new FileInfo(path).Length, result.BytesWritten);
    }

    [Fact]
    public async Task SaveAsync_CancelledWhileItWrites_LeavesTheFileSavedBefore()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await NewDocument(engine);
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-save-").FullName;
        string path = Path.Combine(dir, "a.dfp");
        await engine.Documents.SaveAsync(doc, path, ct: Ct);
        byte[] before = await File.ReadAllBytesAsync(path, Ct);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 0x55), ct: Ct);
        using var stop = new CancellationTokenSource();
        var progress = new InlineProgress(report =>
        {
            if (report.Phase == "Rendering preview")
                stop.Cancel();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            engine.Documents.SaveAsync(doc, path, progress: progress, ct: stop.Token)
        );

        Assert.Equal(before, await File.ReadAllBytesAsync(path, Ct));
        Assert.Equal([path], Directory.GetFiles(dir));
        Assert.True(doc.History.IsDirty);
    }
}
