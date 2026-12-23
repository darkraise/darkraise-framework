using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Remote.Sftp.Transfers;

// The file on this machine that a download makes. It stands beside its target, which stays as it is, grows from its beginning
// and takes the target's name once it is whole. Disposing one that is not whole deletes it, or keeps it for a later call that
// goes on with it.
//
// Local files block the thread that works on them, so nobody calls this on a thread of the application or on the receive loop.
[Experimental("DRREMOTE001")]
internal sealed class SftpDownloadTarget : IDisposable
{
    // 0777 and 0600.
    private const UnixFileMode AccessBits = (UnixFileMode)0x1FF;
    private const UnixFileMode OwnerBits = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    // ERROR_ALREADY_EXISTS and ERROR_FILE_EXISTS, as an exception of .NET has them on Windows.
    private const int NameExists = unchecked((int)0x8007_00B7);
    private const int FileExists = unchecked((int)0x8007_0050);

    private readonly SftpTransferContext _context;

    // Those of the file that will be replaced. Null when there is none, for a link, which has none of its own, and on Windows.
    private readonly UnixFileMode? _replacedBits;

    // Nothing may have the name but a file that this one is not to replace.
    private readonly bool _isFree;

    private SftpAttributes _source = new();
    private string _partialPath = "";

    // The finished file's bits. Not exact: less what the umask takes from a new file.
    private UnixFileMode? _bits;
    private bool _areBitsExact;

    // Open until the file is whole or given up. The stream is there to be closed, and the handle, which is the stream's, to be read
    // and written.
    private FileStream? _file;
    private SafeFileHandle? _handle;

    // How much was written, all of it in order.
    private long _length;
    private long _resumedFrom;
    private bool _isResumable;
    private bool _isFinished;

    private SftpDownloadTarget(SftpTransferContext context, string path, UnixFileMode? replacedBits, bool isFree)
    {
        _context = context;
        Path = path;
        _replacedBits = replacedBits;
        _isFree = isFree;
    }

    // Where the file will be.
    public string Path { get; }

    // Whether anything has the name, a link that leads nowhere included.
    public static bool IsTaken(string path) => System.IO.Path.Exists(path) || new FileInfo(path).LinkTarget is not null;

    public static SftpNameTakenException Taken(string path) =>
        new($"{SftpTransferContext.Quote(path)} is the name of another file here by now, which was not replaced.");

    // Null: something is there and is not to be replaced. What the end of the transfer would refuse is refused here, before the
    // first byte. `path` is a full one, and `isFree` that of SftpDownload.RunAsync.
    public static SftpDownloadTarget? Find(SftpTransferContext context, string path, bool isFree)
    {
        var there = new FileInfo(path);
        bool isLink = there.LinkTarget is not null;

        // The file takes the place of a link, wherever that leads to. Only Windows has links of their own kind for directories, which
        // it does not replace.
        bool isDirectory = Directory.Exists(path) && (!isLink || OperatingSystem.IsWindows());
        if (isDirectory || System.IO.Path.EndsInDirectorySeparator(path))
        {
            string quoted = SftpTransferContext.Quote(path);
            throw new IOException($"{quoted} is a directory. A file is downloaded under the path that it is to have itself.");
        }

        // .NET cannot tell a device from a file, and an administrator may replace even /dev/null. On Windows NUL and the like are
        // in no directory, whatever the path says, and the partial file would stand in the current one.
        string? directory = System.IO.Path.GetDirectoryName(path);
        if (directory is null || (!OperatingSystem.IsWindows() && directory == "/dev"))
        {
            string quoted = SftpTransferContext.Quote(path);
            throw new IOException(
                $"{quoted} is no place for a file, which would replace a device. Download into a stream instead."
            );
        }

        if (!isLink && !there.Exists)
        {
            return new SftpDownloadTarget(context, path, replacedBits: null, isFree);
        }

        if (!context.Options.Overwrite)
        {
            return null;
        }

        if (OperatingSystem.IsWindows() && there.IsReadOnly)
        {
            throw new UnauthorizedAccessException(
                $"{SftpTransferContext.Quote(path)} is read-only, and Windows lets nobody replace such a file."
            );
        }

        UnixFileMode? bits = null;
        if (!isLink && !OperatingSystem.IsWindows())
        {
            bits = File.GetUnixFileMode(path) & AccessBits;
        }

        return new SftpDownloadTarget(context, path, bits, isFree);
    }

    // Where the transfer goes on: behind what an earlier call has left, or at 0. `source` is the file as of now.
    public long Open(string sourcePath, SftpAttributes source)
    {
        _source = source;
        UnixFileMode? sourceBits = source.Permissions & AccessBits;
        bool preserves = _context.Options.PreservePermissions && sourceBits is not null;
        _bits = preserves ? sourceBits : _replacedBits ?? sourceBits;
        _areBitsExact = preserves || _replacedBits is not null;

        string targetName = System.IO.Path.GetFileName(Path);
        (string name, _isResumable) = _context.NamePartial(targetName, sourcePath, Path, source);
        _partialPath = System.IO.Path.Join(System.IO.Path.GetDirectoryName(Path), name);
        _resumedFrom = _isResumable ? OpenKept(source.Length ?? 0) : 0;
        if (_file is null)
        {
            Create();
        }

        _length = _resumedFrom;
        return _resumedFrom;
    }

    // Fills the memory with what is there from the offset on, and gives less at the end alone.
    public ValueTask<int> ReadAsync(long offset, Memory<byte> data, CancellationToken cancellationToken) =>
        SftpUploadFileSource.ReadAsync(_handle!, offset, data, cancellationToken);

    // Behind everything that was written before. It takes no token, because after a write that was cut off nobody would know how
    // much of the file counts.
    public async ValueTask WriteAsync(ReadOnlyMemory<byte> data)
    {
        await RandomAccess.WriteAsync(_handle!, data, _length, CancellationToken.None).ConfigureAwait(false);
        _length += data.Length;
    }

    // Begins anew, because what an earlier call has left does not belong to the source. `reason` is for the log.
    public void Restart(string reason)
    {
        Discard(reason);
        Create();
        _length = 0;
        _resumedFrom = 0;
    }

    // Everything was written. What is left changes no byte, and the file has the target's name last of all.
    public SftpTransferResult Complete(bool sourceChanged)
    {
        SftpTransferOptions options = _context.Options;
        bool hasBits = TrySetBits();
        bool hasTimes = !options.PreserveTimes || TrySetTimes();
        if (options.FlushToDisk)
        {
            // A disk that fails here may have lost what was written long before, so then nothing is kept to go on with.
            bool isResumable = _isResumable;
            _isResumable = false;
            RandomAccess.FlushToDisk(_handle!);
            _isResumable = isResumable;
        }

        Close();
        TakeName();
        return new SftpTransferResult
        {
            Length = _length,
            ResumedFrom = _resumedFrom,
            SourceChanged = sourceChanged,
            AttributesRefused = !hasBits || !hasTimes,
            FlushedToDisk = options.FlushToDisk,
        };
    }

    public void Dispose()
    {
        if (_file is null || _isFinished)
        {
            return;
        }

        bool isKept = _isResumable && _length > 0 && TryCutOff();
        Close();
        if (!isKept)
        {
            DeleteQuietly(_partialPath);
        }
    }

    // The offset behind what an earlier call has left. 0 when that is nothing or of no use, and then it is gone.
    //
    // One that is in use, or that this user has no rights to, stays as it is, and the exception leaves the call: another transfer
    // fills it, which on Unix would go on without its name and then rename the new file, half written, over the target.
    private long OpenKept(long sourceLength)
    {
        var kept = new FileInfo(_partialPath);
        if (kept.LinkTarget is not null)
        {
            // Nothing here makes one. It would lead the bytes to wherever a stranger likes.
            Discard("it is a link");
            return 0;
        }

        if (!kept.Exists)
        {
            return 0;
        }

        if (!OperatingSystem.IsWindows())
        {
            RestrictKept();
        }

        OpenPartial(FileMode.Open, permissions: null);
        long length = RandomAccess.GetLength(_handle!);
        if (length > sourceLength)
        {
            Discard("it is longer than its source");
            return 0;
        }

        return length;
    }

    // The bits that a new file would have, and never without the owner's: a call that was ended behind its last byte has left the
    // finished file's, which may not let even him write.
    [UnsupportedOSPlatform("windows")]
    private void RestrictKept()
    {
        UnixFileMode present = File.GetUnixFileMode(_partialPath);
        UnixFileMode allowed = (_bits ?? AccessBits) | OwnerBits;
        UnixFileMode wanted = (present & allowed) | OwnerBits;
        if (wanted != present)
        {
            File.SetUnixFileMode(_partialPath, wanted);
        }
    }

    // Open to nobody who may not read the finished file.
    private void Create() => OpenPartial(FileMode.CreateNew, _bits | OwnerBits);

    // For this call alone. Another one that wants to go on with the same file finds it in use.
    private void OpenPartial(FileMode mode, UnixFileMode? permissions)
    {
        var options = new FileStreamOptions
        {
            Mode = mode,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous,
            BufferSize = 0,
        };
        if (permissions is not null && !OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = permissions;
        }

        _file = new FileStream(_partialPath, options);
        _handle = _file.SafeFileHandle;
    }

    private void Discard(string reason)
    {
        _context.LogUnused(_partialPath, reason);
        Close();
        File.Delete(_partialPath);
    }

    // False: the file cannot have all the bits that it should.
    private bool TrySetBits()
    {
        if (OperatingSystem.IsWindows())
        {
            return true;
        }

        bool isKnown = !_context.Options.PreservePermissions || _source.Permissions is not null;
        if (_bits is not { } bits)
        {
            return isKnown;
        }

        try
        {
            // What is missing from the bits that the file was made with was taken by the umask.
            UnixFileMode present = File.GetUnixFileMode(_handle!) & AccessBits;
            UnixFileMode wanted = _areBitsExact ? bits : bits & present;
            if (wanted != present)
            {
                File.SetUnixFileMode(_handle!, wanted);
            }

            return isKnown;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private bool TrySetTimes()
    {
        if (_source is not { LastAccessTime: { } access, LastWriteTime: { } write })
        {
            return false;
        }

        try
        {
            File.SetLastAccessTimeUtc(_handle!, access.UtcDateTime);
            File.SetLastWriteTimeUtc(_handle!, write.UtcDateTime);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // The bytes are all there by now, so a target that cannot be replaced, on Windows one that is in use, costs nobody the transfer.
    private void TakeName()
    {
        _isFinished = true;
        try
        {
            if (_isFree)
            {
                TakeFreeName();
            }
            else
            {
                File.Move(_partialPath, Path, _context.Options.Overwrite);
            }
        }
        catch (SftpNameTakenException)
        {
            // The name is no use to this file at any time, so nobody would come for what is kept.
            DeleteQuietly(_partialPath);
            throw;
        }
        catch (Exception e)
            when (e is UnauthorizedAccessException or IOException and not (FileNotFoundException or DirectoryNotFoundException))
        {
            // When the file itself has gone meanwhile nothing is kept, and that exception says so.
            string message =
                $"{SftpTransferContext.Quote(Path)} could not get its new content, which was downloaded whole and is kept as"
                + $" {SftpTransferContext.Quote(_partialPath)}. {RemoteText.Escape(e.Message, e.Message.Length)}";
            Exception failure =
                e is IOException
                    ? new IOException(message, e) { HResult = e.HResult }
                    : new UnauthorizedAccessException(message, e) { HResult = e.HResult };
            throw failure;
        }
    }

    // Two files of a tree can end at the same moment, and the disk can take their names for one. So they look and move one after
    // the other. A move that refuses to replace would do as well where a disk has hard links, but without them .NET copies the
    // whole file for it. Windows needs none, and there a folder that may not be listed can hold a file that nobody can see.
    private void TakeFreeName()
    {
        lock (_context.Naming)
        {
            if (IsTaken(Path))
            {
                throw Taken(Path);
            }

            try
            {
                File.Move(_partialPath, Path, _context.Options.Overwrite && !OperatingSystem.IsWindows());
            }
            catch (IOException e) when (e.HResult is NameExists or FileExists)
            {
                throw Taken(Path);
            }
        }
    }

    // A write that failed half way may have left something behind the bytes that count.
    private bool TryCutOff()
    {
        try
        {
            if (RandomAccess.GetLength(_handle!) != _length)
            {
                RandomAccess.SetLength(_handle!, _length);
            }

            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void Close()
    {
        _file?.Dispose();
        _file = null;
        _handle = null;
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
