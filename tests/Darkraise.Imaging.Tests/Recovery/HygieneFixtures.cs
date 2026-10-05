using Darkraise.Imaging.Recovery;
using Darkraise.Imaging.Tests.Formats;

namespace Darkraise.Imaging.Tests.Recovery;

// Test-only fixture builders for HygieneTests: builds on-disk session/store shapes directly, the same way
// RelaunchTests.SeedDeadDirtySession does, rather than through a live EngineRuntime — a "dead" session
// fixture never acquires session.lock at all, which SessionLock.IsDead reads as dead exactly like a
// released one (mirrors a crash before session.lock was ever opened).
internal static class HygieneFixtures
{
    // Well past StorageHygiene's 10-minute nascent-session grace window: a freshly built fixture would
    // otherwise read as a session still mid-startup and be left alone by the sweep. These fixtures model a
    // session that died and has been sitting on disk, so their artifacts are aged to match.
    private static readonly TimeSpan AgedPastGrace = TimeSpan.FromMinutes(30);

    // Backdates both timestamps the sweep's grace check reads (creation and last-write). Applied last,
    // after every write that would otherwise bump last-write back to now.
    private static void AgeArtifact(string path)
    {
        DateTime when = DateTime.UtcNow - AgedPastGrace;
        if (Directory.Exists(path))
        {
            Directory.SetCreationTimeUtc(path, when);
            Directory.SetLastWriteTimeUtc(path, when);
        }
        else
        {
            File.SetCreationTimeUtc(path, when);
            File.SetLastWriteTimeUtc(path, when);
        }
    }

    // A dead session with one CLEAN store (StampClean'd to its own head generation) plus a stray scratch
    // file named after the same session id — the shape Sweep must reclaim unconditionally: no unsaved
    // work, and the real .dfp save (implied by "clean") already covers this document.
    internal static void DeadSessionWithScratch(
        string recoveryRoot,
        string scratchRoot,
        string sessionId
    )
    {
        string sessionDir = Path.Combine(recoveryRoot, sessionId);
        Directory.CreateDirectory(sessionDir);

        var (_, revision) = TestDocs.TwoLayerRgb8(px: 64);
        try
        {
            var store = new RecoveryStore(sessionDir, Guid.NewGuid());
            int generation = store.WriteSnapshot(revision, lastSnapshotted: null);
            store.StampClean(generation);
        }
        finally
        {
            revision.Release();
        }

        Directory.CreateDirectory(scratchRoot);
        string scratchFile = Path.Combine(scratchRoot, $"darkfoto-scratch-{sessionId}.dat");
        File.WriteAllBytes(scratchFile, new byte[16]);

        AgeArtifact(sessionDir);
        AgeArtifact(scratchFile);
    }

    // A live session: session.lock is held for the fixture's own lifetime (the caller disposes it), and
    // its one store is StampClean'd too — isolating the "live" exemption from the separate "dirty"
    // exemption, since a caller testing "never touch a live session" wants a store that could ONLY survive
    // hygiene because it is live, not because it also happens to be dirty.
    internal static void LiveSessionWithHeldLock(
        string recoveryRoot,
        string scratchRoot,
        string sessionId,
        out SessionLock heldLock
    )
    {
        string sessionDir = Path.Combine(recoveryRoot, sessionId);
        Directory.CreateDirectory(sessionDir);
        heldLock = SessionLock.Acquire(Path.Combine(sessionDir, "session.lock"));

        var (_, revision) = TestDocs.TwoLayerRgb8(px: 64);
        try
        {
            var store = new RecoveryStore(sessionDir, Guid.NewGuid());
            int generation = store.WriteSnapshot(revision, lastSnapshotted: null);
            store.StampClean(generation);
        }
        finally
        {
            revision.Release();
        }

        Directory.CreateDirectory(scratchRoot);
        File.WriteAllBytes(
            Path.Combine(scratchRoot, $"darkfoto-scratch-{sessionId}.dat"),
            new byte[16]
        );
    }

    // A dead session whose one store is genuinely DIRTY (never stamped clean) — the retention-days arm of
    // Sweep is the only path allowed to remove this, and only once it has aged past RecoveryRetentionDays.
    internal static string DeadSessionWithDirtyStore(
        string recoveryRoot,
        string sessionId,
        out Guid docGuid
    )
    {
        string sessionDir = Path.Combine(recoveryRoot, sessionId);
        Directory.CreateDirectory(sessionDir);
        docGuid = Guid.NewGuid();

        var (_, revision) = TestDocs.TwoLayerRgb8(px: 64);
        try
        {
            new RecoveryStore(sessionDir, docGuid).WriteSnapshot(revision, lastSnapshotted: null);
        }
        finally
        {
            revision.Release();
        }
        AgeArtifact(sessionDir);
        return sessionDir;
    }
}
