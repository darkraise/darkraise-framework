using Darkraise.Imaging;
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Recovery;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Formats;
using Xunit;

namespace Darkraise.Imaging.Tests.Recovery;

// Storage hygiene sweep (doc 11 §Hygiene & caps, FR-HIST-05): orphan cleanup, retention, the global
// MaxRecoveryStoreBytes cap, and the low-disk warning. The two safety invariants that make this task worth
// its own suite: Sweep must never touch a live session (SessionLock.IsDead gates every deletion), and
// enforcing the cap must never silently drop a dirty document's only snapshot — clean snapshots are
// dropped first, and if that alone cannot satisfy the cap, RecoveryNearCap is raised instead of deleting
// further.
[Collection(HygieneSerialCollectionDefinition.Name)]
public sealed class HygieneTests
{
    [Fact]
    public void Sweep_RemovesDeadSessionLitter_LeavesLiveSessionsUntouched()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-hyg-").FullName;
        string scratchDir = Directory.CreateTempSubdirectory("darkraise-imaging-scr-").FullName;
        HygieneFixtures.DeadSessionWithScratch(recDir, scratchDir, sessionId: "dead01");
        HygieneFixtures.LiveSessionWithHeldLock(recDir, scratchDir, sessionId: "live02", out var liveLock);
        try
        {
            new StorageHygiene(recDir, scratchDir, new RecoveryOptions(), ImagingProcess.DefaultApplicationName).Sweep();

            Assert.False(Directory.Exists(Path.Combine(recDir, "dead01"))); // dead session store removed
            Assert.False(File.Exists(Path.Combine(scratchDir, "darkraise-imaging-scratch-dead01.dat")));
            Assert.True(Directory.Exists(Path.Combine(recDir, "live02"))); // live session untouched
            Assert.True(File.Exists(Path.Combine(scratchDir, "darkraise-imaging-scratch-live02.dat")));
        }
        finally
        {
            liveLock.Dispose();
            Directory.Delete(recDir, true);
            Directory.Delete(scratchDir, true);
        }
    }

    [Fact]
    public void CheckLowDisk_RaisesWarning_BeforeAllocationFailure()
    {
        VerificationHooks.ResetForTests(
            new Dictionary<string, string?> { ["DARKRAISE_IMAGING_FAULT"] = "disk.free-space=1073741824" } // 1 GiB free < 2 GiB floor
        );
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-hyg-").FullName;
        try
        {
            var raised = new List<StorageHealthKind>();
            var hyg = new StorageHygiene(recDir, recDir, new RecoveryOptions(), ImagingProcess.DefaultApplicationName);
            hyg.StorageHealthChanged += e => raised.Add(e.Kind);

            hyg.CheckLowDisk();

            Assert.Contains(StorageHealthKind.LowDisk, raised);
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>());
            Directory.Delete(recDir, true);
        }
    }

    // ---- retention (RecoveryRetentionDays applies to dirty/unreadable stores too) ---------------------

    [Fact]
    public void Sweep_DeadSession_DirtyStoreWithinRetention_IsKept()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-hyg-").FullName;
        try
        {
            string sessionDir = HygieneFixtures.DeadSessionWithDirtyStore(recDir, "dirty-fresh", out var docGuid);
            string docDir = Path.Combine(sessionDir, docGuid.ToString("N"));

            new StorageHygiene(
                recDir,
                recDir,
                new RecoveryOptions { RecoveryRetentionDays = 14 },
                ImagingProcess.DefaultApplicationName
            ).Sweep();

            Assert.True(Directory.Exists(docDir));
        }
        finally
        {
            Directory.Delete(recDir, true);
        }
    }

    [Fact]
    public void Sweep_DeadSession_DirtyStorePastRetention_IsRemoved()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-hyg-").FullName;
        try
        {
            string sessionDir = HygieneFixtures.DeadSessionWithDirtyStore(recDir, "dirty-expired", out var docGuid);
            string docDir = Path.Combine(sessionDir, docGuid.ToString("N"));

            // RecoveryRetentionDays = 0: any positive age at all counts as expired, so this fresh-but-
            // dirty store is still removable — no filesystem-timestamp backdating needed.
            new StorageHygiene(
                recDir,
                recDir,
                new RecoveryOptions { RecoveryRetentionDays = 0 },
                ImagingProcess.DefaultApplicationName
            ).Sweep();

            Assert.False(Directory.Exists(docDir));
        }
        finally
        {
            Directory.Delete(recDir, true);
        }
    }

    // ---- global cap: never drop dirty data, drop clean first, warn when that is not enough -----------

    [Fact]
    public void Sweep_DropsDeadCleanStore_PreservesDirtyStore_WhenCapEndsUpSatisfied()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-hyg-").FullName;
        try
        {
            string cleanSessionDir = Path.Combine(recDir, "cap-clean");
            Directory.CreateDirectory(cleanSessionDir);
            var cleanGuid = Guid.NewGuid();
            var (_, cleanRev) = TestDocs.TwoLayerRgb8(px: 64);
            try
            {
                var cleanStore = new RecoveryStore(cleanSessionDir, cleanGuid);
                int gen = cleanStore.WriteSnapshot(cleanRev, lastSnapshotted: null);
                cleanStore.StampClean(gen);
            }
            finally
            {
                cleanRev.Release();
            }
            string cleanDocDir = Path.Combine(cleanSessionDir, cleanGuid.ToString("N"));

            string dirtySessionDir = HygieneFixtures.DeadSessionWithDirtyStore(recDir, "cap-dirty", out var dirtyGuid);
            string dirtyDocDir = Path.Combine(dirtySessionDir, dirtyGuid.ToString("N"));
            long dirtyBytes = new RecoveryStore(dirtySessionDir, dirtyGuid).Probe().StoreBytes;

            // Enough once the clean store is gone, not before: proves clean data is what pays for the cap.
            long cap = dirtyBytes + 1;
            var raised = new List<StorageHealthKind>();
            var hyg = new StorageHygiene(
                recDir,
                recDir,
                new RecoveryOptions { MaxRecoveryStoreBytes = cap },
                ImagingProcess.DefaultApplicationName
            );
            hyg.StorageHealthChanged += e => raised.Add(e.Kind);

            hyg.Sweep();

            Assert.False(Directory.Exists(cleanDocDir));
            Assert.True(Directory.Exists(dirtyDocDir));
            Assert.DoesNotContain(StorageHealthKind.RecoveryNearCap, raised);
        }
        finally
        {
            Directory.Delete(recDir, true);
        }
    }

    [Fact]
    public void Sweep_CannotSatisfyCapWithoutDirtyData_NeverDropsIt_RaisesRecoveryNearCap()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-hyg-").FullName;
        try
        {
            string sessionDir = HygieneFixtures.DeadSessionWithDirtyStore(recDir, "cap-dirty-only", out var docGuid);
            string docDir = Path.Combine(sessionDir, docGuid.ToString("N"));
            long dirtyBytes = new RecoveryStore(sessionDir, docGuid).Probe().StoreBytes;

            long cap = Math.Max(1, dirtyBytes - 1); // strictly less than the dirty store alone
            var raised = new List<StorageHealthKind>();
            var hyg = new StorageHygiene(
                recDir,
                recDir,
                new RecoveryOptions { MaxRecoveryStoreBytes = cap },
                ImagingProcess.DefaultApplicationName
            );
            hyg.StorageHealthChanged += e => raised.Add(e.Kind);

            hyg.Sweep();

            Assert.True(Directory.Exists(docDir)); // never dropped, even though the cap can't be met
            Assert.Contains(StorageHealthKind.RecoveryNearCap, raised);
        }
        finally
        {
            Directory.Delete(recDir, true);
        }
    }

    [Fact]
    public void Sweep_NeverDropsLiveSessionStore_EvenWhenCleanAndOverCap_RaisesRecoveryNearCap()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-hyg-").FullName;
        string scratchDir = Directory.CreateTempSubdirectory("darkraise-imaging-scr-").FullName;
        try
        {
            HygieneFixtures.LiveSessionWithHeldLock(recDir, scratchDir, "cap-live", out var liveLock);
            try
            {
                string sessionDir = Path.Combine(recDir, "cap-live");
                string docDir = Directory.GetDirectories(sessionDir)[0];
                var docGuid = Guid.ParseExact(Path.GetFileName(docDir), "N");
                long liveBytes = new RecoveryStore(sessionDir, docGuid).Probe().StoreBytes;

                long cap = Math.Max(1, liveBytes - 1); // less than the live store alone
                var raised = new List<StorageHealthKind>();
                var hyg = new StorageHygiene(
                    recDir,
                    scratchDir,
                    new RecoveryOptions { MaxRecoveryStoreBytes = cap },
                    ImagingProcess.DefaultApplicationName
                );
                hyg.StorageHealthChanged += e => raised.Add(e.Kind);

                hyg.Sweep();

                Assert.True(Directory.Exists(docDir)); // live session: never a deletion candidate
                Assert.Contains(StorageHealthKind.RecoveryNearCap, raised);
            }
            finally
            {
                liveLock.Dispose();
            }
        }
        finally
        {
            Directory.Delete(recDir, true);
            Directory.Delete(scratchDir, true);
        }
    }

    // ---- ShouldCompact predicate --------------------------------------------------------------------

    [Fact]
    public void ShouldCompact_ManyStaleGenerations_ReturnsTrue()
    {
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-hyg-").FullName;
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 64);
        try
        {
            var store = new RecoveryStore(dir, Guid.NewGuid());
            // Always passing lastSnapshotted: null forces a full re-encode every time (never reuses a
            // prior generation's chunk file), so each of these 65 writes leaves its OWN tiles-gNNNN.bin
            // behind while the head manifest only ever references the newest one — the "dead chunk"
            // shape ShouldCompact exists to flag, well past both its ratio and count thresholds.
            for (int i = 0; i < 65; i++)
                store.WriteSnapshot(revision, lastSnapshotted: null);

            var hyg = new StorageHygiene(dir, dir, new RecoveryOptions(), ImagingProcess.DefaultApplicationName);
            Assert.True(hyg.ShouldCompact(store));
        }
        finally
        {
            revision.Release();
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ShouldCompact_FreshStore_ReturnsFalse()
    {
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-hyg-").FullName;
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 64);
        try
        {
            var store = new RecoveryStore(dir, Guid.NewGuid());
            store.WriteSnapshot(revision, lastSnapshotted: null);

            var hyg = new StorageHygiene(dir, dir, new RecoveryOptions(), ImagingProcess.DefaultApplicationName);
            Assert.False(hyg.ShouldCompact(store));
        }
        finally
        {
            revision.Release();
            Directory.Delete(dir, true);
        }
    }

    // ---- nascent-session grace window (sweep must not reclaim a session still mid-startup) ------------

    [Fact]
    public void Sweep_NascentSessionDir_YoungerThanGrace_IsPreserved()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-hyg-").FullName;
        string scratchDir = Directory.CreateTempSubdirectory("darkraise-imaging-scr-").FullName;
        try
        {
            // Both are empty, lock-less session directories — indistinguishable to SessionLock.IsDead.
            // Only age separates a session still mid-startup (fresh) from a dead empty husk (old).
            string fresh = Path.Combine(recDir, "fresh01");
            Directory.CreateDirectory(fresh);

            string aged = Path.Combine(recDir, "aged01");
            Directory.CreateDirectory(aged);
            var backdated = DateTime.UtcNow - TimeSpan.FromMinutes(30);
            Directory.SetCreationTimeUtc(aged, backdated);
            Directory.SetLastWriteTimeUtc(aged, backdated);

            new StorageHygiene(recDir, scratchDir, new RecoveryOptions(), ImagingProcess.DefaultApplicationName).Sweep();

            Assert.True(Directory.Exists(fresh)); // nascent session: protected by the grace window
            Assert.False(Directory.Exists(aged)); // aged-out empty husk: reclaimed
        }
        finally
        {
            Directory.Delete(recDir, true);
            Directory.Delete(scratchDir, true);
        }
    }

    [Fact]
    public void Sweep_YoungOrphanScratch_WithinGrace_IsPreserved()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-hyg-").FullName;
        string scratchDir = Directory.CreateTempSubdirectory("darkraise-imaging-scr-").FullName;
        try
        {
            // No session directory for either, so both scratch files read as orphaned; only age tells a
            // just-started session's scratch from a truly abandoned one.
            string fresh = Path.Combine(scratchDir, "darkraise-imaging-scratch-freshscr.dat");
            File.WriteAllBytes(fresh, new byte[16]);

            string aged = Path.Combine(scratchDir, "darkraise-imaging-scratch-agedscr00.dat");
            File.WriteAllBytes(aged, new byte[16]);
            var backdated = DateTime.UtcNow - TimeSpan.FromMinutes(30);
            File.SetCreationTimeUtc(aged, backdated);
            File.SetLastWriteTimeUtc(aged, backdated);

            new StorageHygiene(recDir, scratchDir, new RecoveryOptions(), ImagingProcess.DefaultApplicationName).Sweep();

            Assert.True(File.Exists(fresh)); // nascent session's scratch: protected
            Assert.False(File.Exists(aged)); // abandoned scratch: reclaimed
        }
        finally
        {
            Directory.Delete(recDir, true);
            Directory.Delete(scratchDir, true);
        }
    }

    // ---- EngineRuntime wiring: startup sweep -----------------------------------------------------------

    [Fact]
    public async Task EngineRuntime_Create_StartupSweep_RemovesDeadSessionLitter()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-hyg-").FullName;
        HygieneFixtures.DeadSessionWithScratch(recDir, recDir, sessionId: "dead03");
        try
        {
            await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions
                {
                    WorkerThreads = 1,
                    Gpu = GpuMode.Off,
                    Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
                }
            );
            e.RunHygieneSweepForTests(); // deterministic: bypass the background queue and the real timer

            Assert.False(Directory.Exists(Path.Combine(recDir, "dead03")));
        }
        finally
        {
            Directory.Delete(recDir, true);
        }
    }

    // Every live session costs the sweep a retried probe, so a hundred of them keep one sweep busy for seconds.
    // Disposing the engine must stop that sweep rather than wait out WorkerPool's join timeout behind it.
    [Fact]
    [Trait("Category", "Timing")]
    public async Task DisposeAsync_DuringASlowStartupSweep_ReturnsPromptly()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-hyg-").FullName;
        var held = new List<SessionLock>();
        try
        {
            for (int i = 0; i < 100; i++)
            {
                string sessionDir = Directory.CreateDirectory(Path.Combine(recDir, $"live{i:D3}")).FullName;
                held.Add(SessionLock.Acquire(Path.Combine(sessionDir, "session.lock")));
            }
            var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions
                {
                    WorkerThreads = 1,
                    Gpu = GpuMode.Off,
                    Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
                }
            );
            await Task.Delay(300, TestContext.Current.CancellationToken); // the startup sweep is now probing live locks

            var watch = System.Diagnostics.Stopwatch.StartNew();
            await e.DisposeAsync();
            watch.Stop();

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"DisposeAsync took {watch.Elapsed.TotalMilliseconds:F0} ms");
        }
        finally
        {
            foreach (var sessionLock in held)
                sessionLock.Dispose();
            Directory.Delete(recDir, true);
        }
    }
}
