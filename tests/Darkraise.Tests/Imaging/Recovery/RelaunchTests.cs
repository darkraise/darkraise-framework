using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Recovery;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Develop;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms.Commands;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Recovery;

// Fills a whole tile with a single byte and marks its canvas-space dirty rect — mirrors the helper of the
// same name in AutosaveTests.cs.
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
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset)));
    }
}

// Recovery-on-relaunch (doc 11 §Recovery-on-relaunch flow, Task 20): the read side of crash recovery.
// ScanAsync finds a dead session's dirty document store, RecoverAsync materializes it as a dirty
// "recovered" Document (never-saved: a subsequent Save requires Save As), and DiscardAsync deletes the
// store outright — the "declining the prompt cleans up" acceptance criterion.
[Collection("VerificationHooks")]
public sealed class RelaunchTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Scan_FindsDeadSessionDirtyDoc_RecoverMaterializesIt()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-relaunch-").FullName;
        // Session A: write a dirty snapshot, then "die" (release the session lock).
        await using (
            var a = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions
                {
                    WorkerThreads = 2,
                    Gpu = GpuMode.Off,
                    Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
                }
            )
        )
        {
            var doc = await a.Documents.CreateAsync(
                new SizeI(512, 512),
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.Transparent,
                Ct
            );
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 0x55), ct: Ct);
            await a.Recovery.SnapshotNowAsync(doc.Id, Ct);
        } // DisposeAsync releases session.lock — session A is now "dead"

        // Session B relaunches.
        await using var b = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
            }
        );
        var candidates = await b.Recovery.ScanAsync(Ct);
        Assert.Single(candidates);
        Assert.True(candidates[0].IsReadable);

        var doc2 = await b.Recovery.RecoverAsync(candidates[0].Id, ct: Ct);
        Assert.Equal(new SizeI(512, 512), doc2.CurrentRevision.CanvasSize);
        Assert.True(doc2.History.IsDirty); // recovered docs are dirty
    }

    [Fact]
    public async Task Discard_DeletesStore_DecliningCleansUp()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-relaunch-").FullName;
        SeedDeadDirtySession(recDir);

        await using var b = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 1,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
            }
        );
        var candidates = await b.Recovery.ScanAsync(Ct);
        Assert.Single(candidates);

        await b.Recovery.DiscardAsync(candidates[0].Id, Ct);
        Assert.Empty(await b.Recovery.ScanAsync(Ct));
    }

    [Fact]
    public async Task Discard_OfACandidateThatIsGone_Succeeds()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-relaunch-").FullName;
        SeedDeadDirtySession(recDir);

        await using var b = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 1,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
            }
        );
        var id = Assert.Single(await b.Recovery.ScanAsync(Ct)).Id;
        var recovered = await b.Recovery.RecoverAsync(id, ct: Ct);
        await b.Documents.CloseAsync(recovered.Id);
        Assert.Empty(await b.Recovery.ScanAsync(Ct));

        await b.Recovery.DiscardAsync(id, Ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => b.Recovery.RecoverAsync(id, ct: Ct));
    }

    // doc 11 §Error handling: a corrupt store must yield an IsReadable=false, discard-only candidate —
    // never a crash that would take the rest of the scan down with it.
    [Fact]
    public async Task Scan_CorruptStore_YieldsUnreadableCandidate_NeverThrows()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-relaunch-").FullName;
        string docDir = SeedDeadDirtySession(recDir);
        File.WriteAllText(Path.Combine(docDir, "current.json"), "{ this is not json");

        await using var b = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 1,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
            }
        );
        var candidates = await b.Recovery.ScanAsync(Ct);

        Assert.Single(candidates);
        Assert.False(candidates[0].IsReadable);
    }

    // SessionLock is the authoritative liveness probe every other test here relies on indirectly (via a
    // real EngineRuntime's dispose); this exercises both arms directly, as cross-task fact 6 requires: a
    // held lock reads alive, a released one reads dead.
    [Fact]
    public void SessionLock_IsDead_FalseWhileHeld_TrueAfterRelease()
    {
        string lockPath = Path.Combine(
            Directory.CreateTempSubdirectory("darkraise-imaging-relaunch-lock-").FullName,
            "session.lock"
        );
        using (SessionLock.Acquire(lockPath))
        {
            Assert.False(SessionLock.IsDead(lockPath));
        }
        Assert.True(SessionLock.IsDead(lockPath));
    }

    // Probe-collision fix, retry arm (SessionLock.IsDead): a TRANSIENT collision — another prober holding
    // the dead session's lock for only a few milliseconds during its own exclusive open — must NOT be
    // misread as a live holder. Hold the lock briefly on another thread, then release; IsDead has to retry
    // past the sharing violation and read the (dead) session as dead once the transient handle is gone.
    [Fact]
    public void IsDead_TransientHolderReleasesQuickly_ReadsDead()
    {
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-probe-").FullName;
        string lockPath = Path.Combine(dir, "session.lock");
        File.WriteAllBytes(lockPath, []); // a dead session's leftover, unlocked lock file
        try
        {
            using var held = new ManualResetEventSlim();
            var holder = new Thread(() =>
            {
                using var fs = new FileStream(lockPath, FileMode.Open, FileAccess.Read, FileShare.None);
                held.Set();
                Thread.Sleep(10); // far under IsDead's total retry budget: releases before it exhausts
            });
            holder.Start();
            held.Wait(Ct);

            Assert.True(SessionLock.IsDead(lockPath)); // retried past the transient violation, read dead

            holder.Join();
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // The other arm: a PERSISTENT holder (a genuinely live session) holds its lock for the whole IsDead
    // call, so every retry still violates and IsDead must stay conservatively ALIVE. Fully deterministic —
    // the holder only releases after the assertion, via an event the test controls, so the outcome depends
    // on no timing margin at all.
    [Fact]
    public void IsDead_PersistentHolder_ReadsAlive()
    {
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-probe-").FullName;
        string lockPath = Path.Combine(dir, "session.lock");
        File.WriteAllBytes(lockPath, []);
        try
        {
            using var held = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var holder = new Thread(() =>
            {
                try
                {
                    using var fs = new FileStream(lockPath, FileMode.Open, FileAccess.Read, FileShare.None);
                    held.Set();
                    release.Wait(Ct);
                }
                catch (OperationCanceledException)
                {
                    // Run cancelled while the holder waited: unwind quietly (an unhandled throw on a raw
                    // Thread would take the whole test process down).
                }
            });
            holder.Start();
            held.Wait(Ct);

            Assert.False(SessionLock.IsDead(lockPath)); // held throughout: retries exhaust, stays alive

            release.Set();
            holder.Join();
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // Victim side of the nascent-session sweep race: a hygiene sweep can delete a session directory in the
    // gap between it being created and its lock being acquired. Simulate that exact interleaving by
    // deleting the directory after creating it but before Acquire — the acquire must re-create it and
    // succeed rather than throwing DirectoryNotFoundException.
    [Fact]
    public void SessionLock_Acquire_ReCreatesSessionDir_DeletedBeforeAcquire()
    {
        string sessionDir = Directory.CreateTempSubdirectory("darkraise-imaging-nascent-").FullName;
        string lockPath = Path.Combine(sessionDir, "session.lock");
        Directory.Delete(sessionDir, recursive: true); // sweep won the race: the dir is gone

        using (SessionLock.Acquire(lockPath))
        {
            Assert.True(File.Exists(lockPath)); // re-created and locked, not thrown
            Assert.False(SessionLock.IsDead(lockPath)); // and it reads as a live session
        }
        Directory.Delete(sessionDir, recursive: true);
    }

    // A dead session that never held its lock at all (the "crashed before the app shell ever got a
    // chance to relaunch cleanly" case, cross-task fact 6): writes a real RecoveryStore snapshot straight
    // to disk, entirely outside any EngineRuntime, and takes no session.lock — SessionLock.IsDead reads a
    // missing lock file as dead exactly like a released one. Returns the store's own directory so callers
    // can further corrupt specific files.
    private static string SeedDeadDirtySession(string recDir)
    {
        string sessionDir = Path.Combine(recDir, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sessionDir);
        var docGuid = Guid.NewGuid();
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 64);
        try
        {
            new RecoveryStore(sessionDir, docGuid).WriteSnapshot(revision, lastSnapshotted: null);
        }
        finally
        {
            revision.Release();
        }
        return Path.Combine(sessionDir, docGuid.ToString("N"));
    }

    [Fact]
    public async Task ARecoveredDevelopedDocument_KeepsItsDevelopSettings()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-relaunch-").FullName;
        var developed = DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 1.0 } };
        await using (var a = global::Darkraise.Imaging.Testing.TestEngines.Create(Options(recDir)))
        {
            var doc = await a.Documents.CreateAsync(
                new SizeI(256, 256),
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.White,
                Ct
            );
            await DevelopTestHarness.CommitDevelopOnAsync(doc, developed);
            await a.Recovery.SnapshotNowAsync(doc.Id, Ct);
        }

        await using var b = global::Darkraise.Imaging.Testing.TestEngines.Create(Options(recDir));
        var candidate = Assert.Single(await b.Recovery.ScanAsync(Ct));
        var recovered = await b.Recovery.RecoverAsync(candidate.Id, ct: Ct);

        Assert.Equal(developed, recovered.CurrentRevision.Develop?.Parameters);
    }

    [Fact]
    public async Task ARecoveredDocument_KeepsTheDevelopSectionThisBuildCouldNotRead()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-relaunch-").FullName;
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-relaunch-{Guid.NewGuid():N}.dfp");
        try
        {
            await using (var a = global::Darkraise.Imaging.Testing.TestEngines.Create(Options(recDir)))
            {
                var created = await a.Documents.CreateAsync(
                    new SizeI(64, 64),
                    72,
                    ColorDepth.Bpc8,
                    ColorProfileId.SRgb,
                    BackgroundFill.White,
                    Ct
                );
                await a.Documents.SaveAsync(created, path, ct: Ct);
                await DevelopTestHarness.SetManifestDevelopAsync(
                    path,
                    "{\"parameters\":{\"exposure\":0.25},\"source\":{\"kind\":\"future\",\"path\":null,\"sha256\":null,"
                        + "\"embeddedSurfaceId\":null},\"baseLayerId\":1,\"schemaVersion\":1}"
                );
                var opened = (await a.Documents.OpenAsync(path, ct: Ct)).Document;
                Assert.Equal("future", opened.UnknownNodes?.PreservedDevelop?.Source?.Kind); // presence control
                Assert.True((await opened.ExecuteAsync(new SetPpiCommand(144), ct: Ct)).Succeeded);
                await a.Recovery.SnapshotNowAsync(opened.Id, Ct);
            }

            await using var b = global::Darkraise.Imaging.Testing.TestEngines.Create(Options(recDir));
            var candidate = Assert.Single(await b.Recovery.ScanAsync(Ct));
            var recovered = await b.Recovery.RecoverAsync(candidate.Id, ct: Ct);

            Assert.Equal("future", recovered.UnknownNodes?.PreservedDevelop?.Source?.Kind);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static EngineOptions Options(string recDir) =>
        new()
        {
            WorkerThreads = 2,
            Gpu = GpuMode.Off,
            Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
        };

    [Fact]
    public async Task Scan_AfterTheHostClosedTheDocument_FindsNothing()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-relaunch-").FullName;
        var options = new EngineOptions
        {
            WorkerThreads = 2,
            Gpu = GpuMode.Off,
            Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
        };
        await using (var a = global::Darkraise.Imaging.Testing.TestEngines.Create(options))
        {
            var doc = await a.Documents.CreateAsync(
                new SizeI(512, 512),
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.Transparent,
                Ct
            );
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 0x55), ct: Ct);
            await a.Recovery.SnapshotNowAsync(doc.Id, Ct);
            await a.Documents.CloseAsync(doc.Id);
        }

        await using var b = global::Darkraise.Imaging.Testing.TestEngines.Create(options);
        Assert.Empty(await b.Recovery.ScanAsync(Ct));
    }

    public enum HowItEnds
    {
        Closed,
        Saved,
        SavedAndClosed,
        ClosedAfterItsOwnSnapshot,
        LeftOpen,
    }

    [Theory]
    [InlineData(HowItEnds.Closed, 0)]
    [InlineData(HowItEnds.Saved, 0)]
    [InlineData(HowItEnds.SavedAndClosed, 0)]
    [InlineData(HowItEnds.ClosedAfterItsOwnSnapshot, 0)]
    [InlineData(HowItEnds.LeftOpen, 1)]
    public async Task ARecoveredDocument_IsOfferedAgainOnlyWhenItWasLeftOpen(HowItEnds how, int offers)
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-relaunch-").FullName;
        SeedDeadDirtySession(recDir);
        await using (var b = TestEngines.Create(Options(recDir)))
        {
            var doc = await b.Recovery.RecoverAsync(Assert.Single(await b.Recovery.ScanAsync(Ct)).Id, ct: Ct);
            if (how == HowItEnds.ClosedAfterItsOwnSnapshot)
                await b.Recovery.SnapshotNowAsync(doc.Id, Ct);
            if (how is HowItEnds.Saved or HowItEnds.SavedAndClosed)
                await b.Documents.SaveAsync(doc, Path.Combine(recDir, "saved.dfp"), ct: Ct);
            if (how is not (HowItEnds.Saved or HowItEnds.LeftOpen))
            {
                await b.Documents.CloseAsync(doc.Id);
                Assert.Empty(await b.Recovery.ScanAsync(Ct));
            }
        }

        await using var c = TestEngines.Create(Options(recDir));
        Assert.Equal(offers, (await c.Recovery.ScanAsync(Ct)).Count);
    }

    // The second start recovers the document and dies as well, after its own snapshot: one piece of work, one offer.
    [Fact]
    public async Task ARecoveredDocumentsOwnSnapshot_TakesThePlaceOfTheOldOne()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-relaunch-").FullName;
        SeedDeadDirtySession(recDir);
        await using (var b = TestEngines.Create(Options(recDir)))
        {
            var doc = await b.Recovery.RecoverAsync(Assert.Single(await b.Recovery.ScanAsync(Ct)).Id, ct: Ct);
            await b.Recovery.SnapshotNowAsync(doc.Id, Ct);
        }

        await using var c = TestEngines.Create(Options(recDir));
        Assert.Single(await c.Recovery.ScanAsync(Ct));
    }

    [Fact]
    public async Task ACandidateRecoveredTwice_StaysUntilBothDocumentsHaveEnded()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-relaunch-").FullName;
        SeedDeadDirtySession(recDir);
        await using var b = TestEngines.Create(Options(recDir));
        var id = Assert.Single(await b.Recovery.ScanAsync(Ct)).Id;
        var first = await b.Recovery.RecoverAsync(id, ct: Ct);
        var second = await b.Recovery.RecoverAsync(id, ct: Ct);

        await b.Documents.CloseAsync(first.Id);
        Assert.Single(await b.Recovery.ScanAsync(Ct));
        await b.Documents.CloseAsync(second.Id);
        Assert.Empty(await b.Recovery.ScanAsync(Ct));
    }

    [Fact]
    public async Task ADocumentSavedJustBeforeTheEngineEnds_IsNotOffered()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-relaunch-").FullName;
        await using (var a = TestEngines.Create(Options(recDir)))
        {
            var doc = await a.Documents.CreateAsync(
                new SizeI(256, 256),
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.Transparent,
                Ct
            );
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 0x55), ct: Ct);
            await a.Recovery.SnapshotNowAsync(doc.Id, Ct);
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 0x66), ct: Ct);
            await doc.History.UndoAsync(Ct);
            await a.Documents.SaveAsync(doc, Path.Combine(recDir, "saved.dfp"), ct: Ct);
        }

        await using var b = TestEngines.Create(Options(recDir));
        Assert.Empty(await b.Recovery.ScanAsync(Ct));
    }
}
