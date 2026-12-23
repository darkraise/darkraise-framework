using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.KnownHosts;

// The half of KnownHostsFile that asks the file system. A file that does not exist reads as an empty one. Every other failure
// to read is thrown, because a file that went unread must not pass for one that does not know the host.
[Experimental("DRREMOTE001")]
internal static class KnownHostsFileStorage
{
    private const int ChunkSize = 16 * 1024;
    private const int MoveAttempts = 5;

    // Whoever holds the turn of a file reads or replaces it; the key is its path behind every symbolic link. Two reads could
    // go side by side, but Windows does not rename over a file that somebody has open, so a read would fail a write. Paths that
    // differ in their case alone share a turn, which costs a system that tells them apart a short wait.
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Turns = new(StringComparer.OrdinalIgnoreCase);

    // What the file system, or a limit, may throw at a read or a write. A cancellation is none of these.
    public static bool IsFailure(Exception error) => error is IOException or UnauthorizedAccessException or NotSupportedException;

    // The caller disposes the content.
    public static async Task<WireBuffer> ReadAsync(KnownHostsFile file, CancellationToken cancellationToken)
    {
        string path = Resolve(file.Path);
        SemaphoreSlim turn = TurnOf(path);
        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ReadPathAsync(path, file, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            turn.Release();
        }
    }

    // `edit` is given what the file holds and writes what it is to hold, and the result is its own. A file that stays the same is
    // not written.
    public static async Task<int> UpdateAsync(
        KnownHostsFile file,
        Func<WireBuffer, WireBuffer, int> edit,
        CancellationToken cancellationToken
    )
    {
        string path = Resolve(file.Path);
        SemaphoreSlim turn = TurnOf(path);
        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using WireBuffer content = await ReadPathAsync(path, file, cancellationToken).ConfigureAwait(false);
            using var edited = new WireBuffer(content.Length + ChunkSize);
            int result = edit(content, edited);
            if (!edited.Span.SequenceEqual(content.Span))
            {
                await ReplaceAsync(path, edited.Memory, file.Time, cancellationToken).ConfigureAwait(false);
            }

            return result;
        }
        finally
        {
            turn.Release();
        }
    }

    // Reads a stream to its end.
    public static async Task<WireBuffer> ReadAsync(Stream stream, KnownHostsFile file, CancellationToken cancellationToken)
    {
        long length = stream.CanSeek ? stream.Length : 0;
        file.CheckLength(length);
        var content = new WireBuffer(Math.Max((int)length, ChunkSize));
        byte[] chunk = ArrayPool<byte>.Shared.Rent(ChunkSize);
        try
        {
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                // The length was that of a moment ago, and what is no plain file has none.
                file.CheckLength((long)content.Length + read);
                content.WriteBytes(chunk.AsSpan(0, read));
            }

            return content;
        }
        catch
        {
            content.Dispose();
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }

    private static SemaphoreSlim TurnOf(string path) => Turns.GetOrAdd(path, static _ => new SemaphoreSlim(1, 1));

    // A rename over a link would leave the file it names behind, together with everybody else who reads that one.
    private static string Resolve(string path) =>
        new FileInfo(path).LinkTarget is null ? path : File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path;

    private static async Task<WireBuffer> ReadPathAsync(string path, KnownHostsFile file, CancellationToken cancellationToken)
    {
        FileStream stream;
        try
        {
            stream = new FileStream(
                path,
                new FileStreamOptions
                {
                    Mode = FileMode.Open,
                    Access = FileAccess.Read,
                    Share = FileShare.ReadWrite | FileShare.Delete,
                    Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
                    BufferSize = 0,
                }
            );
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return new WireBuffer();
        }

        await using (stream.ConfigureAwait(false))
        {
            return await ReadAsync(stream, file, cancellationToken).ConfigureAwait(false);
        }
    }

    // Whoever reads the file at any moment sees all of the old one or all of the new one. The new one is made beside it,
    // because a rename is one step only inside a file system.
    private static async Task ReplaceAsync(
        string path,
        ReadOnlyMemory<byte> content,
        TimeProvider time,
        CancellationToken cancellationToken
    )
    {
        UnixFileMode? mode = ModeOf(path);
        CreateFolder(Path.GetDirectoryName(path)!);
        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            FileStream stream = CreateTemporary(temporary);
            await using (stream.ConfigureAwait(false))
            {
                await stream.WriteAsync(content, cancellationToken).ConfigureAwait(false);
                if (!OperatingSystem.IsWindows() && mode is { } bits)
                {
                    File.SetUnixFileMode(stream.SafeFileHandle, bits);
                }

                stream.Flush(flushToDisk: true);
            }

            await MoveAsync(temporary, path, time, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            DeleteQuietly(temporary);
            throw;
        }
    }

    // The permissions the new file takes over, null for a file that does not exist and on Windows, where it takes those of its
    // folder. The old file is opened for writing although a rename does not ask for that right: whoever made it read-only
    // wants it to stay as it is.
    private static UnixFileMode? ModeOf(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            return File.GetUnixFileMode(stream.SafeFileHandle);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static void CreateFolder(string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder);
        }
        else
        {
            Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static FileStream CreateTemporary(string path)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous,
            BufferSize = 0,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return new FileStream(path, options);
    }

    // Windows refuses while another program has either file open, which a virus scanner or an ssh that starts does for a moment:
    // the last try comes 375 ms after the first.
    private static async Task MoveAsync(string source, string target, TimeProvider time, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(source, target, overwrite: true);
                return;
            }
            catch (Exception error)
                when (OperatingSystem.IsWindows() && attempt < MoveAttempts && error is IOException or UnauthorizedAccessException
                )
            {
                await Task.Delay(TimeSpan.FromMilliseconds(25 << (attempt - 1)), time, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}
