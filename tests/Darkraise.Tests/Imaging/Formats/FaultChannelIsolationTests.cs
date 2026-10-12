using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Recovery;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Formats;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// AtomicFile.Replace is shared by the document save, both recovery-store writes, export, and the preset
// store, and it fires the fault/checkpoint hooks. While all five shared one id, an armed injection was
// consumed by whichever writer reached the global counter first.
//
// Serializing the bystanders was tried and cannot work: the recovery store's writes are driven by the
// AUTOSAVE TIMER of an engine belonging to whichever test happens to be running in a parallel collection,
// and no [Collection] attribute can serialize a timer. These tests pin the channel split that replaced it.
[Collection("VerificationHooks")]
public sealed class FaultChannelIsolationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Channels stop one SUBSYSTEM eating another's injection. They cannot stop two ENGINES colliding on the
    // same channel — measured: RecoveryStoreTests.WriteSnapshot_PointerSwapFails lost its recovery-channel
    // fault to another engine's autosave timer. A scope narrows an armed fault to one writer's identity.
    [Fact]
    public async Task AFaultScopedToOneEngine_IsInvisibleToAnother()
    {
        string dfpA = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        string dfpB = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");

        await using var engineA = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        await using var engineB = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var docA = await NewDoc(engineA);
        var docB = await NewDoc(engineB);

        VerificationHooks.ResetForTests(
            new Dictionary<string, string?>
            {
                ["DARKRAISE_IMAGING_FAULT"] = $"save.temp-write@{engineA.SessionId}={IoErrors.DiskFullError}:1",
            }
        );
        try
        {
            // B saves first and must sail past: the injection belongs to A, and if B could consume it then
            // A's assertion below would pass for the wrong reason.
            await engineB.Documents.SaveAsync(docB, dfpB, ct: Ct);

            await Assert.ThrowsAsync<DiskFullException>(() => engineA.Documents.SaveAsync(docA, dfpA, ct: Ct));
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>());
            File.Delete(dfpA);
            File.Delete(dfpB);
        }
    }

    // The exact theft that produced the intermittent "Assert.Throws() Failure: No exception was thrown" in
    // AtomicSaveTests: a recovery snapshot ran while a document-save fault was armed and ate the hit. The fault is
    // scoped to the store's own identity, so only a recovery writer that moved onto the save channel can take it.
    [Fact]
    public void ARecoverySnapshot_DoesNotTake_ASaveFaultScopedToItsStore()
    {
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 256);
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-rec-").FullName;
        var docGuid = Guid.NewGuid();

        VerificationHooks.ResetForTests(
            new Dictionary<string, string?>
            {
                ["DARKRAISE_IMAGING_FAULT"] = $"save.temp-write@{docGuid:N}={IoErrors.DiskFullError}:1",
            }
        );
        try
        {
            new RecoveryStore(recDir, docGuid).WriteSnapshot(revision, lastSnapshotted: null);
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>());
            Directory.Delete(recDir, recursive: true);
        }
    }

    // The mirror: the fault is scoped to the saving engine, so only a document save that moved onto the recovery
    // channel can take it.
    [Fact]
    public async Task ADocumentSave_DoesNotTake_ARecoveryFaultScopedToItsEngine()
    {
        string dfp = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await NewDoc(engine);

        VerificationHooks.ResetForTests(
            new Dictionary<string, string?>
            {
                ["DARKRAISE_IMAGING_FAULT"] = $"recovery.temp-write@{engine.SessionId}={IoErrors.DiskFullError}:1",
            }
        );
        try
        {
            await engine.Documents.SaveAsync(doc, dfp, ct: Ct);
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>());
            File.Delete(dfp);
        }
    }

    // The positive control for the first test: a recovery fault scoped to a store fails that store's snapshot.
    [Fact]
    public void ARecoveryFaultScopedToAStore_FailsThatStoresSnapshot()
    {
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 256);
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-rec-").FullName;
        var docGuid = Guid.NewGuid();

        VerificationHooks.ResetForTests(
            new Dictionary<string, string?>
            {
                ["DARKRAISE_IMAGING_FAULT"] = $"recovery.temp-write@{docGuid:N}={IoErrors.DiskFullError}:1",
            }
        );
        try
        {
            Assert.Throws<DiskFullException>(() =>
                new RecoveryStore(recDir, docGuid).WriteSnapshot(revision, lastSnapshotted: null)
            );
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>());
            Directory.Delete(recDir, recursive: true);
        }
    }

    private static async Task<Document> NewDoc(EngineRuntime engine) =>
        await engine.Documents.CreateAsync(new SizeI(64, 64), 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.White, Ct);
}
