using System.Diagnostics.CodeAnalysis;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Remote.Sftp.Transfers;

// The file on this machine that an upload reads: open, and looked at again behind its last byte.
//
// Local files block the thread that works on them, so nobody calls this on a thread of the application or on the receive loop.
[Experimental("DRREMOTE001")]
internal sealed class SftpUploadFileSource : IDisposable
{
    // 0777.
    private const UnixFileMode AccessBits = (UnixFileMode)0x1FF;

    // One of the two is there. The second is a file without a length on Unix, which is not opened.
    private readonly SafeFileHandle? _handle;
    private readonly FileInfo? _empty;

    private SftpUploadFileSource(string path, SafeFileHandle handle)
    {
        Path = path;
        _handle = handle;
        Attributes = Describe(handle);
    }

    private SftpUploadFileSource(string path, FileInfo empty)
    {
        Path = path;
        _empty = empty;
        Attributes = Describe(empty);
    }

    // The absolute one.
    public string Path { get; }

    // As of when it was opened. The length is that of the open file: Windows lists one that is being written with the length it
    // had when it was last closed. The permissions are null there.
    public SftpAttributes Attributes { get; }

    public static SftpUploadFileSource Open(string localPath)
    {
        string path = System.IO.Path.GetFullPath(localPath);
        if (Directory.Exists(path))
        {
            throw new IOException($"{SftpTransferContext.Quote(path)} is a directory, which is uploaded as a tree.");
        }

        if (!OperatingSystem.IsWindows())
        {
            // A pipe says that it has no length, and opening one would hold up this thread until somebody writes to it. .NET does
            // not tell it from an empty file, so nothing without a length is opened. That of a link is its own, not the file's.
            var named = new FileInfo(path);
            FileInfo file = named.ResolveLinkTarget(returnFinalTarget: true) as FileInfo ?? named;
            if (file.Length == 0)
            {
                return new SftpUploadFileSource(path, file);
            }
        }

        // The program that writes a log has it open, and may rename or delete it meanwhile.
        const FileShare Everyone = FileShare.ReadWrite | FileShare.Delete;
        SafeFileHandle handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, Everyone, FileOptions.Asynchronous);
        try
        {
            return new SftpUploadFileSource(path, handle);
        }
        catch (NotSupportedException e)
        {
            handle.Dispose();
            throw new IOException($"{SftpTransferContext.Quote(path)} is no regular file. Open it and upload the stream.", e);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    // Fills the memory with what the file has from the offset on, and gives less at its end alone.
    public ValueTask<int> ReadAsync(long offset, Memory<byte> data, CancellationToken cancellationToken) =>
        _handle is null ? ValueTask.FromResult(0) : ReadAsync(_handle, offset, data, cancellationToken);

    public static async ValueTask<int> ReadAsync(
        SafeFileHandle handle,
        long offset,
        Memory<byte> data,
        CancellationToken cancellationToken
    )
    {
        int count = 0;
        while (count < data.Length)
        {
            int read = await RandomAccess
                .ReadAsync(handle, data[count..], offset + count, cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            count += read;
        }

        return count;
    }

    // Behind the last byte: whether the length or the time is another by now, so that what was read is not of one moment.
    public bool HasChanged()
    {
        if (_handle is not null)
        {
            return IsOther(Describe(_handle));
        }

        _empty!.Refresh();
        return !_empty.Exists || IsOther(Describe(_empty));
    }

    public void Dispose() => _handle?.Dispose();

    private bool IsOther(SftpAttributes now) => now.Length != Attributes.Length || now.LastWriteTime != Attributes.LastWriteTime;

    private static SftpAttributes Describe(SafeFileHandle handle) =>
        new()
        {
            Type = SftpFileType.File,
            Length = RandomAccess.GetLength(handle),
            Permissions = OperatingSystem.IsWindows() ? null : File.GetUnixFileMode(handle) & AccessBits,
            LastAccessTime = File.GetLastAccessTimeUtc(handle),
            LastWriteTime = File.GetLastWriteTimeUtc(handle),
        };

    private static SftpAttributes Describe(FileInfo file) =>
        new()
        {
            Type = SftpFileType.File,
            Length = file.Length,
            Permissions = OperatingSystem.IsWindows() ? null : file.UnixFileMode & AccessBits,
            LastAccessTime = file.LastAccessTimeUtc,
            LastWriteTime = file.LastWriteTimeUtc,
        };
}
