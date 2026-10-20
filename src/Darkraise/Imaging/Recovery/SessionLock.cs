using Darkraise.Imaging.Formats;

namespace Darkraise.Imaging.Recovery;

// Session liveness marker (doc 11 §Recovery-on-relaunch flow step 1, Task 20). Held open exclusively for
// the whole lifetime of the owning EngineRuntime (acquired where RecoveryManager creates the session
// directory; released by EngineRuntime's dispose path via RecoveryManager.Shutdown).
//
// Windows drops every open file handle when a process is killed (TerminateProcess / a SIGKILL-equivalent)
// without running any managed Dispose or finalizer — the OS itself tears the handle down, and with it the
// FileShare.None exclusivity. The lock FILE is left behind (nothing here uses DeleteOnClose), but it
// becomes openable again the instant the process is gone. That is exactly what makes IsDead authoritative
// rather than a heuristic: "openable exclusively" and "no live holder" are the same fact on this platform,
// for both a crash and a clean shutdown (which reaches the same state by disposing the handle instead).
// Linux and macOS differ: see the remarks below, where an flock that is skipped makes IsDead a heuristic.
/// <summary>The session liveness marker: a lock file its engine holds open exclusively for as long as it lives.</summary>
/// <remarks>
/// On Linux and macOS .NET implements <see cref="FileShare.None"/> with an advisory <c>flock</c>, and skips it
/// when <c>DOTNET_SYSTEM_IO_DISABLEFILELOCKING</c> is set or the filesystem does not support locks. There
/// <see cref="IsDead"/> reads a live session as dead.
/// </remarks>
internal sealed class SessionLock : IDisposable
{
    private readonly FileStream _stream;

    private SessionLock(FileStream stream) => _stream = stream;

    // A caller creates the session directory and then acquires this lock inside it as two separate steps
    // (RecoveryManager's ctor). In the gap between them the directory exists but holds no lock, which a
    // concurrent StorageHygiene sweep — this process's own, another running instance's, or one from an
    // older engine build with no grace window — cannot tell apart from a dead empty husk, so it may delete
    // the directory out from under this acquire. Heal that race deterministically: if the open fails
    // because the containing directory vanished, re-create it and retry. The window is sub-millisecond, so
    // a couple of attempts always wins; after that, rethrow rather than spin.
    private const int MaxAcquireAttempts = 3;

    public static SessionLock Acquire(string lockPath)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                var stream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                return new SessionLock(stream);
            }
            catch (Exception ex)
                when (attempt < MaxAcquireAttempts && ex is DirectoryNotFoundException or FileNotFoundException or IOException)
            {
                // Vanished-parent shapes Windows can surface for a directory deleted mid-open. The lock
                // path is unique to this session, so there is no legitimate sharing contender here — the
                // only way this open fails is the directory going away. Re-create it and loop.
                string? dir = Path.GetDirectoryName(lockPath);
                if (dir is not null)
                    Directory.CreateDirectory(dir);
            }
        }
    }

    // A sharing violation on the probe has two possible sources that must be told apart, and elapsed time
    // is the only discriminator. A REAL live session holds its session.lock open (FileShare.None) for the
    // whole session lifetime, so its lock keeps violating no matter how long we wait. A TRANSIENT collision
    // — another engine-owned probe (a concurrent hygiene sweep, or a sibling engine sharing this recovery
    // root) momentarily holding the SAME dead session's lock during its own exclusive open — releases in
    // microseconds. Retrying the open a few times a few milliseconds apart lets the transient case succeed
    // (correctly reading the session as dead) while the live case still violates on every attempt
    // (correctly staying alive). The gap is a probe-open's microseconds versus an entire session lifetime,
    // so a small fixed backoff separates the two with a very wide margin; the only added latency falls on
    // this collision-or-live path and is bounded by the attempt count times the backoff.
    private const int MaxProbeAttempts = 3;
    private static readonly TimeSpan ProbeRetryBackoff = TimeSpan.FromMilliseconds(25);

    // Authoritative liveness probe: a session is dead exactly when its lock file can be opened
    // exclusively. A missing lock file (never created, or its whole session directory already cleaned up)
    // reads as dead too — there is no handle anywhere to contend with.
    public static bool IsDead(string lockPath)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using var probe = new FileStream(lockPath, FileMode.Open, FileAccess.Read, FileShare.None);
                return true;
            }
            catch (FileNotFoundException)
            {
                return true;
            }
            catch (DirectoryNotFoundException)
            {
                return true;
            }
            catch (IOException ex) when (attempt < MaxProbeAttempts && IsSharingViolation(ex))
            {
                Thread.Sleep(ProbeRetryBackoff); // transient collision: wait for the other handle to drop, then retry
            }
            catch (IOException)
            {
                // A live session's own held handle keeps violating past every retry, or this is some other
                // I/O error we cannot interpret — either way stay conservatively alive, so a live session's
                // store is never offered for recovery or discard.
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                // Cannot tell either way; treat as alive so a permissions glitch never causes a live
                // session's own store to be offered for recovery or discard.
                return false;
            }
        }
    }

    // A FileShare.None open conflict, which each OS reports its own way (IoErrors).
    private static bool IsSharingViolation(IOException ex) => IoErrors.Classify(ex) == IoFailure.InUse;

    public void Dispose() => _stream.Dispose();
}
