using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Diagnostics;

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

    private static AtomicWriteChannel Of(string prefix) =>
        new($"{prefix}.temp-write", $"{prefix}.temp-written", $"{prefix}.pre-rename");
}

internal static partial class AtomicFile
{
    private const int ErrorSharingViolation = 0x20;
    private const int ErrorLockViolation = 0x21;
    private const int ErrorDiskFull = 0x70;

    private const uint MoveFileReplaceExisting = 0x1;
    private const uint MoveFileWriteThrough = 0x8;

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
    )
    {
        ArgumentNullException.ThrowIfNull(finalPath);
        ArgumentNullException.ThrowIfNull(channel);
        string fullPath = Path.GetFullPath(finalPath);
        string dir = Path.GetDirectoryName(fullPath)!;
        string tmp = Path.Combine(dir, $"{Path.GetFileName(fullPath)}.tmp-{Guid.NewGuid():N}");

        try
        {
            WriteTemp(tmp, bytes, channel, faultScope);
            VerificationHooks.Checkpoint(channel.TempWritten);
            VerificationHooks.Checkpoint(channel.PreRename);
            Rename(tmp, fullPath);
        }
        catch (Exception ex)
        {
            SafeDelete(tmp);
            throw Translate(ex, fullPath, bytes.Length);
        }
    }

    private static void WriteTemp(
        string tmp,
        ReadOnlySpan<byte> bytes,
        AtomicWriteChannel channel,
        string? faultScope
    )
    {
        using var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        // Per-channel fault id. Distinct from doc-01's ScratchFile "scratch.write" for the same reason it
        // is now distinct per caller: VerificationHooks keeps one global hit counter per id, so any shared
        // id lets two writers consume each other's Nth injection across threads (phantom disk-full on one,
        // a lost hit on the other).
        if (VerificationHooks.FaultPoint(channel.TempWrite, faultScope, out int err))
            throw new IOException($"Injected {channel.TempWrite} fault", MakeHResult(err));
        fs.Write(bytes);
        fs.Flush(flushToDisk: true); // FlushFileBuffers: bytes are physically committed before the checkpoint
    }

    private static void Rename(string tmp, string finalPath)
    {
        if (File.Exists(finalPath))
        {
            File.Replace(tmp, finalPath, destinationBackupFileName: null);
            return;
        }
        if (!MoveFileEx(tmp, finalPath, MoveFileReplaceExisting | MoveFileWriteThrough))
        {
            int error = Marshal.GetLastWin32Error();
            throw new IOException(
                $"MoveFileEx failed with Win32 error {error}.",
                MakeHResult(error)
            );
        }
    }

    private static Exception Translate(Exception ex, string finalPath, long neededBytes) =>
        ex switch
        {
            IOException io when (io.HResult & 0xFFFF) == ErrorDiskFull => new DiskFullException(
                FreeBytes(finalPath),
                neededBytes
            ),
            IOException io
                when (io.HResult & 0xFFFF) is ErrorSharingViolation or ErrorLockViolation =>
                new FileInUseException(finalPath),
            UnauthorizedAccessException => new ReadOnlyDestinationException(finalPath),
            _ => ex,
        };

    private static long FreeBytes(string finalPath)
    {
        string dir = Path.GetDirectoryName(finalPath)!;
        return GetDiskFreeSpaceEx(dir, out ulong freeAvailable, out _, out _)
            ? (long)freeAvailable
            : 0;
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

    private static int MakeHResult(int win32Error) =>
        unchecked((int)(0x80070000u | (uint)win32Error));

    [LibraryImport(
        "kernel32.dll",
        EntryPoint = "MoveFileExW",
        StringMarshalling = StringMarshalling.Utf16,
        SetLastError = true
    )]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MoveFileEx(string existingFileName, string newFileName, uint flags);

    [LibraryImport(
        "kernel32.dll",
        EntryPoint = "GetDiskFreeSpaceExW",
        StringMarshalling = StringMarshalling.Utf16,
        SetLastError = true
    )]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetDiskFreeSpaceEx(
        string directoryName,
        out ulong freeBytesAvailable,
        out ulong totalBytes,
        out ulong totalFreeBytes
    );
}
