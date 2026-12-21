using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;

namespace Darkraise.Data.Drivers.Sqlite.Storage;

// The real file system. Every handle is opened FileShare.ReadWrite, which native SQLite needs on Windows (measured: under
// Read a native write fails, under None every native open fails), except the database's read-write handle where the
// system has no byte-range locks (macOS), which takes FileShare.None: the only lock the BCL offers there, advisory and
// ignored by native SQLite (D4).
[Experimental("DRDATA001")]
internal sealed class OsFileSystem : SqliteFileSystem
{
    private const int MaxLinkDepth = 40;

    public static OsFileSystem Instance { get; } = new(CanLock);

    private readonly bool _rangeLocks;

    // Tests pass false to run a system with byte-range locks as macOS runs.
    internal OsFileSystem(bool rangeLocks) => _rangeLocks = rangeLocks;

    public override LockScope LockScope =>
        !_rangeLocks ? LockScope.None
        : OperatingSystem.IsWindows() ? LockScope.Handle
        : LockScope.Process;

    public override StringComparer PathComparer =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    protected override bool RetriesTransientErrors => OperatingSystem.IsWindows();

    [UnsupportedOSPlatformGuard("ios")]
    [UnsupportedOSPlatformGuard("macos")]
    [UnsupportedOSPlatformGuard("tvos")]
    [UnsupportedOSPlatformGuard("freebsd")]
    internal static bool CanLock =>
        !(OperatingSystem.IsIOS() || OperatingSystem.IsMacOS() || OperatingSystem.IsTvOS() || OperatingSystem.IsFreeBSD());

    public override string Canonicalize(string path) => Resolve(Path.GetFullPath(path), 0);

    public override bool Exists(string path) => File.Exists(path);

    // Only stat: no open, so a FIFO cannot block and a device is never touched. On Windows only a name whose full path
    // lies on a local drive (X:\..., no further colon, so no stream syntax) is looked at: a UNC or device name in any
    // spelling would reach another machine over SMB.
    public override bool SuperJournalPresent(string name)
    {
        if (OperatingSystem.IsWindows() && !IsLocalDrivePath(name))
            return true;
        try
        {
            if (Directory.Exists(name))
                return true;
            var file = new FileInfo(name);
            return file.Exists && (file.Length > 0 || (file.Attributes & FileAttributes.Device) != 0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return true;
        }
    }

    // A journal or a log that is a symbolic link is refused: the engine writes and truncates these files under names
    // another user of the folder can take first, which would turn on whatever the link names. The database's own path is
    // resolved before it is opened.
    protected override SqliteFile OpenCore(string path, SqliteOpenMode mode, bool database)
    {
        if (!database && new FileInfo(path).LinkTarget is not null)
            throw new IOException("A journal or write-ahead log is a symbolic link.");
        FileShare share =
            database && LockScope == LockScope.None && mode != SqliteOpenMode.ReadOnly ? FileShare.None : FileShare.ReadWrite;
        var options = new FileStreamOptions
        {
            Mode = mode == SqliteOpenMode.ReadWriteCreate ? FileMode.OpenOrCreate : FileMode.Open,
            Access = mode == SqliteOpenMode.ReadOnly ? FileAccess.Read : FileAccess.ReadWrite,
            Share = share,
            BufferSize = 0,
            Options = FileOptions.Asynchronous,
        };
        if (!OperatingSystem.IsWindows() && mode == SqliteOpenMode.ReadWriteCreate && DatabaseOf(path) is { } owner)
            options.UnixCreateMode = File.GetUnixFileMode(owner);
        return new OsFile(this, new FileStream(path, options));
    }

    // The database a journal or a log lies beside. Those files hold its pages, so they are created with its permissions,
    // as SQLite creates them: a database only its owner may read keeps its pages so.
    private static string? DatabaseOf(string path)
    {
        foreach (string suffix in new[] { "-journal", "-wal" })
        {
            if (path.EndsWith(suffix, StringComparison.Ordinal) && File.Exists(path[..^suffix.Length]))
                return path[..^suffix.Length];
        }
        return null;
    }

    public override ValueTask<SqliteFile> OpenTemporaryAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string path = Path.Combine(Path.GetTempPath(), "darkraise-sqlite-" + Guid.NewGuid().ToString("N") + ".tmp");
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            BufferSize = 0,
            Options = FileOptions.Asynchronous,
        };
        // The file holds database pages: readable by its owner only, and on Unix unlinked at once, as SQLite does.
        if (OperatingSystem.IsWindows())
            options.Options |= FileOptions.DeleteOnClose;
        else
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var stream = new FileStream(path, options);
        if (!OperatingSystem.IsWindows())
            File.Delete(path);
        return new(new OsFile(this, stream));
    }

    protected override bool DeleteCore(string path)
    {
        File.Delete(path);
        return true;
    }

    private static bool IsLocalDrivePath(string name)
    {
        string full;
        try
        {
            full = Path.GetFullPath(name);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
        return full.Length >= 3 && char.IsAsciiLetter(full[0]) && full[1] == ':' && full[2] == '\\' && full.IndexOf(':', 2) < 0;
    }

    // Walks the path from its root and replaces each component that is a link by its final target, itself resolved,
    // so that two paths reaching one file through different links give one key.
    private static string Resolve(string full, int depth)
    {
        string root = Path.GetPathRoot(full) ?? string.Empty;
        string current = root;
        foreach (string part in full[root.Length..].Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            string next = Path.Combine(current, part);
            FileSystemInfo info = Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
            if (
                info.LinkTarget is not null
                && depth < MaxLinkDepth
                && info.ResolveLinkTarget(returnFinalTarget: true) is { } target
            )
                next = Resolve(target.FullName, depth + 1);
            current = next;
        }
        return current;
    }

    private static readonly char[] Separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];

    private sealed class OsFile(OsFileSystem fileSystem, FileStream stream) : SqliteFile(fileSystem)
    {
        public override bool IsReadOnly => !stream.CanWrite;

        public override ValueTask<int> ReadAsync(long offset, Memory<byte> buffer, CancellationToken cancellationToken) =>
            RandomAccess.ReadAsync(stream.SafeFileHandle, buffer, offset, cancellationToken);

        public override ValueTask WriteAsync(long offset, ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken) =>
            RandomAccess.WriteAsync(stream.SafeFileHandle, buffer, offset, cancellationToken);

        public override ValueTask<long> GetLengthAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new(RandomAccess.GetLength(stream.SafeFileHandle));
        }

        public override ValueTask SyncAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            stream.Flush(flushToDisk: true);
            return ValueTask.CompletedTask;
        }

        public override void Lock(long offset, long length)
        {
            if (!CanLock)
                throw new PlatformNotSupportedException();
            stream.Lock(offset, length);
        }

        public override void Unlock(long offset, long length)
        {
            if (!CanLock)
                throw new PlatformNotSupportedException();
            stream.Unlock(offset, length);
        }

        public override void Dispose() => stream.Dispose();

        protected override bool TruncateCore(long length)
        {
            RandomAccess.SetLength(stream.SafeFileHandle, length);
            return true;
        }
    }
}
