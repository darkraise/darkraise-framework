namespace Darkraise.Web.Networking;

/// <summary>
/// An HTTP/1.1 connection that leaves the lines out of an answer's head that are no headers, as Chrome does, and empty lines
/// before it. The transport would give up the whole answer for one of them, and old servers send such lines.
/// </summary>
/// <remarks>
/// A connection carries many answers, and what looks like a head may be a part of a body. So only the bytes after the first
/// write of a new request are read as one, and <see cref="BeginRequest"/> marks which writes belong to one request.
/// </remarks>
/// <param name="stream">The connection, decrypted.</param>
/// <param name="maxHead">The most bytes to look through; a longer head is given on as it is.</param>
internal sealed class HeadMender(Stream stream, int maxHead) : Stream
{
    private const int FirstBuffer = 4096;

    private static readonly AsyncLocal<object?> Request = new();

    // A value that no request has.
    private object? _request = new();
    private volatile bool _isNew;
    private volatile bool _isHead;

    // What is held: up to _mended it can be given on, from _given; from _line there is a line whose end has not come.
    private byte[] _held = [];
    private int _given;
    private int _mended;
    private int _line;
    private int _searched;
    private int _count;
    private int _headBytes;
    private bool _hasStatus;
    private bool _isInterim;
    private bool _isDropping;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <summary>Says that what the caller's asynchronous method sends from here on is a request of its own.</summary>
    public static void BeginRequest() => Request.Value = new object();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        while (true)
        {
            if (_given < _mended)
                return Give(buffer.Span);
            if (!_isHead)
            {
                int read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                // A read that was begun on the idle connection ends with the first bytes of the next answer.
                if (!_isHead || read == 0)
                    return read;
                StartIfNew();
                Reserve(read);
                buffer.Span[..read].CopyTo(_held);
                _count = read;
            }
            else
            {
                // It waits until there is something, and takes nothing.
                if (buffer.IsEmpty)
                    return await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                StartIfNew();
                Reserve(FirstBuffer);
                int read = await stream.ReadAsync(_held.AsMemory(_count), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    if (_count == _line)
                        return 0;
                    GiveUp();
                    continue;
                }
                _count += read;
            }
            Mend();
        }
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Expect();
        return stream.WriteAsync(buffer, cancellationToken);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Write(byte[] buffer, int offset, int count)
    {
        Expect();
        stream.Write(buffer, offset, count);
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => stream.FlushAsync(cancellationToken);

    public override void Flush() => stream.Flush();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            stream.Dispose();
        base.Dispose(disposing);
    }

    private void Expect()
    {
        object? request = Request.Value;
        if (ReferenceEquals(request, _request))
            return;
        _request = request;
        _isNew = true;
        _isHead = true;
    }

    private void StartIfNew()
    {
        if (!_isNew)
            return;
        _isNew = false;
        _headBytes = _given = _mended = _line = _searched = _count = 0;
        _hasStatus = _isInterim = _isDropping = false;
    }

    // Moves what is not given on to the front and makes room behind it.
    private void Reserve(int more)
    {
        if (_line > 0)
        {
            _held.AsSpan(_line, _count - _line).CopyTo(_held);
            (_count, _searched) = (_count - _line, _searched - _line);
            _given = _mended = _line = 0;
        }
        if (_held.Length - _count < more)
            Array.Resize(ref _held, Math.Max(_held.Length * 2, _count + more));
    }

    private int Give(Span<byte> buffer)
    {
        int length = Math.Min(buffer.Length, _mended - _given);
        _held.AsSpan(_given, length).CopyTo(buffer);
        _given += length;
        // A connection is idle for long, and there may be many.
        if (_given == _mended && !_isHead)
        {
            _held = [];
            _given = _mended = _line = _searched = _count = 0;
        }
        return length;
    }

    private void Mend()
    {
        while (_isHead && _held.AsSpan(_searched, _count - _searched).IndexOf((byte)'\n') is >= 0 and var length)
        {
            int next = _searched + length + 1;
            Span<byte> line = _held.AsSpan(_line, next - _line);
            _headBytes += line.Length;
            if (IsKept(line.TrimEnd("\r\n"u8)))
            {
                line.CopyTo(_held.AsSpan(_mended));
                _mended += line.Length;
            }
            _line = _searched = next;
        }
        if (!_isHead || _headBytes + _count - _line > maxHead)
            GiveUp();
        else
            _searched = _count;
    }

    // The rest is given on as it is.
    private void GiveUp()
    {
        _isHead = false;
        _held.AsSpan(_line, _count - _line).CopyTo(_held.AsSpan(_mended));
        _mended += _count - _line;
        _line = _searched = _count = _mended;
    }

    private bool IsKept(ReadOnlySpan<byte> line)
    {
        if (line.IsEmpty)
        {
            if (!_hasStatus)
                return false;
            // An interim answer is followed by another one.
            _isHead = _isInterim;
            _hasStatus = false;
            return true;
        }
        if (!_hasStatus)
        {
            _hasStatus = true;
            _isInterim = line.StartsWith("HTTP/1."u8) && line.Length > 9 && line[9] == '1' && !line[9..].StartsWith("101"u8);
            // A continued line has to continue a header.
            _isDropping = true;
            return true;
        }
        if (line[0] is (byte)' ' or (byte)'\t')
            return !_isDropping;
        int colon = line.IndexOf((byte)':');
        _isDropping = colon < 0 || !PageRequestHeaders.IsToken(line[..colon].TrimEnd((byte)' '));
        return !_isDropping;
    }
}
