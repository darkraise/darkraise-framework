using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Recovery;

// Fills a whole tile with a single byte and marks its canvas-space dirty rect — the minimal edit that
// makes a document dirty, mirroring the helper of the same name in AutosaveTests.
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

// RecoveryOptions.Enabled = false (modder-adoption spec D-MA13): no session directory, no lock, no store,
// no snapshot, no autosave timer; saves still complete; close and dispose still return.
public sealed class RecoveryDisabledTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine(string recDir, bool enabled) =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = recDir, Enabled = enabled },
            }
        );

    private static async Task<Document> DirtyDocumentAsync(EngineRuntime e)
    {
        var doc = await e.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        Assert.True(doc.History.IsDirty);
        return doc;
    }

    [Fact]
    public void Recovery_IsOnByDefault() => Assert.True(new RecoveryOptions().Enabled);

    [Fact]
    public async Task WithRecoveryOff_TheEngineCreatesNoSessionDirectory_TakesNoSnapshot_AndRunsNoTimer()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-off-").FullName;
        await using var e = NewEngine(recDir, enabled: false);
        var doc = await DirtyDocumentAsync(e);

        await e.Recovery.SnapshotNowAsync(doc.Id, Ct);
        await e.Recovery.TickAsync(Ct);
        e.Recovery.NotifySaved(doc.Id, 0);

        Assert.False(Directory.Exists(Path.Combine(recDir, e.SessionId)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(recDir));
        Assert.Equal(-1, e.Recovery.HeadGeneration(doc.Id));
        Assert.False(RecoveryProbe.TryFindStoreDirectory(recDir, doc.Id, out _));
        Assert.False(e.Recovery.HasAutosaveSchedulerForTests);
        Assert.Empty(await e.Recovery.ScanAsync(Ct));
        var discard = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            e.Recovery.DiscardAsync(new RecoveryCandidateId(doc.Id.Value), Ct)
        );
        Assert.Equal("Recovery is disabled on this engine.", discard.Message);
        var recover = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            e.Recovery.RecoverAsync(new RecoveryCandidateId(doc.Id.Value), ct: Ct)
        );
        Assert.Equal("Recovery is disabled on this engine.", recover.Message);
    }

    [Fact]
    public async Task WithRecoveryOff_ASave_StillCompletes_AndLeavesTheDirectoryEmpty()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-off-").FullName;
        await using var e = NewEngine(recDir, enabled: false);
        var doc = await DirtyDocumentAsync(e);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-off-{Guid.NewGuid():N}.dfp");
        try
        {
            var result = await e.Documents.SaveAsync(doc, path, ct: Ct);

            Assert.True(result.BytesWritten > 0 && File.Exists(path));
            Assert.False(doc.History.IsDirty);
            Assert.Empty(Directory.EnumerateFileSystemEntries(recDir));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task WithRecoveryOff_CloseAndDispose_DoNotWedge()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-off-").FullName;
        var e = NewEngine(recDir, enabled: false);
        var doc = await DirtyDocumentAsync(e);

        await e.Documents.CloseAsync(doc.Id).WaitAsync(TimeSpan.FromSeconds(15), Ct);
        await e.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15), Ct);

        Assert.Empty(Directory.EnumerateFileSystemEntries(recDir));
    }

    [Fact]
    public async Task WithRecoveryOn_TheDefault_TheSessionIsLockedAndScheduled_AsBefore()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-on-").FullName;
        await using var e = NewEngine(recDir, enabled: true);
        var doc = await DirtyDocumentAsync(e);

        await e.Recovery.SnapshotNowAsync(doc.Id, Ct);

        Assert.True(File.Exists(Path.Combine(recDir, e.SessionId, "session.lock")));
        Assert.True(e.Recovery.HasAutosaveSchedulerForTests);
        Assert.True(RecoveryProbe.TryFindStoreDirectory(recDir, doc.Id, out _));
        Assert.True(e.Recovery.HeadGeneration(doc.Id) >= 0);
    }
}
