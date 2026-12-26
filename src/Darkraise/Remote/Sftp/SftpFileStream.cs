using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Sftp.Transfers;

namespace Darkraise.Remote.Sftp;

/// <summary>
/// An open file on the server, as <c>SftpClient.OpenFileAsync</c> gives it: a stream that reads, writes and seeks.
/// </summary>
/// <remarks>
/// <para>
/// It works asynchronously alone, because a synchronous call would hold up its thread for as long as the server takes:
/// <see cref="Read(byte[], int, int)"/>, <see cref="Write(byte[], int, int)"/>, <see cref="Flush"/>, <see cref="SetLength"/>
/// and <see cref="CopyTo(Stream, int)"/> throw <see cref="NotSupportedException"/>. And it does one thing at a time: a call
/// that comes before the last one has ended, a seek included, throws <see cref="InvalidOperationException"/>. Different
/// streams may be used at the same time.
/// </para>
/// <para>
/// Reading asks the server ahead, for more the longer it goes on in sequence. Writing gathers what it gets into pieces of
/// 32 KiB and sends them while the caller goes on. When the server refuses one, because its disk is full for example, the next
/// call throws that <see cref="SftpException"/>, and so does every call after it. <see cref="FlushAsync(CancellationToken)"/>
/// and <see cref="DisposeAsync"/> wait until the server has every write, and so does each other call that asks the server for
/// something. <c>Dispose</c> does not wait, and only the log says when something went wrong then: write <c>await using</c>.
/// </para>
/// <para>
/// A stream that was opened with <see cref="FileMode.Append"/> writes at the end of the file, wherever <see cref="Position"/>
/// stands. OpenSSH's server looks for the end itself. Other servers write where this side takes the end to be: at the length
/// that the file had when it was opened, and behind what the stream has written since. With them two programs that append to
/// one file at the same time write over each other.
/// </para>
/// <para>
/// A call that is cancelled leaves the stream usable. The server gets the bytes that a write had taken by then, up to
/// <see cref="Position"/>, and it may carry out any other request all the same. A call that needs the server throws a
/// <see cref="RemoteException"/> once the session has ended, and an <see cref="ObjectDisposedException"/> once the client is
/// disposed. So does every call once the stream is disposed.
/// </para>
/// <para>
/// Nobody looks at what a path leads to before it is opened. A named pipe (FIFO) holds up everything that the client does until
/// another program opens the other end of the pipe, because OpenSSH's server waits for that.
/// </para>
/// <para>
/// The stream belongs to whoever opened it, and is disposed before its client.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SftpFileStream : Stream
{
    // What one READ asks for and one WRITE brings, unless the server takes less.
    private const int PieceLength = 32 * 1024;

    private readonly SftpHandle _handle;
    private readonly SftpSession _session;

    // Reads and writes share it, so what was read ahead is given up before a write waits for room.
    private readonly SftpWindow _window;
    private readonly bool _canRead;
    private readonly bool _canWrite;

    // The end that the file had when it was opened to append to, else null. Nothing before it is touched.
    private readonly long? _appendStart;

    // Taken by the call that is under way, and for good by the one that closes the file.
    private readonly SemaphoreSlim _turn = new(1, 1);

    // The answer that reads are served from, the offset of its first byte, and the offset where _reader goes on.
    private SftpReadPipeline? _reader;
    private SftpReply? _answer;
    private long _answerStart;
    private long _readEnd;

    // Null when the server has every byte that was written. The WRITE that gathers bytes, null when there are none, and the
    // offset behind the last byte that was taken.
    private SftpWritePipeline? _writer;
    private SftpMessage? _message;
    private Memory<byte> _room;
    private int _gathered;
    private long _writeEnd;

    // Where a stream that appends writes next.
    private long _appendAt;
    private long _length;
    private long _position;
    private int _disposed;

    private SftpFileStream(SftpHandle handle, FileAccess access, long length, bool appends)
    {
        _handle = handle;
        _session = handle.Session;
        _window = new SftpWindow(_session);
        _canRead = access.HasFlag(FileAccess.Read);
        _canWrite = access.HasFlag(FileAccess.Write);
        _length = length;
        if (appends)
        {
            _appendStart = length;
            _appendAt = length;
            _position = length;
        }
    }

    /// <summary>Whether the file was opened to be read. False once the stream is disposed.</summary>
    public override bool CanRead => _canRead && !IsDisposed;

    /// <summary>Whether the file was opened to be written to. False once the stream is disposed.</summary>
    public override bool CanWrite => _canWrite && !IsDisposed;

    /// <summary>True until the stream is disposed.</summary>
    public override bool CanSeek => !IsDisposed;

    /// <summary>
    /// The length of the file in bytes, as far as the stream knows it: what the server said when the file was opened or in the
    /// last <see cref="GetAttributesAsync"/>, or what reading, writing and <see cref="SetLengthAsync"/> have shown since. It
    /// starts at 0 when the server did not say.
    /// </summary>
    /// <remarks>
    /// The server is not asked for it, so another program may have changed the file. A file that the server makes up while it is
    /// read, such as those of <c>/proc</c>, says 0 and has bytes all the same: read until a read gives none.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The stream is disposed.</exception>
    public override long Length
    {
        get
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            return _length;
        }
    }

    /// <summary>
    /// Where the next read or write starts, in bytes from the start of the file. Setting it asks the server for nothing. It may
    /// lie behind the end, where a read finds nothing and a write leaves zeros between the old end and itself.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    /// <exception cref="IOException">
    /// The file was opened to append to, and the value lies before the end that it had then.
    /// </exception>
    /// <exception cref="InvalidOperationException">Another call has not ended yet.</exception>
    /// <exception cref="ObjectDisposedException">The stream is disposed.</exception>
    public override long Position
    {
        get
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            return _position;
        }
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            Seek(value, SeekOrigin.Begin);
        }
    }

    private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    /// <summary>
    /// Reads the next bytes of the file: as many as the next answer of the server holds, 32 KiB at the most. So it may give fewer
    /// than <paramref name="buffer"/> has room for although the file goes on.
    /// <see cref="Stream.ReadExactlyAsync(Memory{byte}, CancellationToken)"/> fills a whole buffer.
    /// </summary>
    /// <param name="buffer">Where the bytes go.</param>
    /// <param name="cancellationToken">Cancels the call. No byte is lost: the next call reads them.</param>
    /// <returns>
    /// The number of bytes read. 0 at the end of the file, or for an empty buffer. The end is not final: the next call asks
    /// again, and so it follows a file that grows.
    /// </returns>
    /// <exception cref="NotSupportedException">The file was not opened to be read.</exception>
    /// <exception cref="InvalidOperationException">Another call has not ended yet.</exception>
    /// <exception cref="SftpException">The server refused to read, or it has refused an earlier write.</exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The stream or its client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Enter();
        try
        {
            await StartReadingAsync(cancellationToken).ConfigureAwait(false);
            if (buffer.IsEmpty || !await FindAnswerAsync(cancellationToken).ConfigureAwait(false))
            {
                return 0;
            }

            ReadOnlyMemory<byte> bytes = RestOfAnswer();
            int count = Math.Min(buffer.Length, bytes.Length);
            bytes[..count].CopyTo(buffer);
            Advance(count);
            return count;
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <inheritdoc cref="ReadAsync(Memory{byte}, CancellationToken)" />
    /// <param name="buffer">The array that the bytes go into.</param>
    /// <param name="offset">Where in the array the first of them goes.</param>
    /// <param name="count">The most bytes to read.</param>
    /// <param name="cancellationToken">Cancels the call. No byte is lost: the next call reads them.</param>
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    /// <summary>
    /// Takes the bytes and moves <see cref="Position"/> behind them. The server has them when a later
    /// <see cref="FlushAsync(CancellationToken)"/> or <see cref="DisposeAsync"/> has succeeded. What it refuses is thrown by a
    /// later call.
    /// </summary>
    /// <param name="buffer">The bytes. They are copied.</param>
    /// <param name="cancellationToken">
    /// Cancels the call. The bytes that it had taken by then are written all the same, and <see cref="Position"/> stands behind
    /// the last of them.
    /// </param>
    /// <returns>A task that is done when the stream has taken every byte.</returns>
    /// <exception cref="NotSupportedException">The file was not opened to be written to.</exception>
    /// <exception cref="InvalidOperationException">Another call has not ended yet.</exception>
    /// <exception cref="IOException">The file would become longer than a file can be.</exception>
    /// <exception cref="SftpException">The server has refused an earlier write.</exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The stream or its client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Enter();
        try
        {
            SftpWritePipeline writer = await StartWritingAsync(buffer.Length, cancellationToken).ConfigureAwait(false);
            while (!buffer.IsEmpty)
            {
                _message ??= writer.Rent(Math.Min(PieceLength, _session.Hello.MaxWriteLength), out _room);
                int count = Math.Min(buffer.Length, _room.Length - _gathered);
                buffer[..count].CopyTo(_room[_gathered..]);
                buffer = buffer[count..];
                _gathered += count;
                Advance(count);
                _writeEnd = _position;
                _appendAt = _position;
                if (_gathered == _room.Length)
                {
                    await SendGatheredAsync(writer, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <inheritdoc cref="WriteAsync(ReadOnlyMemory{byte}, CancellationToken)" />
    /// <param name="buffer">The array that holds the bytes. They are copied.</param>
    /// <param name="offset">Where in the array the first of them is.</param>
    /// <param name="count">How many there are.</param>
    /// <param name="cancellationToken">
    /// Cancels the call. The bytes that it had taken by then are written all the same, and <see cref="Position"/> stands behind
    /// the last of them.
    /// </param>
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    /// <summary>
    /// Copies the file into another stream, from <see cref="Position"/> to its end. A slow destination slows the server down and
    /// takes no more memory than a fast one.
    /// </summary>
    /// <param name="destination">The stream that gets the bytes. It stays the caller's.</param>
    /// <param name="bufferSize">Without effect, but it has to be above 0.</param>
    /// <param name="cancellationToken">
    /// Cancels the call. <see cref="Position"/> then stands before the bytes that <paramref name="destination"/> has not taken
    /// whole.
    /// </param>
    /// <returns>A task that is done when the file was copied to its end.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="destination"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="bufferSize"/> is not above 0.</exception>
    /// <exception cref="NotSupportedException">
    /// The file was not opened to be read, or <paramref name="destination"/> cannot be written to.
    /// </exception>
    /// <exception cref="InvalidOperationException">Another call has not ended yet.</exception>
    /// <exception cref="SftpException">The server refused to read, or it has refused an earlier write.</exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">
    /// The stream, its client or <paramref name="destination"/> is disposed.
    /// </exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
    {
        ValidateCopyToArguments(destination, bufferSize);
        Enter();
        try
        {
            await StartReadingAsync(cancellationToken).ConfigureAwait(false);
            while (await FindAnswerAsync(cancellationToken).ConfigureAwait(false))
            {
                ReadOnlyMemory<byte> bytes = RestOfAnswer();
                await destination.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                Advance(bytes.Length);

                // Who disposes the stream meanwhile waits for this call, and not for the rest of the file.
                ObjectDisposedException.ThrowIf(IsDisposed, this);
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>
    /// Moves <see cref="Position"/>. The server is asked for nothing, and <see cref="SeekOrigin.End"/> counts from the
    /// <see cref="Length"/> that the stream knows.
    /// </summary>
    /// <param name="offset">How far from <paramref name="origin"/>, in bytes.</param>
    /// <param name="origin">What it counts from.</param>
    /// <returns>The new position, in bytes from the start of the file.</returns>
    /// <exception cref="ArgumentException"><paramref name="origin"/> is none of the origins.</exception>
    /// <exception cref="IOException">
    /// The new position would lie before the start of the file or, when the file was opened to append to, before the end that it
    /// had then. The old one stays.
    /// </exception>
    /// <exception cref="InvalidOperationException">Another call has not ended yet.</exception>
    /// <exception cref="ObjectDisposedException">The stream is disposed.</exception>
    public override long Seek(long offset, SeekOrigin origin)
    {
        Enter();
        try
        {
            long position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                SeekOrigin.End => _length + offset,
                _ => throw new ArgumentException("There is no such origin.", nameof(origin)),
            };
            if (position < 0)
            {
                throw new IOException("A file has no such position.");
            }

            if (position < _appendStart)
            {
                throw BeforeAppendStart();
            }

            _position = position;
            return position;
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>
    /// Asks the server for the attributes of the open file, once it has every earlier write, and takes the length among them
    /// over into <see cref="Length"/>. It is this file even when its name leads to another one by now.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The attributes. One that the server did not send is null.</returns>
    /// <exception cref="InvalidOperationException">Another call has not ended yet.</exception>
    /// <exception cref="SftpException">The server refused, or it has refused an earlier write.</exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The stream or its client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task<SftpAttributes> GetAttributesAsync(CancellationToken cancellationToken = default)
    {
        Enter();
        try
        {
            await CompleteWritesAsync(cancellationToken).ConfigureAwait(false);
            SftpAttributes attributes = await _handle.GetAttributesAsync(cancellationToken).ConfigureAwait(false);
            if (attributes.Length is { } length)
            {
                _length = length;
                // Never back: some servers know a file's length only once it is closed, and from an end that lies too low the
                // stream would write over what it has appended itself.
                _appendAt = Math.Max(_appendAt, length);
            }

            return attributes;
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>
    /// Cuts the file off, or lengthens it with zeros. <see cref="Position"/> moves to the new end when it lies behind it.
    /// </summary>
    /// <param name="length">The new length in bytes, from 0 on.</param>
    /// <param name="cancellationToken">
    /// Cancels the call. The server may change the length all the same, and then only <see cref="GetAttributesAsync"/> says how
    /// long the file is.
    /// </param>
    /// <returns>A task that is done when the file has its new length.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="length"/> is negative.</exception>
    /// <exception cref="NotSupportedException">The file was not opened to be written to.</exception>
    /// <exception cref="IOException">
    /// The file was opened to append to, and <paramref name="length"/> lies before the end that it had then.
    /// </exception>
    /// <exception cref="InvalidOperationException">Another call has not ended yet.</exception>
    /// <exception cref="SftpException">The server refused, or it has refused an earlier write.</exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The stream or its client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task SetLengthAsync(long length, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        Enter();
        try
        {
            ExpectWritable();
            if (length < _appendStart)
            {
                throw BeforeAppendStart();
            }

            cancellationToken.ThrowIfCancellationRequested();
            ForgetReads();
            await CompleteWritesAsync(cancellationToken).ConfigureAwait(false);
            await _handle.SetAttributesAsync(new SftpAttributes { Length = length }, cancellationToken).ConfigureAwait(false);
            _length = length;
            _appendAt = length;
            _position = Math.Min(_position, length);
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>
    /// Asks how large the file system is that the file lies on, and how much of it is free, once the server has every earlier
    /// write.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>
    /// The figures, or null when the server cannot give any, because it lacks <see cref="SftpExtensions.FStatVfs"/>.
    /// </returns>
    /// <exception cref="InvalidOperationException">Another call has not ended yet.</exception>
    /// <exception cref="SftpException">
    /// The server refused for another reason, or it has refused an earlier write.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The stream or its client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task<SftpVolume?> TryGetVolumeAsync(CancellationToken cancellationToken = default)
    {
        Enter();
        try
        {
            await CompleteWritesAsync(cancellationToken).ConfigureAwait(false);
            return await AskForVolumeAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>
    /// Waits until the server has every write, and throws the refusal when it did not take one. The bytes may still be in the
    /// server's memory alone: <see cref="FlushToDiskAsync"/> has them put on its disk.
    /// </summary>
    /// <param name="cancellationToken">Cancels the wait. The writes go on.</param>
    /// <returns>A task that is done when every write was acknowledged.</returns>
    /// <exception cref="InvalidOperationException">Another call has not ended yet.</exception>
    /// <exception cref="SftpException">The server has refused a write.</exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The stream or its client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public override async Task FlushAsync(CancellationToken cancellationToken)
    {
        Enter();
        try
        {
            await CompleteWritesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>
    /// Waits until the server has every write, and then until it has put the file on its disk, so that the file outlives a power
    /// cut. That can take minutes, and OpenSSH's server does nothing else for the client meanwhile.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call. The server may carry it out all the same.</param>
    /// <returns>
    /// True when the file is on the disk. False when the server cannot be asked for that, because it lacks
    /// <see cref="SftpExtensions.FSync"/>: it has every write, but nobody can say when they reach the disk.
    /// </returns>
    /// <exception cref="InvalidOperationException">Another call has not ended yet.</exception>
    /// <exception cref="SftpException">The server refused, or it has refused an earlier write.</exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The stream or its client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task<bool> FlushToDiskAsync(CancellationToken cancellationToken = default)
    {
        Enter();
        try
        {
            await CompleteWritesAsync(cancellationToken).ConfigureAwait(false);
            return await AskForFlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>Not supported. Use <see cref="ReadAsync(Memory{byte}, CancellationToken)"/>.</summary>
    /// <param name="buffer">Without effect.</param>
    /// <param name="offset">Without effect.</param>
    /// <param name="count">Without effect.</param>
    /// <returns>Nothing, for it always throws.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    public override int Read(byte[] buffer, int offset, int count) => throw NotSynchronous(nameof(ReadAsync));

    /// <summary>Not supported. Use <see cref="WriteAsync(ReadOnlyMemory{byte}, CancellationToken)"/>.</summary>
    /// <param name="buffer">Without effect.</param>
    /// <param name="offset">Without effect.</param>
    /// <param name="count">Without effect.</param>
    /// <exception cref="NotSupportedException">Always.</exception>
    public override void Write(byte[] buffer, int offset, int count) => throw NotSynchronous(nameof(WriteAsync));

    /// <summary>Not supported. Use <see cref="FlushAsync(CancellationToken)"/>.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public override void Flush() => throw NotSynchronous(nameof(FlushAsync));

    /// <summary>Not supported. Use <see cref="SetLengthAsync"/>.</summary>
    /// <param name="value">Without effect.</param>
    /// <exception cref="NotSupportedException">Always.</exception>
    public override void SetLength(long value) => throw NotSynchronous(nameof(SetLengthAsync));

    /// <summary>Not supported. Use <see cref="CopyToAsync(Stream, int, CancellationToken)"/>.</summary>
    /// <param name="destination">Without effect.</param>
    /// <param name="bufferSize">Without effect.</param>
    /// <exception cref="NotSupportedException">Always.</exception>
    public override void CopyTo(Stream destination, int bufferSize) => throw NotSynchronous(nameof(CopyToAsync));

    /// <summary>
    /// Waits for the call that is under way, sends what is left, waits until the server has every write and has closed the file,
    /// and throws what went wrong. That takes as long as the server does, unless the client is disposed meanwhile. Only the
    /// first call does anything.
    /// </summary>
    /// <returns>A task that is done when the file is closed.</returns>
    /// <exception cref="SftpException">The server has refused a write, or to close the file.</exception>
    /// <exception cref="RemoteException">The session has ended, so nobody can say which of the last writes were made.</exception>
    /// <exception cref="ObjectDisposedException">The client was disposed before the file was closed.</exception>
    public override async ValueTask DisposeAsync()
    {
        try
        {
            if (TryDispose())
            {
                await CloseFileAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }

    // What opening a file is for the client. FileStream's rules decide which mode goes with which access.
    internal static async Task<SftpFileStream> OpenAsync(
        SftpSession session,
        string path,
        FileMode mode,
        FileAccess access,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(path);
        SftpOpenFlags flags = FlagsOf(mode, access);
        SftpHandle handle = await session
            .OpenHandleAsync(path, flags, permissions: null, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            SftpAttributes attributes = await handle.GetAttributesAsync(cancellationToken).ConfigureAwait(false);
            long length = attributes.Length ?? 0;
            if (attributes.Type == SftpFileType.Directory)
            {
                throw Unusable(handle, "is a directory", SftpError.Failure);
            }

            if (mode == FileMode.Append && attributes.Length is null)
            {
                throw Unusable(
                    handle,
                    "has no length that the server tells, so its end is not known",
                    SftpError.OperationUnsupported
                );
            }

            if (mode == FileMode.Truncate)
            {
                length = 0;
                await handle.SetAttributesAsync(new SftpAttributes { Length = 0 }, cancellationToken).ConfigureAwait(false);
            }

            return new SftpFileStream(handle, access, length, appends: mode == FileMode.Append);
        }
        catch
        {
            handle.Leave();
            throw;
        }
    }

    /// <summary>
    /// Sends what is left and has the file closed, but waits for nothing. A write that fails then is a warning in the log and
    /// nothing else, so a stream that was written to is ended with <see cref="DisposeAsync"/>.
    /// </summary>
    /// <param name="disposing">True when <c>Dispose</c> calls it.</param>
    protected override void Dispose(bool disposing)
    {
        if (disposing && TryDispose())
        {
            _ = CloseFileUnwatchedAsync();
        }

        base.Dispose(disposing);
    }

    private static SftpOpenFlags FlagsOf(FileMode mode, FileAccess access)
    {
        SftpOpenFlags flags = mode switch
        {
            FileMode.Open or FileMode.Truncate => 0,
            FileMode.CreateNew => SftpOpenFlags.Create | SftpOpenFlags.Exclusive,
            FileMode.Create => SftpOpenFlags.Create | SftpOpenFlags.Truncate,
            FileMode.OpenOrCreate => SftpOpenFlags.Create,
            FileMode.Append => SftpOpenFlags.Create | SftpOpenFlags.Append,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "There is no such mode."),
        };
        if (access is < FileAccess.Read or > FileAccess.ReadWrite)
        {
            throw new ArgumentOutOfRangeException(nameof(access), access, "There is no such access.");
        }

        bool reads = access.HasFlag(FileAccess.Read);
        bool writes = access.HasFlag(FileAccess.Write);
        if (!writes && mode is not (FileMode.Open or FileMode.OpenOrCreate))
        {
            throw new ArgumentException($"{nameof(FileMode)}.{mode} needs the right to write.", nameof(access));
        }

        if (reads && mode == FileMode.Append)
        {
            throw new ArgumentException("A file that is appended to cannot be read through the same stream.", nameof(access));
        }

        return flags | (reads ? SftpOpenFlags.Read : 0) | (writes ? SftpOpenFlags.Write : 0);
    }

    private static SftpException Unusable(SftpHandle handle, string fault, SftpError reason) =>
        new($"\"{RemoteText.EscapeShort(handle.Path)}\" {fault}.", reason, handle.Path, handle.Session.Settings.Endpoint);

    private static NotSupportedException NotSynchronous(string instead) =>
        new($"This stream works asynchronously alone. Use {instead}.");

    private static IOException BeforeAppendStart() =>
        new("The file was opened to append to, and what it held then stays as it is.");

    // True for the first call alone.
    private bool TryDispose() => Interlocked.Exchange(ref _disposed, 1) == 0;

    // Each call goes on where the last one has left the stream, so there is one at a time.
    private void Enter()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        bool isAlone = _turn.Wait(0);
        if (isAlone && !IsDisposed)
        {
            return;
        }

        if (isAlone)
        {
            _turn.Release();
        }

        ObjectDisposedException.ThrowIf(IsDisposed, this);
        throw new InvalidOperationException("Another call has not ended yet. This stream does one thing at a time.");
    }

    private void ExpectWritable()
    {
        if (!_canWrite)
        {
            throw new NotSupportedException("This stream cannot be written to.");
        }
    }

    // Behind bytes that were read or written. The file has those at least, whatever was known of its length.
    private void Advance(int count)
    {
        _position += count;
        _length = Math.Max(_length, _position);
    }

    // A read sees what was written before it.
    private async ValueTask StartReadingAsync(CancellationToken cancellationToken)
    {
        if (!_canRead)
        {
            throw new NotSupportedException("This stream cannot be read.");
        }

        await CompleteWritesAsync(cancellationToken).ConfigureAwait(false);
    }

    // Makes _answer the one that holds the byte at _position. False where the file has none.
    private async ValueTask<bool> FindAnswerAsync(CancellationToken cancellationToken)
    {
        if (_answer is not null && _position >= _answerStart && _position < _readEnd)
        {
            return true;
        }

        _answer?.Dispose();
        _answer = null;
        if (_reader is null || _position != _readEnd)
        {
            _reader?.Abandon();
            long? end = _length > _position ? _length : null;
            _reader = new SftpReadPipeline(_window, _handle, _position, end, PieceLength, rampUp: true);
            _readEnd = _position;
        }

        _answer = await _reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (_answer is null)
        {
            // By the next read the file may go on, and a new pipeline reads that in whole pieces again.
            _reader = null;
            return false;
        }

        _answerStart = _readEnd;
        _readEnd += _answer.Body.Length;
        return true;
    }

    private ReadOnlyMemory<byte> RestOfAnswer() => _answer!.Body[(int)(_position - _answerStart)..];

    // What was read ahead holds room that a write needs and that reading alone gives back, and behind a write or a new length it
    // is out of date.
    private void ForgetReads()
    {
        _answer?.Dispose();
        _answer = null;
        _reader?.Abandon();
        _reader = null;
    }

    // The pipeline whose next byte belongs at _position. A write that does not go on where the last one ended waits until the
    // server has that one, because the two may overlap and a server may run them in any order.
    private async ValueTask<SftpWritePipeline> StartWritingAsync(int count, CancellationToken cancellationToken)
    {
        ExpectWritable();
        cancellationToken.ThrowIfCancellationRequested();
        ForgetReads();
        long start = _appendStart is null ? _position : _appendAt;
        if (count > long.MaxValue - start)
        {
            throw new IOException("The file would become longer than a file can be.");
        }

        if (_writer is not null && start == _writeEnd)
        {
            await _writer.CheckAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await CompleteWritesAsync(cancellationToken).ConfigureAwait(false);
            _writer = new SftpWritePipeline(_window, _handle, start, _appendStart is null ? long.MaxValue : 1);
            _writeEnd = start;
        }

        _position = start;
        return _writer;
    }

    // A cancelled call leaves the message where it is, for its bytes were taken.
    private async ValueTask SendGatheredAsync(SftpWritePipeline writer, CancellationToken cancellationToken)
    {
        await writer.WriteAsync(_message!, _gathered, cancellationToken).ConfigureAwait(false);
        _message = null;
        _gathered = 0;
    }

    // Done when the server has every byte that was written. Once it has refused one, this throws that refusal each time.
    private async ValueTask CompleteWritesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_writer is null)
        {
            return;
        }

        if (_message is not null)
        {
            await SendGatheredAsync(_writer, cancellationToken).ConfigureAwait(false);
        }

        await _writer.CompleteAsync(cancellationToken).ConfigureAwait(false);
        _writer = null;
    }

    private async Task<SftpVolume?> AskForVolumeAsync(CancellationToken cancellationToken)
    {
        if (!_session.Hello.Extensions.HasFlag(SftpExtensions.FStatVfs))
        {
            return null;
        }

        RemoteEndpoint? endpoint = _session.Settings.Endpoint;
        try
        {
            return await _session
                .AskAsync(
                    Extended("fstatvfs@openssh.com"),
                    SftpMessageType.ExtendedReply,
                    body => SftpAnswers.Volume(body, endpoint),
                    "describe the file system of",
                    _handle.Path,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (SftpException e) when (e.Reason == SftpError.OperationUnsupported)
        {
            return null;
        }
    }

    private async Task<bool> AskForFlushAsync(CancellationToken cancellationToken)
    {
        if (!_session.Hello.Extensions.HasFlag(SftpExtensions.FSync))
        {
            return false;
        }

        try
        {
            return await _session
                .AskAsync(
                    Extended("fsync@openssh.com"),
                    SftpMessageType.Status,
                    static _ => true,
                    "flush",
                    _handle.Path,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (SftpException e) when (e.Reason == SftpError.OperationUnsupported)
        {
            return false;
        }
    }

    // A request of an extension that names the open file.
    private SftpMessage Extended(string name) => new SftpMessage(SftpMessageType.Extended).Text(name).Bytes(_handle.Value.Span);

    private async Task CloseFileAsync()
    {
        await _turn.WaitAsync().ConfigureAwait(false);
        ForgetReads();
        try
        {
            await CompleteWritesAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            _message?.Release();
            _handle.Leave();
            throw;
        }

        await _handle.CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private async Task CloseFileUnwatchedAsync()
    {
        try
        {
            await CloseFileAsync().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            // Nothing is lost when the server has every write. A server that refuses the CLOSE says that it has not.
            if (_writer is not null || (_canWrite && e is SftpException))
            {
                SftpLog.FailedAfterDispose(_session.Settings, _handle.Path, e);
            }
        }
    }
}
