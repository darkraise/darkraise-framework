using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Recovery;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

/// <summary>
/// The registration window every open path shares: construct the Document, put it in the manager's
/// map, raise Opened. DocumentManager.Changed is public and its subscribers are app code, so a
/// subscriber that throws lands mid-registration — with the revision holding an AddRef on every tile
/// of the image and nobody left to release them. Each case here drives a throwing Opened subscriber
/// through one path and asserts the pool returns to baseline.
///
/// A bare revision.Release() does NOT satisfy these: once the Document exists the revision carries two
/// references (the publishing one and HistoryLog's index -1 anchor), so a single release drops 2 to 1
/// and frees nothing.
/// </summary>
[Collection("VerificationHooks")]
public sealed class DocumentRegistrationGuardTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static void Refuse(object? sender, DocumentLifecycleEventArgs e)
    {
        if (e.Change == DocumentLifecycle.Opened)
            throw new InvalidOperationException("a subscriber refused the new document");
    }

    [Fact]
    public async Task OpenAsync_WhenAnOpenedSubscriberThrows_LeavesNoTilesBehind()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        Assert.Equal(0, pool.ResidentBytes);

        // 64x600 is one tile column by three tile rows, so a leak of the whole image is exactly three
        // full tiles — and the fixture spans more than one ingest band.
        var size = new SizeI(64, 600);
        string path = await WriteTempAsync(
            ".png",
            PngBuilder.FromBgra8(SyntheticImage.Bgra8(size.Width, size.Height, seed: 21), size)
        );
        try
        {
            // Positive control: this fixture really does hold tiles a failed open could strand.
            var opened = await engine.Documents.OpenAsync(path, ct: Ct);
            Assert.Equal(3 * TileFormat.Bgra8.BytesPerTile, pool.ResidentBytes);
            await engine.Documents.CloseAsync(opened.Document.Id);
            Assert.Equal(0, pool.ResidentBytes);

            engine.Documents.Changed += Refuse;
            try
            {
                await Assert.ThrowsAsync<InvalidOperationException>(async () => await engine.Documents.OpenAsync(path, ct: Ct));
            }
            finally
            {
                engine.Documents.Changed -= Refuse;
            }

            Assert.Equal(0, pool.ResidentBytes);
            // Nothing half-registered: a document left in the map would hand out a released revision.
            Assert.Empty(engine.Documents.OpenDocuments);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OpenDfpAsync_WhenAnOpenedSubscriberThrows_LeavesNoTilesBehind()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        Assert.Equal(0, pool.ResidentBytes);

        string path = await WriteDfpTempAsync();
        try
        {
            // TwoLayerRgb8 paints exactly one tile; its other layer is uniform and holds no buffer.
            var opened = await engine.Documents.OpenDfpAsync(path, ct: Ct);
            Assert.Equal(TileFormat.Bgra8.BytesPerTile, pool.ResidentBytes);
            await engine.Documents.CloseAsync(opened.Document.Id);
            Assert.Equal(0, pool.ResidentBytes);

            engine.Documents.Changed += Refuse;
            try
            {
                await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                    await engine.Documents.OpenDfpAsync(path, ct: Ct)
                );
            }
            finally
            {
                engine.Documents.Changed -= Refuse;
            }

            Assert.Equal(0, pool.ResidentBytes);
            Assert.Empty(engine.Documents.OpenDocuments);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task RecoverAsync_WhenAnOpenedSubscriberThrows_LeavesNoTilesBehind()
    {
        string recoveryDir = Directory.CreateTempSubdirectory("darkraise-imaging-s7-20-").FullName;
        SeedDeadDirtySession(recoveryDir);
        await using (
            var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions
                {
                    WorkerThreads = 2,
                    Gpu = GpuMode.Off,
                    Recovery = new RecoveryOptions { RecoveryDirectory = recoveryDir },
                }
            )
        )
        {
            var pool = engine.Store.Pool;
            Assert.Equal(0, pool.ResidentBytes);
            var candidate = Assert.Single(await engine.Recovery.ScanAsync(Ct));

            var recovered = await engine.Recovery.RecoverAsync(candidate.Id, ct: Ct);
            Assert.Equal(TileFormat.Bgra8.BytesPerTile, pool.ResidentBytes);
            await engine.Documents.CloseAsync(recovered.Id);
            Assert.Equal(0, pool.ResidentBytes);

            engine.Documents.Changed += Refuse;
            try
            {
                await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                    await engine.Recovery.RecoverAsync(candidate.Id, ct: Ct)
                );
            }
            finally
            {
                engine.Documents.Changed -= Refuse;
            }

            Assert.Equal(0, pool.ResidentBytes);
            Assert.Empty(engine.Documents.OpenDocuments);
        }
        // Only on success: the session lock outlives a failed engine teardown, and deleting the tree
        // from a finally would replace this test's real failure with an IOException about that lock.
        Directory.Delete(recoveryDir, recursive: true);
    }

    private static async Task<string> WriteTempAsync(string extension, byte[] bytes)
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}{extension}");
        await File.WriteAllBytesAsync(path, bytes, Ct);
        return path;
    }

    private static async Task<string> WriteDfpTempAsync()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 512);
        try
        {
            using var factory = new WicFactory();
            using var ms = new MemoryStream();
            new DfpWriter(new WicEncoder(factory), store, new ColorEngine(), TestEngines.Text).Write(
                ms,
                revision,
                new DfpSaveOptions(),
                unknownNodes: null,
                progress: null,
                Ct
            );
            return await WriteTempAsync(".dfp", ms.ToArray());
        }
        finally
        {
            revision.Release();
        }
    }

    // A dead session with a real snapshot on disk, written entirely outside any EngineRuntime and
    // taking no session.lock — SessionLock.IsDead reads a missing lock file as dead. Mirrors the
    // helper of the same name in RelaunchTests.
    private static void SeedDeadDirtySession(string recoveryDir)
    {
        string sessionDir = Path.Combine(recoveryDir, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sessionDir);
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 64);
        try
        {
            new RecoveryStore(sessionDir, Guid.NewGuid()).WriteSnapshot(revision, lastSnapshotted: null);
        }
        finally
        {
            revision.Release();
        }
    }
}
