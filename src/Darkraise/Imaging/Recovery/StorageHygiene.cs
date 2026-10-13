using Darkraise.Imaging;
using Darkraise.Imaging.Diagnostics;

namespace Darkraise.Imaging.Recovery;

// Storage hygiene sweep (doc 11 §Hygiene & caps, FR-HIST-05): the backstop that keeps the recovery
// directory and scratch directory bounded over time. Runs at engine startup and periodically thereafter
// (EngineRuntime wiring). Every deletion this type performs is gated on SessionLock.IsDead first — a live
// session (this process's own, or a concurrently running instance sharing the same directories) is never
// touched, mirroring RecoveryManager.ScanAsync's own liveness filter.
internal sealed class StorageHygiene(string recoveryRoot, string scratchRoot, RecoveryOptions options, string applicationName)
{
    private readonly string _scratchPrefix = ApplicationPaths.ScratchFilePrefix(applicationName);
    private const string ScratchSuffix = ".dat";
    private const long TwoGiB = 2L * 1024 * 1024 * 1024;
    private const int MaxHealthyChunkCount = 64;
    private const double MaxHealthyDeadChunkRatio = 0.5;

    // A session directory is created an instant before its session.lock is acquired inside it, and a
    // scratch file is created earlier still (EngineRuntime builds ScratchFile before RecoveryManager takes
    // the lock). In those windows the artifact exists but no lock does, which SessionLock.IsDead — and so
    // this sweep — cannot distinguish from a long-dead empty husk: a MISSING lock reads as dead. Age is the
    // only discriminator. Anything younger than this window is treated as a session still mid-startup and
    // left alone, so a concurrently starting engine (a second app instance, or a parallel test) never has
    // its nascent session reclaimed out from under it. Ten minutes dwarfs the real gap (sub-millisecond)
    // while barely delaying reclamation of a genuinely dead husk.
    private static readonly TimeSpan NascentGrace = TimeSpan.FromMinutes(10);

    public event Action<StorageHealthChangedEventArgs>? StorageHealthChanged;

    // Cancellation stops the sweep between directories or files: every deletion is decided per item, so a
    // partial sweep leaves nothing half-done, and the cap check returns before acting on a partial total.
    public void Sweep(CancellationToken ct = default)
    {
        SweepDeadSessionStores(ct);
        SweepOrphanScratchFiles(ct);
        EnforceGlobalCap(ct);
    }

    // doc 11 §Hygiene & caps (Task 21): dead-chunk ratio over half, or an unbounded chunk count, means
    // this store's generation files have accumulated to where a compaction pass (rewriting the head
    // generation's tiles into a single fresh file) would pay for itself. This is a PREDICATE only —
    // running that rewrite is out of this task's scope.
    //
    // CA1822: kept as an instance method (not static) because it belongs to StorageHygiene's public
    // surface alongside Sweep/CheckLowDisk (doc 11's sketch), not to RecoveryStore itself — a caller
    // already holding a StorageHygiene reference to check a store never needs a second, static-only entry
    // point.
#pragma warning disable CA1822
    public bool ShouldCompact(RecoveryStore store)
    {
        RecoveryStoreChunkStats stats;
        try
        {
            stats = store.GetChunkStats();
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        if (stats.ChunkCount == 0)
            return false;
        double deadRatio = (double)stats.DeadChunkCount / stats.ChunkCount;
        return deadRatio > MaxHealthyDeadChunkRatio || stats.ChunkCount > MaxHealthyChunkCount;
    }
#pragma warning restore CA1822

    // Warns before the hard-failure path (ScratchStorageException, doc 01) ever triggers: raised from
    // filesystem capacity alone, never from an actual write failure. "90% of its cap" reads as 90% of the
    // scratch drive's own total capacity — this type carries no live ScratchFile/MemoryManager reference
    // (only filesystem roots), so the drive's own size is the only capacity fact available to it.
    public void CheckLowDisk()
    {
        long recoveryFree = ResolveFreeSpace(recoveryRoot);
        long recoveryFloor = Math.Max(TwoGiB, TotalSpace(recoveryRoot) / 20); // max(2 GiB, 5%)

        long scratchFree = ResolveFreeSpace(scratchRoot);
        long scratchTotal = TotalSpace(scratchRoot);
        long scratchFloor = Math.Max(TwoGiB, scratchTotal / 20);

        bool lowFreeSpace = recoveryFree < recoveryFloor || scratchFree < scratchFloor;
        bool scratchNearCap = scratchTotal > 0 && scratchFree < scratchTotal / 10; // 90% used == 10% free

        if (lowFreeSpace || scratchNearCap)
            Raise(
                StorageHealthKind.LowDisk,
                $"Low disk: {recoveryFree} bytes free on the recovery drive, {scratchFree} bytes free on the scratch drive.",
                recoveryRoot
            );
    }

    private void SweepDeadSessionStores(CancellationToken ct)
    {
        if (!Directory.Exists(recoveryRoot))
            return;
        DateTime nowUtc = DateTime.UtcNow;
        foreach (var sessionDir in SafeDirectories(recoveryRoot))
        {
            if (ct.IsCancellationRequested)
                return;
            if (!SessionLock.IsDead(Path.Combine(sessionDir, "session.lock")))
                continue; // live session: never touched, whole directory skipped

            if (IsWithinGrace(sessionDir, nowUtc))
                continue; // still-startup session (dir created, lock not yet acquired): give it time

            foreach (var docDir in SafeDirectories(sessionDir))
            {
                if (!Guid.TryParseExact(Path.GetFileName(docDir), "N", out var docGuid))
                    continue; // not a recovery-store directory — ignore anything stray
                TryPurgeCleanOrExpiredStore(sessionDir, docDir, docGuid);
            }

            TryDeleteEmptiedSessionDirectory(sessionDir);
        }
    }

    // A store is removed when it is Clean (no unsaved work — always safe, regardless of age) or once its
    // last snapshot is older than RecoveryRetentionDays (dirty or unreadable alike: past the retention
    // window a candidate is treated as abandoned, per doc 11 — this is the ONE deletion path that may
    // drop dirty data, distinct from EnforceGlobalCap's never-drop-dirty cap rule below).
    private void TryPurgeCleanOrExpiredStore(string sessionDir, string docDir, Guid docGuid)
    {
        RecoveryStoreProbe probe;
        try
        {
            probe = new RecoveryStore(sessionDir, docGuid).Probe();
        }
        catch (IOException)
        {
            return;
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }

        bool clean = probe.State == RecoveryStoreState.Clean;
        bool expired = DateTime.UtcNow - probe.LastSnapshotUtc > TimeSpan.FromDays(options.RecoveryRetentionDays);
        if (!clean && !expired)
            return; // dirty/unreadable, still within retention: kept for the relaunch recovery flow

        TryDeleteDirectory(docDir);
        // NFR-09 log entry: the engine has no logging framework (only counters and events), so the
        // verification-mark mechanism is the closest existing analog to a durable, inspectable trace of
        // this deletion — a no-op unless the application's marks variable (ApplicationPaths.MarksVariable) is
        // set, same as every other mark.
        VerificationHooks.Mark($"hygiene.retention-delete:{docGuid:N}");
    }

    private static void TryDeleteEmptiedSessionDirectory(string sessionDir)
    {
        if (!Directory.Exists(sessionDir))
            return;
        foreach (var remaining in SafeDirectories(sessionDir))
            return; // at least one store subdirectory survived the sweep above: keep the session shell
        TryDeleteDirectory(sessionDir); // nothing left but loose files (e.g. a stale session.lock)
    }

    private void SweepOrphanScratchFiles(CancellationToken ct)
    {
        if (!Directory.Exists(scratchRoot))
            return;
        DateTime nowUtc = DateTime.UtcNow;
        foreach (var file in SafeFiles(scratchRoot, _scratchPrefix + "*" + ScratchSuffix))
        {
            if (ct.IsCancellationRequested)
                return;
            string name = Path.GetFileName(file);
            int idLength = name.Length - _scratchPrefix.Length - ScratchSuffix.Length;
            if (idLength <= 0)
                continue;
            // A scratch file exists before its session takes the lock, so a just-started session's scratch
            // reads as orphaned too. Its own FileShare.None handle already blocks the delete below, but the
            // same age guard as the session sweep keeps this from even trying (and covers any future
            // scratch that is not held open for its whole lifetime).
            if (IsWithinGrace(file, nowUtc))
                continue;
            string sessionId = name.Substring(_scratchPrefix.Length, idLength);
            if (SessionLock.IsDead(Path.Combine(recoveryRoot, sessionId, "session.lock")))
                TryDeleteFile(file);
        }
    }

    // Young by EITHER timestamp counts as within the grace window: a just-created artifact, or one whose
    // contents were just written, must be protected — deletion requires BOTH to have aged out. A missing
    // path reports an ancient sentinel time here (File.GetCreationTimeUtc does not throw), which correctly
    // reads as "not young". Works for both a session directory and a scratch file.
    private static bool IsWithinGrace(string path, DateTime nowUtc)
    {
        DateTime created = File.GetCreationTimeUtc(path);
        DateTime written = File.GetLastWriteTimeUtc(path);
        DateTime youngest = created > written ? created : written;
        return nowUtc - youngest < NascentGrace;
    }

    // doc 11 §Hygiene & caps: over MaxRecoveryStoreBytes, drop CLEAN dead-session snapshots first (oldest
    // first, since those are the least likely to still matter), never a dirty one and never a live
    // session's own store — if clean snapshots alone cannot bring the total back under the cap, stop
    // deleting and raise RecoveryNearCap instead of reaching for dirty data.
    //
    // A live session's own stores are NEVER Probe()'d here (only byte-counted): Probe() reads
    // current.json's CONTENT, and that file is exactly what a live session's own autosave is, at any
    // moment, mid-AtomicFile.Replace on — a concurrent content-read there is a real sharing-violation
    // race against the session's own writer, not a hypothetical one. A live store is never a deletion
    // candidate regardless, so its Clean/Dirty state is never needed.
    private void EnforceGlobalCap(CancellationToken ct)
    {
        if (!Directory.Exists(recoveryRoot))
            return;

        long total = 0;
        var candidates = new List<StoreEntry>();
        foreach (var sessionDir in SafeDirectories(recoveryRoot))
        {
            if (ct.IsCancellationRequested)
                return;
            bool dead = SessionLock.IsDead(Path.Combine(sessionDir, "session.lock"));
            foreach (var docDir in SafeDirectories(sessionDir))
            {
                if (!Guid.TryParseExact(Path.GetFileName(docDir), "N", out var docGuid))
                    continue;
                var store = new RecoveryStore(sessionDir, docGuid);

                if (!dead)
                {
                    total += SafeComputeStoreBytes(store);
                    continue;
                }

                RecoveryStoreProbe probe;
                try
                {
                    probe = store.Probe();
                }
                catch (IOException)
                {
                    continue;
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }
                total += probe.StoreBytes;
                if (probe.State == RecoveryStoreState.Clean)
                    candidates.Add(new StoreEntry(docDir, probe.LastSnapshotUtc, probe.StoreBytes));
            }
        }

        if (total <= options.MaxRecoveryStoreBytes)
            return;

        candidates.Sort((a, b) => a.LastSnapshotUtc.CompareTo(b.LastSnapshotUtc));
        foreach (var candidate in candidates)
        {
            if (ct.IsCancellationRequested)
                return;
            if (total <= options.MaxRecoveryStoreBytes)
                break;
            TryDeleteDirectory(candidate.DocDir);
            total -= candidate.Bytes;
        }

        if (total > options.MaxRecoveryStoreBytes)
            Raise(
                StorageHealthKind.RecoveryNearCap,
                $"Recovery storage is {total} bytes, over the {options.MaxRecoveryStoreBytes} byte cap "
                    + "even after dropping every reclaimable clean snapshot.",
                recoveryRoot
            );
    }

    private static long SafeComputeStoreBytes(RecoveryStore store)
    {
        try
        {
            return store.ComputeStoreBytesForHygiene();
        }
        catch (IOException)
        {
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private readonly record struct StoreEntry(string DocDir, DateTime LastSnapshotUtc, long Bytes);

    private void Raise(StorageHealthKind kind, string message, string? path) =>
        StorageHealthChanged?.Invoke(new StorageHealthChangedEventArgs(kind, message, path));

    // Disk-capacity probes are best-effort warning signals, never the hard-failure path (that is
    // ScratchStorageException, raised from an actual write) — any failure to read drive info here
    // degrades to "cannot tell, so do not warn" rather than throwing out of a startup/periodic sweep.
    private static long ResolveFreeSpace(string path)
    {
        if (VerificationHooks.FaultPoint("disk.free-space", out int injected))
            return injected;
        try
        {
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return long.MaxValue;
        }
    }

    private static long TotalSpace(string path)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).TotalSize;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static string[] SafeDirectories(string path)
    {
        try
        {
            return Directory.GetDirectories(path);
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string[] SafeFiles(string path, string searchPattern)
    {
        try
        {
            return Directory.GetFiles(path, searchPattern);
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static void TryDeleteDirectory(string dir)
    {
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (IOException) { } // covers DirectoryNotFoundException too (already gone is fine)
        catch (UnauthorizedAccessException) { }
    }

    private static void TryDeleteFile(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
