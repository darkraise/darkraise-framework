using System.IO.MemoryMappedFiles;
using Darkraise.Imaging.Diagnostics;

namespace Darkraise.Imaging.Memory;

internal sealed class ScratchFile : IDisposable
{
    private const long SegmentBytes = 64L * 1024 * 1024; // 64 MiB mapped views (doc 01)

    private readonly MemoryManager _memory;
    private readonly FileStream _file;
    private readonly List<MemoryMappedViewAccessor> _segments = new();
    private readonly List<MemoryMappedFile> _maps = new();
    private readonly Dictionary<int, Stack<long>> _freeBySize = new(); // size class → free offsets
    private readonly Dictionary<long, int> _slotSizes = new(); // offset → byte length
    private readonly Lock _gate = new();
    private long _tail;
    private long _scratchBytes;
    private readonly long _limitBytes;
    private bool _disposed; // written under _gate

    private const string LimitReachedMessage =
        "The scratch size limit has been reached. Raise it in Preferences, or close pictures you no longer need.";

    public string FilePath { get; }
    public long ScratchBytes => Volatile.Read(ref _scratchBytes);

    public ScratchFile(string directory, string sessionId, MemoryManager memory, string applicationName, long limitBytes = 0)
    {
        _memory = memory;
        _limitBytes = limitBytes;
        Directory.CreateDirectory(directory);
        FilePath = Path.Combine(directory, $"{ApplicationPaths.ScratchFilePrefix(applicationName)}{sessionId}.dat");
        _file = new FileStream(
            FilePath,
            FileMode.Create,
            FileAccess.ReadWrite,
            FileShare.None,
            4096,
            FileOptions.RandomAccess | FileOptions.DeleteOnClose
        );
    }

    public long Spill(ReadOnlySpan<byte> data)
    {
        if (VerificationHooks.FaultPoint("scratch.write", out int err))
            return ThrowScratchFailure(new IOException($"Injected error {err}"));
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            // A reached limit is not a failing drive, so spilling is not frozen: a slot freed later is room again.
            if (_limitBytes > 0 && Volatile.Read(ref _scratchBytes) + data.Length > _limitBytes)
                throw new ScratchStorageException(LimitReachedMessage);
            long offset;
            try
            {
                offset = TakeSlot(data.Length);
            }
            // A length over the file system's limit is reported as ArgumentOutOfRangeException.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
            {
                return ThrowScratchFailure(ex);
            }
            try
            {
                WriteAt(offset, data);
            }
            catch (IOException io)
            {
                FreeOffset(offset, data.Length);
                return ThrowScratchFailure(io);
            }
            _slotSizes[offset] = data.Length;
            Interlocked.Add(ref _scratchBytes, data.Length);
            _memory.DebitScratch(data.Length);
            return offset;
        }
    }

    public void ReadBack(long slot, Span<byte> destination)
    {
        if (VerificationHooks.FaultPoint("scratch.read", out int err))
            ThrowScratchFailure(new IOException($"Injected error {err}"));
        lock (_gate)
        {
            // Ahead of Locate: past this point the failure would be an ObjectDisposedException from
            // inside AcquirePointer, which the IOException catch below does not intercept.
            ObjectDisposedException.ThrowIf(_disposed, this);
            var (segment, local) = Locate(slot);
            try
            {
                unsafe
                {
                    byte* basePtr = null;
                    segment.SafeMemoryMappedViewHandle.AcquirePointer(ref basePtr);
                    try
                    {
                        new ReadOnlySpan<byte>(basePtr + local, destination.Length).CopyTo(destination);
                    }
                    finally
                    {
                        segment.SafeMemoryMappedViewHandle.ReleasePointer();
                    }
                }
            }
            catch (IOException io)
            {
                ThrowScratchFailure(io);
            }
        }
    }

    public void Free(long slot)
    {
        lock (_gate)
        {
            // Unlike Spill/ReadBack this returns quietly: TileBufferPool.Reclaim frees slots while
            // the runtime tears down, and the storage this would account for is already gone.
            if (_disposed)
                return;
            int size = _slotSizes[slot];
            _slotSizes.Remove(slot);
            FreeOffset(slot, size);
            Interlocked.Add(ref _scratchBytes, -size);
            _memory.CreditScratch(size);
        }
    }

    private void FreeOffset(long offset, int size)
    {
        if (!_freeBySize.TryGetValue(size, out var stack))
            _freeBySize[size] = stack = new Stack<long>();
        stack.Push(offset);
    }

    private long TakeSlot(int size)
    {
        if (_freeBySize.TryGetValue(size, out var stack) && stack.TryPop(out long reused))
            return reused;
        long offset = _tail;
        if (offset / SegmentBytes != (offset + size - 1) / SegmentBytes)
            offset = (offset / SegmentBytes + 1) * SegmentBytes; // don't straddle a segment boundary
        EnsureMapped(offset + size);
        _tail = offset + size;
        return offset;
    }

    private void EnsureMapped(long requiredBytes)
    {
        while ((long)_segments.Count * SegmentBytes < requiredBytes)
        {
            long segStart = (long)_segments.Count * SegmentBytes;
            if (VerificationHooks.FaultPoint("scratch.grow", out int err))
                throw new IOException($"Injected error {err}");
            _file.SetLength(segStart + SegmentBytes);
            var map = MemoryMappedFile.CreateFromFile(
                _file,
                null,
                segStart + SegmentBytes,
                MemoryMappedFileAccess.ReadWrite,
                HandleInheritability.None,
                leaveOpen: true
            );
            _maps.Add(map); // first, so that Dispose finds it when the view cannot be created
            _segments.Add(map.CreateViewAccessor(segStart, SegmentBytes, MemoryMappedFileAccess.ReadWrite));
        }
    }

    private (MemoryMappedViewAccessor Segment, long LocalOffset) Locate(long offset) =>
        (_segments[(int)(offset / SegmentBytes)], offset % SegmentBytes);

    private void WriteAt(long offset, ReadOnlySpan<byte> data)
    {
        // A slot never straddles a segment boundary: TakeSlot's boundary guard bumps the offset
        // to the next segment when a slot (size ≤ 512 KiB ≤ SegmentBytes) would cross one, so the
        // whole copy lands inside a single 64 MiB mapped view (doc 01 slot allocator).
        var (segment, local) = Locate(offset);
        unsafe
        {
            byte* basePtr = null;
            segment.SafeMemoryMappedViewHandle.AcquirePointer(ref basePtr);
            try
            {
                data.CopyTo(new Span<byte>(basePtr + local, data.Length));
            }
            finally
            {
                segment.SafeMemoryMappedViewHandle.ReleasePointer();
            }
        }
    }

    private long ThrowScratchFailure(Exception inner)
    {
        _memory.FreezeSpill();
        throw new ScratchStorageException(
            "The scratch drive is full or failing. Free disk space or choose another scratch drive in Preferences.",
            inner
        );
    }

    // Under _gate because EnsureMapped appends to _segments and _maps under it, and these walks
    // raced that Add: a torn read of the List's backing array, or a "Collection was modified" throw.
    // The raw AcquirePointer pointers Spill/ReadBack hold are not the reason — AcquirePointer takes
    // a SafeHandle ref, so a view stays mapped until its matching ReleasePointer regardless of this.
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            foreach (var s in _segments)
                s.Dispose();
            foreach (var m in _maps)
                m.Dispose();
            _file.Dispose(); // DeleteOnClose removes the file
        }
    }
}
