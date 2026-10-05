using System.Text.Json;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Recovery;

namespace Darkraise.Imaging.Tests.Recovery;

// Reads a recovery store's current.json pointer straight off disk, the same way a future recovery-scan
// (Task 20) would, without going through RecoveryManager's own in-memory state — so these tests prove the
// on-disk contract, not just the in-process bookkeeping. The session-id path segment is not known to the
// caller, so the document's store directory (named by its guid, doc 11's layout) is located by a recursive
// search rooted at the configured RecoveryDirectory.
internal static class RecoveryProbe
{
    internal static bool IsDirtyCandidate(string recoveryRoot, DocumentId id)
    {
        if (!TryFindStoreDirectory(recoveryRoot, id, out string storeDir))
            return false; // no store for this document at all: nothing to recover from, so not a candidate
        string pointerPath = Path.Combine(storeDir, "current.json");
        if (!File.Exists(pointerPath))
            return false;
        byte[] bytes = ReadAllBytesTolerant(pointerPath);
        var pointer = JsonSerializer.Deserialize(bytes, RecoveryJsonContext.Default.CurrentPointer);
        return pointer is not null && pointer.CleanAtGeneration != pointer.Generation;
    }

    // current.json is swapped under the reader by the engine's atomic AtomicFile.Replace pointer swap,
    // which briefly locks it: a naked read racing that rename gets ERROR_SHARING_VIOLATION (0x20) /
    // ERROR_LOCK_VIOLATION (0x21). The real recovery scan this probe simulates tolerates that window
    // (SessionLock's IsSharingViolation retry) — mirror it so the probe measures the on-disk contract,
    // not the rename instant.
    private static byte[] ReadAllBytesTolerant(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return File.ReadAllBytes(path);
            }
            catch (IOException ex) when (attempt < 40 && (ex.HResult & 0xFFFF) is 0x20 or 0x21)
            {
                Thread.Sleep(25);
            }
        }
    }

    internal static bool TryFindStoreDirectory(
        string recoveryRoot,
        DocumentId id,
        out string storeDir
    )
    {
        string name = id.Value.ToString("N");
        if (Directory.Exists(recoveryRoot))
            foreach (
                var dir in Directory.EnumerateDirectories(
                    recoveryRoot,
                    name,
                    SearchOption.AllDirectories
                )
            )
            {
                storeDir = dir;
                return true;
            }
        storeDir = "";
        return false;
    }
}
