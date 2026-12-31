using Darkraise.Imaging;
using Darkraise.Imaging.Diagnostics;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats;

// Atomic .dfp save (doc 10 §Atomic & incremental save): write a temp file inside the SAME directory as
// the destination (so the final step is a same-volume rename, hence atomic on NTFS), checkpoint right
// before each crash-sensitive step, then rename over the destination. On ANY failure the temp file is
// removed and the destination is left byte-identical — a partially-written temp file must never become
// visible under the final name, and a failed save must never corrupt the previously-saved one.
// The verification identity of one caller of AtomicFile.Replace. VerificationHooks keeps ONE global hit
// counter per id, so every subsystem that writes atomically needs its OWN ids or an armed injection is
// consumed by whichever writer reaches the counter first.
//
// The earlier answer to this was to serialize the bystanders into the VerificationHooks xUnit collection.
// That cannot hold: the recovery store writes from the AUTOSAVE TIMER of an engine owned by whatever test
// is running in a parallel collection, and no collection attribute serializes a timer. Splitting the ids
// makes an armed fault reachable only by the subsystem under test, which the collection already serializes.
internal sealed record AtomicWriteChannel(string TempWrite, string TempWritten, string PreRename)
{
    public static readonly AtomicWriteChannel Save = Of("save");
    public static readonly AtomicWriteChannel Recovery = Of("recovery");
    public static readonly AtomicWriteChannel Export = Of("export");
    public static readonly AtomicWriteChannel Preset = Of("preset");
    public static readonly AtomicWriteChannel PresetBackup = Of("preset-backup");

    private static AtomicWriteChannel Of(string prefix) =>
        new($"{prefix}.temp-write", $"{prefix}.temp-written", $"{prefix}.pre-rename");
}

/// <summary>Replaces a file with new bytes so that a reader sees the old file or the new one, never a torn one.</summary>
/// <remarks>
/// The bytes are flushed to a temporary file beside the destination, which is then renamed over it; the rename
/// is atomic on every supported OS. The rename itself is not flushed, because .NET has no portable directory
/// flush: a power cut right after a save can leave the previous version, on Windows when the destination did
/// not exist yet and on Linux and macOS always. Who may use the destination stays: its access list on Windows, its
/// mode elsewhere, where the replace is a plain rename of a freshly created file, which has the owner and the group
/// of a new one.
/// </remarks>
internal static class AtomicFile
{
    // channel is required rather than defaulted: a new caller silently inheriting the document-save ids is
    // exactly the collision this parameter exists to prevent.
    // faultScope identifies WHICH writer this is (an engine session, a recovery document), so an armed fault
    // can be narrowed past the channel to one of them. Channels stop subsystems colliding; the scope stops
    // two engines on the same channel colliding. Null means "unscoped", which every armed fault still matches.
    public static void Replace(
        string finalPath,
        ReadOnlySpan<byte> bytes,
        AtomicWriteChannel channel,
        string? faultScope = null
    ) => Replace(finalPath, bytes, static (file, content) => file.Write(content), bytes.Length, channel, faultScope);

    // For content too large to build in memory first: `write` streams it into the temporary file, which can seek.
    // An exception it throws leaves the destination as it was.
    public static void Replace(string finalPath, Action<Stream> write, AtomicWriteChannel channel, string? faultScope = null)
    {
        ArgumentNullException.ThrowIfNull(write);
        Replace(finalPath, write, static (file, action) => action(file), 0, channel, faultScope);
    }

    private static void Replace<TContent>(
        string finalPath,
        TContent content,
        Action<FileStream, TContent> write,
        long neededBytes,
        AtomicWriteChannel channel,
        string? faultScope
    )
        where TContent : allows ref struct
    {
        ArgumentNullException.ThrowIfNull(finalPath);
        ArgumentNullException.ThrowIfNull(channel);
        string fullPath = Path.GetFullPath(finalPath);
        string? tmp = null;

        try
        {
            using (FileStream file = FileReplacement.CreateBeside(fullPath))
            {
                tmp = file.Name;
                WriteTemp(file, content, write, ref neededBytes, channel, faultScope);
            }

            VerificationHooks.Checkpoint(channel.TempWritten);
            VerificationHooks.Checkpoint(channel.PreRename);
            Rename(tmp, fullPath);
        }
        catch (Exception ex)
        {
            if (tmp is not null)
                SafeDelete(tmp);
            throw Translate(ex, fullPath, neededBytes);
        }
    }

    // neededBytes grows to what was written when the content's size was not known before.
    private static void WriteTemp<TContent>(
        FileStream fs,
        TContent content,
        Action<FileStream, TContent> write,
        ref long neededBytes,
        AtomicWriteChannel channel,
        string? faultScope
    )
        where TContent : allows ref struct
    {
        // Per-channel fault id. Distinct from doc-01's ScratchFile "scratch.write" for the same reason it
        // is now distinct per caller: VerificationHooks keeps one global hit counter per id, so any shared
        // id lets two writers consume each other's Nth injection across threads (phantom disk-full on one,
        // a lost hit on the other).
        if (VerificationHooks.FaultPoint(channel.TempWrite, faultScope, out int err))
            throw new IOException($"Injected {channel.TempWrite} fault", IoErrors.ToHResult(err));
        try
        {
            write(fs, content);
        }
        finally
        {
            neededBytes = Math.Max(neededBytes, fs.Position);
        }
        fs.Flush(flushToDisk: true); // FlushFileBuffers: bytes are physically committed before the checkpoint
    }

    // File.Replace needs a destination to replace; without one, or if it vanished meanwhile, a plain move does.
    private static void Rename(string tmp, string finalPath)
    {
        try
        {
            File.Replace(tmp, finalPath, destinationBackupFileName: null);
        }
        catch (FileNotFoundException)
        {
            File.Move(tmp, finalPath, overwrite: true);
        }
    }

    internal static Exception Translate(Exception ex, string finalPath, long neededBytes) =>
        ex switch
        {
            IOException io when IoErrors.Classify(io) == IoFailure.DiskFull => new DiskFullException(
                FreeBytes(finalPath),
                neededBytes
            ),
            IOException io when IoErrors.Classify(io) == IoFailure.InUse => new FileInUseException(finalPath),
            UnauthorizedAccessException => new ReadOnlyDestinationException(finalPath),
            _ => ex,
        };

    private static long FreeBytes(string finalPath)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(finalPath)!).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static void SafeDelete(string path)
    {
        try
        {
            File.Delete(path); // no-op if the temp file never got created
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
