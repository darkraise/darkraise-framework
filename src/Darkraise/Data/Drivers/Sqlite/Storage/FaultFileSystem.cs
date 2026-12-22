using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Storage;

// An in-memory file system for memory images and tests (D12). Every read, write, truncate, sync, open and delete is
// one numbered operation; Fail and CancelAt act on a chosen number, and Crash rebuilds the files as a power loss at a
// chosen number could leave them. Byte-range locks follow LockScope as the real systems were measured to: per process,
// where any close of the file drops every lock, or per handle, where a handle cannot lock a range it already holds.
[Experimental("DRDATA001")]
internal sealed class FaultFileSystem : SqliteFileSystem
{
    private const int Sector = 512;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Inode> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FileState> _base = new(StringComparer.Ordinal);
    private readonly List<FileOperation> _log = [];
    private readonly List<Fault> _faults = [];
    private readonly List<(int Operation, CancellationTokenSource Source)> _cancels = [];
    private readonly List<TimeSpan> _retryDelays = [];
    private readonly bool _retries;
    private int _operations;
    private int _temporaries;

    public FaultFileSystem(LockScope lockScope = LockScope.Handle, bool retriesTransientErrors = false)
    {
        LockScope = lockScope;
        _retries = retriesTransientErrors;
    }

    public override LockScope LockScope { get; }

    public override StringComparer PathComparer => StringComparer.Ordinal;

    public int Operations
    {
        get
        {
            lock (_gate)
                return _operations;
        }
    }

    // Every write, truncate, create, delete and sync so far, in order; reads, opens and lengths are not listed.
    public IReadOnlyList<FileOperation> Trace
    {
        get
        {
            lock (_gate)
                return [.. _log];
        }
    }

    public IReadOnlyList<TimeSpan> RetryDelays
    {
        get
        {
            lock (_gate)
                return [.. _retryDelays];
        }
    }

    protected override bool RetriesTransientErrors => _retries;

    public override string Canonicalize(string path) => path;

    public override bool Exists(string path)
    {
        lock (_gate)
            return _files.ContainsKey(path);
    }

    public override bool SuperJournalPresent(string name)
    {
        lock (_gate)
            return _files.TryGetValue(name, out Inode? inode) && inode.State.Length > 0;
    }

    // A file present before the first operation, as durable as if it had been synced.
    public void AddFile(string path, ReadOnlySpan<byte> content)
    {
        lock (_gate)
        {
            if (_operations != 0)
                throw new InvalidOperationException("Files are added before the first operation.");
            var state = new FileState(content.ToArray());
            _base[path] = state;
            _files[path] = new Inode(state.Clone());
        }
    }

    // The file's current content, or null when it does not exist; not an operation.
    public byte[]? ReadFile(string path)
    {
        lock (_gate)
            return _files.TryGetValue(path, out Inode? inode) ? inode.State.ToArray() : null;
    }

    // Operations operation to operation + repeat - 1 fail with the kind's exception: a retried operation is a new one.
    public void Fail(int operation, FaultKind kind, int repeat = 1)
    {
        lock (_gate)
            _faults.Add(new Fault(operation, kind, repeat));
    }

    // Cancels the source just before the operation runs; the operation then sees a cancelled token if it was given one.
    public void CancelAt(int operation, CancellationTokenSource source)
    {
        lock (_gate)
            _cancels.Add((operation, source));
    }

    // Forgets every fault and cancellation set, those not reached included.
    public void ClearFaults()
    {
        lock (_gate)
        {
            _faults.Clear();
            _cancels.Clear();
        }
    }

    // A lock another process holds, as native SQLite does: shared for a reader's shared range.
    public IDisposable HoldExternalLock(string path, long offset, long length, bool shared)
    {
        lock (_gate)
        {
            Inode inode = _files[path];
            var entry = new LockEntry(new object(), offset, length, shared);
            if (inode.Locks.Any(other => other.Overlaps(entry) && !(other.Shared && shared)))
                throw new InvalidOperationException("The range is locked.");
            inode.Locks.Add(entry);
            return new Release(() =>
            {
                lock (_gate)
                    inode.Locks.Remove(entry);
            });
        }
    }

    // Drops every lock this process holds on the file, as closing another handle on it does under POSIX.
    public void DropLocks(string path)
    {
        lock (_gate)
            _files[path].Locks.RemoveAll(entry => entry.Owner is MemoryFile);
    }

    // The files a power loss just before operation number `operation` could leave. What a file's last sync covered is
    // kept; each later write, truncate, create or delete of that file is kept or dropped (a write may also tear at
    // 512-byte sectors) by the pattern. Creates and deletes before inFlightFrom, the first operation of the
    // transaction in flight, are kept: the model takes a directory entry to be durable once a later transaction runs.
    // DirectoryLoss also undoes every create and delete from inFlightFrom on, whatever syncs followed.
    public FaultFileSystem Crash(int operation, LossPattern pattern, int seed, int inFlightFrom)
    {
        var result = new FaultFileSystem(LockScope, _retries);
        lock (_gate)
        {
            if (operation < 0 || operation > _operations || inFlightFrom < 0)
                throw new ArgumentOutOfRangeException(nameof(operation));
            var current = _base.ToDictionary(pair => pair.Key, pair => pair.Value.Clone(), StringComparer.Ordinal);
            var durable = _base.ToDictionary(pair => pair.Key, pair => pair.Value.Clone(), StringComparer.Ordinal);
            var pending = new Dictionary<string, List<FileOperation>>(StringComparer.Ordinal);
            HashSet<string>? presentInFlight = inFlightFrom == 0 ? [.. current.Keys] : null;
            var durableAtDelete = new Dictionary<string, FileState?>(StringComparer.Ordinal);
            foreach (FileOperation op in _log)
            {
                if (op.Index >= operation)
                    break;
                if (presentInFlight is null && op.Index >= inFlightFrom)
                    presentInFlight = [.. current.Keys];
                if (op.Kind == FileOperationKind.Sync)
                {
                    durable[op.Path] = current[op.Path].Clone();
                    pending.Remove(op.Path);
                    continue;
                }
                if (op.Kind == FileOperationKind.Delete && op.Index >= inFlightFrom)
                    durableAtDelete.TryAdd(op.Path, durable.TryGetValue(op.Path, out FileState? kept) ? kept.Clone() : null);
                Apply(current, op, keepSectors: null);
                if (!pending.TryGetValue(op.Path, out List<FileOperation>? list))
                    pending[op.Path] = list = [];
                list.Add(op);
            }
            presentInFlight ??= [.. current.Keys];

            var random = new Random(seed);
            var files = durable.ToDictionary(pair => pair.Key, pair => pair.Value.Clone(), StringComparer.Ordinal);
            foreach (FileOperation op in pending.Values.SelectMany(list => list).OrderBy(op => op.Index))
            {
                bool directory = op.Kind is FileOperationKind.Create or FileOperationKind.Delete;
                if (directory && op.Index < inFlightFrom)
                {
                    Apply(files, op, keepSectors: null);
                    continue;
                }
                switch (pattern)
                {
                    case LossPattern.KeepUnsynced:
                        Apply(files, op, keepSectors: null);
                        break;
                    case LossPattern.DropUnsynced:
                        break;
                    default:
                        int choice = random.Next(op.Kind == FileOperationKind.Write ? 3 : 2);
                        if (choice == 0)
                            Apply(files, op, keepSectors: null);
                        else if (choice == 2)
                            Apply(files, op, keepSectors: random);
                        break;
                }
            }
            if (pattern == LossPattern.DirectoryLoss)
            {
                foreach (string path in files.Keys.Where(path => !presentInFlight.Contains(path)).ToArray())
                    files.Remove(path);
                foreach ((string path, FileState? state) in durableAtDelete)
                {
                    files.Remove(path);
                    if (presentInFlight.Contains(path) && state is not null)
                        files[path] = state;
                }
            }
            foreach ((string path, FileState state) in files)
            {
                result._base[path] = state.Clone();
                result._files[path] = new Inode(state);
            }
        }
        return result;
    }

    protected override SqliteFile OpenCore(string path, SqliteOpenMode mode, bool database)
    {
        lock (_gate)
        {
            Begin();
            if (!_files.TryGetValue(path, out Inode? inode))
            {
                if (mode != SqliteOpenMode.ReadWriteCreate)
                    throw new FileNotFoundException("No such file.", path);
                _files[path] = inode = new Inode(new FileState([]));
                Log(FileOperationKind.Create, path, 0, null);
            }
            return new MemoryFile(this, path, inode, mode == SqliteOpenMode.ReadOnly, deleteOnClose: false);
        }
    }

    public override ValueTask<SqliteFile> OpenTemporaryAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            string path = "temporary-" + _temporaries++;
            Begin(cancellationToken);
            var inode = new Inode(new FileState([]));
            _files[path] = inode;
            Log(FileOperationKind.Create, path, 0, null);
            return new(new MemoryFile(this, path, inode, readOnly: false, deleteOnClose: true));
        }
    }

    protected override bool DeleteCore(string path)
    {
        lock (_gate)
        {
            Begin();
            if (_files.Remove(path))
                Log(FileOperationKind.Delete, path, 0, null);
            return true;
        }
    }

    protected override ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
            _retryDelays.Add(delay);
        return ValueTask.CompletedTask;
    }

    // Numbers the operation under the gate, runs any cancellation due, and throws its injected fault.
    private int Begin(CancellationToken cancellationToken = default)
    {
        int index = _operations++;
        for (int i = _cancels.Count - 1; i >= 0; i--)
        {
            if (_cancels[i].Operation <= index)
            {
                _cancels[i].Source.Cancel();
                _cancels.RemoveAt(i);
            }
        }
        foreach (Fault fault in _faults)
        {
            if (index >= fault.Operation && index < fault.Operation + fault.Repeat)
            {
                throw fault.Kind switch
                {
                    FaultKind.DiskFull => new IOException("Injected: the disk is full.", unchecked((int)0x80070070)),
                    FaultKind.SharingViolation => new IOException("Injected: sharing violation.", unchecked((int)0x80070020)),
                    FaultKind.AccessDenied => new UnauthorizedAccessException("Injected: access denied."),
                    FaultKind.ReadOnlyFileSystem => new IOException("Injected: read-only file system.", 30),
                    _ => new IOException("Injected I/O error."),
                };
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return index;
    }

    private void Log(FileOperationKind kind, string path, long offset, byte[]? data) =>
        _log.Add(new FileOperation(_operations - 1, kind, path, offset, data));

    private static void Apply(Dictionary<string, FileState> files, FileOperation op, Random? keepSectors)
    {
        switch (op.Kind)
        {
            case FileOperationKind.Create:
                files[op.Path] = new FileState([]);
                break;
            case FileOperationKind.Delete:
                files.Remove(op.Path);
                break;
            case FileOperationKind.Truncate:
                if (files.TryGetValue(op.Path, out FileState? truncated))
                    truncated.SetLength(op.Offset);
                break;
            case FileOperationKind.Write:
                if (!files.TryGetValue(op.Path, out FileState? written))
                    break;
                if (keepSectors is null)
                {
                    written.Write(op.Offset, op.Data);
                    break;
                }
                // A torn write keeps whole sectors, counted from the start of the file, chosen one by one.
                long end = op.Offset + op.Data!.Length;
                for (long start = op.Offset; start < end; )
                {
                    long next = Math.Min(end, (start / Sector + 1) * Sector);
                    if (keepSectors.Next(2) == 0)
                        written.Write(start, op.Data.AsSpan((int)(start - op.Offset), (int)(next - start)));
                    start = next;
                }
                break;
        }
    }

    // Offset is a truncate's new length; Data is a write's bytes.
    public sealed record FileOperation(int Index, FileOperationKind Kind, string Path, long Offset, byte[]? Data);

    private sealed record Fault(int Operation, FaultKind Kind, int Repeat);

    private sealed record LockEntry(object Owner, long Offset, long Length, bool Shared)
    {
        public bool Overlaps(LockEntry other) => Offset < other.Offset + other.Length && other.Offset < Offset + Length;
    }

    private sealed class Release(Action action) : IDisposable
    {
        public void Dispose() => action();
    }

    private sealed class FileState(byte[] data)
    {
        private byte[] _data = data;

        public long Length { get; private set; } = data.Length;

        public FileState Clone() => new(ToArray());

        public byte[] ToArray() => _data.AsSpan(0, (int)Length).ToArray();

        public int Read(long offset, Span<byte> buffer)
        {
            if (offset >= Length)
                return 0;
            int count = (int)Math.Min(buffer.Length, Length - offset);
            _data.AsSpan((int)offset, count).CopyTo(buffer);
            return count;
        }

        public void Write(long offset, ReadOnlySpan<byte> bytes)
        {
            long end = offset + bytes.Length;
            if (end > Length)
                SetLength(end);
            bytes.CopyTo(_data.AsSpan((int)offset));
        }

        public void SetLength(long length)
        {
            if (length > _data.Length)
                Array.Resize(ref _data, (int)Math.Max(length, Math.Min((long)_data.Length * 2, int.MaxValue)));
            if (length > Length)
                _data.AsSpan((int)Length, (int)(length - Length)).Clear();
            Length = length;
        }
    }

    private sealed class Inode(FileState state)
    {
        public FileState State { get; } = state;

        public List<LockEntry> Locks { get; } = [];
    }

    private sealed class MemoryFile(FaultFileSystem fileSystem, string path, Inode inode, bool readOnly, bool deleteOnClose)
        : SqliteFile(fileSystem)
    {
        private bool _disposed;

        public override bool IsReadOnly => readOnly;

        public override ValueTask<int> ReadAsync(long offset, Memory<byte> buffer, CancellationToken cancellationToken)
        {
            lock (fileSystem._gate)
            {
                fileSystem.Begin(cancellationToken);
                return new(Live().Read(offset, buffer.Span));
            }
        }

        public override ValueTask WriteAsync(long offset, ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
        {
            lock (fileSystem._gate)
            {
                Writable();
                fileSystem.Begin(cancellationToken);
                Live().Write(offset, buffer.Span);
                fileSystem.Log(FileOperationKind.Write, path, offset, buffer.ToArray());
            }
            return ValueTask.CompletedTask;
        }

        public override ValueTask<long> GetLengthAsync(CancellationToken cancellationToken)
        {
            lock (fileSystem._gate)
            {
                fileSystem.Begin(cancellationToken);
                return new(Live().Length);
            }
        }

        public override ValueTask SyncAsync(CancellationToken cancellationToken)
        {
            lock (fileSystem._gate)
            {
                fileSystem.Begin(cancellationToken);
                Live();
                fileSystem.Log(FileOperationKind.Sync, path, 0, null);
            }
            return ValueTask.CompletedTask;
        }

        public override void Lock(long offset, long length)
        {
            lock (fileSystem._gate)
            {
                Live();
                bool perHandle = fileSystem.LockScope == LockScope.Handle;
                var entry = new LockEntry(this, offset, length, Shared: readOnly && !perHandle);
                bool conflict = inode.Locks.Any(other =>
                    other.Overlaps(entry) && !(other.Shared && entry.Shared) && (perHandle || other.Owner is not MemoryFile)
                );
                if (conflict)
                    throw new IOException("The range is locked.", perHandle ? unchecked((int)0x80070021) : 11);
                if (!perHandle)
                    inode.Locks.RemoveAll(other => other.Owner is MemoryFile && other.Overlaps(entry));
                inode.Locks.Add(entry);
            }
        }

        public override void Unlock(long offset, long length)
        {
            lock (fileSystem._gate)
            {
                var range = new LockEntry(this, offset, length, false);
                bool perHandle = fileSystem.LockScope == LockScope.Handle;
                inode.Locks.RemoveAll(other =>
                    other.Overlaps(range) && (perHandle ? ReferenceEquals(other.Owner, this) : other.Owner is MemoryFile)
                );
            }
        }

        // Closing a handle releases its own locks per handle, and every lock of the process under POSIX.
        public override void Dispose()
        {
            lock (fileSystem._gate)
            {
                if (_disposed)
                    return;
                _disposed = true;
                bool perHandle = fileSystem.LockScope == LockScope.Handle;
                inode.Locks.RemoveAll(other => perHandle ? ReferenceEquals(other.Owner, this) : other.Owner is MemoryFile);
                // Numbered without Begin: a close never fails or cancels.
                if (deleteOnClose && fileSystem._files.Remove(path))
                {
                    fileSystem._operations++;
                    fileSystem.Log(FileOperationKind.Delete, path, 0, null);
                }
            }
        }

        protected override bool TruncateCore(long length)
        {
            lock (fileSystem._gate)
            {
                Writable();
                fileSystem.Begin();
                Live().SetLength(length);
                fileSystem.Log(FileOperationKind.Truncate, path, length, null);
                return true;
            }
        }

        private FileState Live()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!fileSystem._files.TryGetValue(path, out Inode? current) || !ReferenceEquals(current, inode))
                throw new InvalidOperationException("The file was deleted while open.");
            return inode.State;
        }

        private void Writable()
        {
            if (readOnly)
                throw new UnauthorizedAccessException("The file is open read-only.");
        }
    }
}
