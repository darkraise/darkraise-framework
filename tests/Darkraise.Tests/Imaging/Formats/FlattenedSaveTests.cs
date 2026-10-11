using System.IO.Compression;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Scheduling;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// Paints one whole tile of the background layer an opaque colour, so the flattened pixels are exact.
file sealed class PaintTileCommand(TileIndex tile, byte b, byte g, byte r) : DocumentCommand
{
    public override string DisplayName => "Paint Tile";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        using var w = ctx.OpenWriter(node.Surface);
        var span = w.GetTileSpan(tile);
        for (int o = 0; o < span.Length; o += 4)
        {
            span[o] = b;
            span[o + 1] = g;
            span[o + 2] = r;
            span[o + 3] = 0xFF;
        }
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(tile.X * 256, tile.Y * 256, 256, 256));
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset)));
    }
}

// A save that writes a flattened copy beside the .dfp (modder-adoption spec §3.2, D-MA10): the callback
// runs on the save's worker over the pinned revision, before the .dfp, and any failure on either write
// leaves the save point and the dirty flag where they were.
[Collection("VerificationHooks")]
public sealed class FlattenedSaveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine(int workers = 4) =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = workers, Gpu = GpuMode.Off });

    private static Task<Document> NewDocumentAsync(EngineRuntime engine) =>
        engine.Documents.CreateAsync(new SizeI(512, 256), 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.White, Ct);

    private static string TempDfp() => Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");

    private static byte[] PixelAt(FlattenedImage image, int x, int y) =>
        image.Rgba.AsSpan(((y * image.Size.Width) + x) * 4, 4).ToArray();

    private static DfpManifest ReadManifest(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        using var entry = zip.GetEntry("manifest.json")!.Open();
        return JsonSerializer.Deserialize(entry, DfpJsonContext.Default.DfpManifest)!;
    }

    private static string ReadManifestText(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        using var reader = new StreamReader(zip.GetEntry("manifest.json")!.Open());
        return reader.ReadToEnd();
    }

    private static DfpSaveOptions Writing(Func<FlattenedImage, CancellationToken, string?> write) =>
        new() { WriteFlattened = write };

    [Fact]
    public void SaveRefusedException_IsAnImagingException_CarryingTheReason()
    {
        var ex = new SaveRefusedException("The texture is too large for the game.");

        Assert.IsAssignableFrom<ImagingException>(ex);
        Assert.Equal("The texture is too large for the game.", ex.Message);
    }

    [Fact]
    public void DfpSaveOptions_WriteNoFlattenedCopy_ByDefault()
    {
        Func<FlattenedImage, CancellationToken, string?> write = (_, _) => "fp";

        Assert.Null(new DfpSaveOptions().WriteFlattened);
        var options = new DfpSaveOptions { WriteFlattened = write };
        Assert.Same(write, options.WriteFlattened);
        Assert.Equal(2048, options.PreviewMaxEdge);
        Assert.Equal(new SizeI(2, 1), new FlattenedImage(new SizeI(2, 1), new byte[8]).Size);
    }

    // The callback blocks the save's worker while a second edit commits on the Refine lane. It must see
    // the pixels pinned before the edit, the .dfp written afterwards must hold the same pinned state,
    // and the document must stay dirty because the mid-save edit is in neither file.
    [Fact]
    public async Task TheCallback_RunsOnAnEngineWorker_OverThePinnedRevision_WhileAnEditLandsMidSave()
    {
        // Two workers at least: the save's Background worker blocks inside the callback on a Refine-lane
        // command, and that command needs a second worker to run on.
        await using var engine = NewEngine(workers: 2);
        var doc = await NewDocumentAsync(engine);
        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 10, 20, 30), ct: Ct);
        string path = TempDfp();
        string? threadName = null;
        byte[]? left = null;
        byte[]? right = null;
        bool dirtyInsideCallback = false;
        bool fileInsideCallback = true;
        try
        {
            await engine.Documents.SaveAsync(
                doc,
                path,
                Writing(
                    (image, _) =>
                    {
                        threadName = Thread.CurrentThread.Name;
                        left = PixelAt(image, 0, 0);
                        right = PixelAt(image, 256, 0);
                        dirtyInsideCallback = doc.History.IsDirty;
                        fileInsideCallback = File.Exists(path);
                        doc.ExecuteAsync(new PaintTileCommand(new TileIndex(1, 0), 1, 2, 3), ct: Ct).GetAwaiter().GetResult();
                        return "fp-mid-save";
                    }
                ),
                ct: Ct
            );

            Assert.Contains("-worker-", threadName, StringComparison.Ordinal);
            Assert.Equal(new byte[] { 30, 20, 10, 255 }, left);
            Assert.Equal(new byte[] { 255, 255, 255, 255 }, right);
            Assert.True(dirtyInsideCallback);
            Assert.False(fileInsideCallback);
            Assert.True(doc.History.IsDirty);
            Assert.Equal("fp-mid-save", ReadManifest(path).SourceFingerprint);

            var reopened = await engine.Documents.OpenDfpAsync(path, ct: Ct);
            var layer = (RasterLayer)reopened.Document.CurrentRevision.Root.Children[0];
            using var painted = layer.Surface.ReadTile(new TileIndex(0, 0));
            using var untouched = layer.Surface.ReadTile(new TileIndex(1, 0));
            Assert.Equal(new byte[] { 10, 20, 30, 255 }, painted.Pixels[..4].ToArray());
            Assert.Equal(new byte[] { 255, 255, 255, 255 }, untouched.Pixels[..4].ToArray());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task TheSavePoint_MovesOnlyAfterBothWrites()
    {
        await using var engine = NewEngine();
        var doc = await NewDocumentAsync(engine);
        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 10, 20, 30), ct: Ct);
        string path = TempDfp();
        bool dirtyInsideCallback = false;
        try
        {
            var result = await engine.Documents.SaveAsync(
                doc,
                path,
                Writing(
                    (_, _) =>
                    {
                        dirtyInsideCallback = doc.History.IsDirty;
                        return "fp";
                    }
                ),
                ct: Ct
            );

            Assert.True(dirtyInsideCallback);
            Assert.False(doc.History.IsDirty);
            Assert.True(result.BytesWritten > 0 && File.Exists(path));
            Assert.Equal("fp", ReadManifest(path).SourceFingerprint);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ARefusal_LeavesTheSavePoint_AndThePreviousFile_Untouched()
    {
        await using var engine = NewEngine();
        var doc = await NewDocumentAsync(engine);
        string path = TempDfp();
        try
        {
            await engine.Documents.SaveAsync(doc, path, ct: Ct);
            byte[] original = await File.ReadAllBytesAsync(path, Ct);
            await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 10, 20, 30), ct: Ct);
            Assert.True(doc.History.IsDirty);

            var ex = await Assert.ThrowsAsync<SaveRefusedException>(() =>
                engine.Documents.SaveAsync(doc, path, Writing((_, _) => throw new SaveRefusedException("Too large.")), ct: Ct)
            );

            Assert.Equal("Too large.", ex.Message);
            Assert.True(doc.History.IsDirty);
            Assert.Equal(original, await File.ReadAllBytesAsync(path, Ct));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AnIOExceptionFromTheCallback_LeavesTheSavePoint_AndWritesNoDfp()
    {
        await using var engine = NewEngine();
        var doc = await NewDocumentAsync(engine);
        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 10, 20, 30), ct: Ct);
        string path = TempDfp();
        try
        {
            await Assert.ThrowsAsync<IOException>(() =>
                engine.Documents.SaveAsync(doc, path, Writing((_, _) => throw new IOException("The disk is full.")), ct: Ct)
            );

            Assert.True(doc.History.IsDirty);
            Assert.False(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ACancellationFromTheCallback_LeavesTheSavePoint_AndWritesNoDfp()
    {
        await using var engine = NewEngine();
        var doc = await NewDocumentAsync(engine);
        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 10, 20, 30), ct: Ct);
        string path = TempDfp();
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                engine.Documents.SaveAsync(doc, path, Writing((_, _) => throw new OperationCanceledException()), ct: Ct)
            );

            Assert.True(doc.History.IsDirty);
            Assert.False(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AFailingDfpWrite_AfterTheCallbackSucceeded_LeavesTheSavePoint()
    {
        await using var engine = NewEngine(workers: 1);
        var doc = await NewDocumentAsync(engine);
        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 10, 20, 30), ct: Ct);
        string path = TempDfp();
        int callbacks = 0;
        VerificationHooks.ResetForTests(
            new Dictionary<string, string?>
            {
                // Scoped to THIS engine: unscoped, any parallel save consumed the injection.
                ["DARKRAISE_IMAGING_FAULT"] = $"save.temp-write@{engine.SessionId}={IoErrors.DiskFullError}:1",
            }
        );
        try
        {
            await Assert.ThrowsAsync<DiskFullException>(() =>
                engine.Documents.SaveAsync(
                    doc,
                    path,
                    Writing(
                        (_, _) =>
                        {
                            callbacks++;
                            return "fp";
                        }
                    ),
                    ct: Ct
                )
            );

            Assert.Equal(1, callbacks);
            Assert.True(doc.History.IsDirty);
            Assert.False(File.Exists(path));
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>());
            File.Delete(path);
        }
    }

    [Fact]
    public async Task APlainSave_WritesNoFingerprint_AndANullReturn_WritesNone()
    {
        await using var engine = NewEngine();
        var doc = await NewDocumentAsync(engine);
        string plain = TempDfp();
        string nulled = TempDfp();
        try
        {
            await engine.Documents.SaveAsync(doc, plain, ct: Ct);
            Assert.DoesNotContain("sourceFingerprint", ReadManifestText(plain), StringComparison.Ordinal);

            await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 10, 20, 30), ct: Ct);
            await engine.Documents.SaveAsync(doc, nulled, Writing((_, _) => null), ct: Ct);
            Assert.False(doc.History.IsDirty);
            Assert.DoesNotContain("sourceFingerprint", ReadManifestText(nulled), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(plain);
            File.Delete(nulled);
        }
    }

    // TrySetException runs before the save job's finally, so the test waits for a Background job queued
    // behind the save on the one worker: it can only start once the save job has fully returned.
    private static async Task AfterTheSaveJobReturnsAsync(EngineRuntime engine)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.Workers.Enqueue(EngineJob.FromAction(JobLane.Background, _ => done.SetResult()));
        await done.Task.WaitAsync(HangGuard.Timeout, Ct);
    }

    [Theory]
    [InlineData("refusal")]
    [InlineData("io")]
    [InlineData("cancel")]
    public async Task AFailingCallback_ReleasesThePinnedRevision(string failure)
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 1,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { Enabled = false },
            }
        );
        var doc = await NewDocumentAsync(engine);
        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 10, 20, 30), ct: Ct);
        var revision = doc.CurrentRevision;
        int refs = revision.RefCount;
        int refsInsideCallback = 0;
        string path = TempDfp();
        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                engine.Documents.SaveAsync(
                    doc,
                    path,
                    Writing(
                        (_, _) =>
                        {
                            refsInsideCallback = revision.RefCount;
                            throw failure switch
                            {
                                "refusal" => new SaveRefusedException("Too large."),
                                "io" => new IOException("The disk is full."),
                                _ => new OperationCanceledException(),
                            };
                        }
                    ),
                    ct: Ct
                )
            );
            await AfterTheSaveJobReturnsAsync(engine);

            Assert.Equal(refs + 1, refsInsideCallback);
            Assert.Equal(refs, revision.RefCount);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
