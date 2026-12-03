using System.Buffers.Binary;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Postgres.Protocol;

// Reads backend messages from a stream into one buffer. Every declared length and count is checked against the
// limits before the buffer grows for it; a DataRow is validated field by field as it arrives, so a declared field
// size above its cap is refused before the bytes it names are requested. The buffer grows by doubling, clamped to the
// current message, so no request exceeds the largest permitted message plus its 5 header bytes.
[Experimental("DRDATA001")]
internal sealed class MessageReader : IDisposable
{
    internal const int InitialBufferSize = 8192;

    // Until the first ReadyForQuery the peer may be any endpoint that accepted the socket (no TLS, or before
    // authentication ends), so its messages are held to a fixed bound far below the DatabaseLimits caps meant for results.
    internal const int MaxStartupMessageBytes = 64 * 1024;

    private const int HeaderSize = 5;

    private readonly Stream _stream;
    private readonly DatabaseLimits _limits;
    private byte[] _buffer;
    private int _position;
    private int _filled;
    private int _messageStart;
    private int[] _fieldOffsets = [];
    private int[] _fieldLengths = [];
    private int _fieldCount;
    private int _walkCount;
    private int _walkField;
    private int _walkPosition;
    private long _aheadOffset;
    private int _readyAhead;
    private bool _aheadStopped;
    private bool _disposed;

    // Set by the connection before its first startup read; cleared when a ReadyForQuery is returned.
    internal bool InStartup { get; set; }

    public MessageReader(Stream stream, DatabaseLimits limits)
    {
        _stream = stream;
        _limits = limits;
        _buffer = DatabaseBuffers.Rent(InitialBufferSize);
    }

    // The current DataRow's fields; valid until the next read.
    public int FieldCount => _fieldCount;

    public bool IsNull(int ordinal) => _fieldLengths[CheckOrdinal(ordinal)] < 0;

    public ReadOnlySpan<byte> GetField(int ordinal)
    {
        int length = _fieldLengths[CheckOrdinal(ordinal)];
        return length < 0 ? [] : _buffer.AsSpan(_messageStart + HeaderSize + _fieldOffsets[ordinal], length);
    }

    // A read-ahead still running when its pipeline's write ended (WritePump); the next read waits for it first, so that
    // wait is a wait for the server like any other.
    private Task<int>? _pendingAhead;

    public ValueTask<BackendMessage> ReadAsync(CancellationToken cancellationToken) =>
        ReadAsync(long.MaxValue, cancellationToken);

    // deadline is a Stopwatch timestamp; long.MaxValue means none.
    public ValueTask<BackendMessage> ReadAsync(long deadline, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (deadline != long.MaxValue && Stopwatch.GetTimestamp() >= deadline)
        {
            throw new DatabaseTimeoutException(
                "The server did not answer within the command timeout.",
                isTransient: false,
                outcomeUnknown: true
            );
        }

        _fieldCount = 0;
        int available = _filled - _position;
        if (_pendingAhead is null && available >= HeaderSize)
        {
            byte type = _buffer[_position];
            int bodyLength = CheckHeader(type, BinaryPrimitives.ReadInt32BigEndian(_buffer.AsSpan(_position + 1)));
            if (available - HeaderSize >= bodyLength)
            {
                return new ValueTask<BackendMessage>(Complete(type, bodyLength, rowWalked: false));
            }
        }

        return ReadSlowAsync(cancellationToken);
    }

    // A whole message (header and body) is buffered and no read-ahead is pending, so the next read does not wait.
    internal bool HasBufferedMessage
    {
        get
        {
            int available = _filled - _position;
            return !_disposed
                && _pendingAhead is null
                && available >= HeaderSize
                && available - HeaderSize >= BinaryPrimitives.ReadInt32BigEndian(_buffer.AsSpan(_position + 1)) - 4;
        }
    }

    // The type of the next message when its header is buffered; 0 otherwise.
    internal byte BufferedType => !_disposed && _filled - _position >= HeaderSize ? _buffer[_position] : (byte)0;

    // The ReadyForQuery messages among the bytes read ahead; the read-ahead walks only message headers to count them.
    public int ReadyAhead => _readyAhead;

    // False once MaxDrainBytes are buffered unread, or once a header read ahead is malformed (the reader reports it).
    public bool CanReadAhead => !_aheadStopped && _filled - _position < _limits.MaxDrainBytes;

    // Starts reading ahead while a long write is in flight (WritePump), from the unread bytes already buffered.
    public void BeginReadAhead()
    {
        _aheadOffset = 0;
        _readyAhead = 0;
        _aheadStopped = false;
        CountReady();
    }

    // One read from the stream into the buffer, unparsed, keeping at most MaxDrainBytes unread; returns the bytes read
    // (0 at the end of the stream). Must not overlap any other read of this reader.
    public async ValueTask<int> ReadAheadAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int unread = _filled - _position;
        if (_filled == _buffer.Length)
        {
            if (_position > 0)
            {
                Compact();
            }
            else
            {
                Grow((int)Math.Min(2L * _buffer.Length, _limits.MaxDrainBytes));
            }
        }

        int room = Math.Min(_buffer.Length - _filled, _limits.MaxDrainBytes - unread);
        int read = await _stream.ReadAsync(_buffer.AsMemory(_filled, room)).ConfigureAwait(false);
        _filled += read;
        CountReady();
        return read;
    }

    // Takes over a read-ahead the write no longer waits for; nothing else reads until it ends.
    public void Adopt(Task<int> read) => _pendingAhead = read;

    // Returns an oversized buffer to the pool once the connection is idle.
    public void Reset()
    {
        if (_filled == _position && _buffer.Length > InitialBufferSize)
        {
            DatabaseBuffers.Return(_buffer);
            _buffer = DatabaseBuffers.Rent(InitialBufferSize);
            _filled = _position = _messageStart = 0;
            _fieldCount = 0;
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            if (_pendingAhead is { IsCompleted: false } pending)
            {
                // The read may still write into the buffer, so it does not go back to the pool.
                _ = pending.ContinueWith(static t => _ = t.Exception, TaskScheduler.Default);
            }
            else
            {
                DatabaseBuffers.Return(_buffer);
            }

            _pendingAhead = null;
            _buffer = [];
        }
    }

    private async ValueTask<BackendMessage> ReadSlowAsync(CancellationToken cancellationToken)
    {
        if (_pendingAhead is { } ahead)
        {
            _pendingAhead = null;
            try
            {
                await ahead.ConfigureAwait(false);
            }
            catch (IOException e)
            {
                throw new DatabaseConnectionException(
                    "The connection to the server broke while reading.",
                    isTransient: false,
                    outcomeUnknown: true,
                    e
                );
            }
        }

        await EnsureAsync(HeaderSize, HeaderSize, cancellationToken).ConfigureAwait(false);
        byte type = _buffer[_position];
        int bodyLength = CheckHeader(type, BinaryPrimitives.ReadInt32BigEndian(_buffer.AsSpan(_position + 1)));
        int total = HeaderSize + bodyLength;
        if (type == (byte)'D')
        {
            BeginRow();
            int needed;
            while ((needed = WalkRow(Math.Min(_filled - _position - HeaderSize, bodyLength), bodyLength)) >= 0)
            {
                await EnsureAsync(HeaderSize + needed, total, cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            await EnsureAsync(total, total, cancellationToken).ConfigureAwait(false);
        }

        return Complete(type, bodyLength, rowWalked: true);
    }

    private BackendMessage Complete(byte type, int bodyLength, bool rowWalked)
    {
        _messageStart = _position;
        if (type == (byte)'D' && !rowWalked)
        {
            BeginRow();
            if (WalkRow(bodyLength, bodyLength) >= 0)
            {
                throw new UnreachableException("A buffered DataRow needed more bytes.");
            }
        }

        _position += HeaderSize + bodyLength;
        if (type == (byte)'Z')
        {
            InStartup = false;
        }

        return new BackendMessage(type, _buffer, _messageStart + HeaderSize, bodyLength);
    }

    private int CheckHeader(byte type, int length)
    {
        string name = BackendMessage.TypeName(type);
        if (name.Length == 0)
        {
            throw new DatabaseProtocolException($"The server sent an unknown message type 0x{type:X2}.");
        }

        if (length < 4)
        {
            throw BackendMessage.Malformed(name, "its length is below 4");
        }

        int body = length - 4;
        if (type == (byte)'D')
        {
            if (body > _limits.MaxRowBytes)
            {
                throw BackendMessage.LimitExceeded(nameof(DatabaseLimits.MaxRowBytes), _limits.MaxRowBytes, body, name);
            }
        }
        else if (body > _limits.MaxMessageBytes)
        {
            throw BackendMessage.LimitExceeded(nameof(DatabaseLimits.MaxMessageBytes), _limits.MaxMessageBytes, body, name);
        }

        if (InStartup && body > MaxStartupMessageBytes)
        {
            throw BackendMessage.LimitExceeded(
                $"{nameof(MaxStartupMessageBytes)} (a fixed protocol bound before the first ReadyForQuery)",
                MaxStartupMessageBytes,
                body,
                name
            );
        }

        bool sizeFits = (char)type switch
        {
            '1' or '2' or '3' or 'n' or 's' or 'I' or 'c' => body == 0,
            'Z' => body == 1,
            _ => true,
        };
        return sizeFits ? body : throw BackendMessage.Malformed(name, "its length does not fit its type");
    }

    private void BeginRow()
    {
        _fieldCount = 0;
        _walkField = -1;
        _walkPosition = 0;
    }

    // Validates the current DataRow as far as available body bytes allow. Returns the body bytes it needs next, or
    // -1 once every field is validated. Resumable: the walk state survives a buffer refill.
    private int WalkRow(int available, int bodyLength)
    {
        ReadOnlySpan<byte> body = _buffer.AsSpan(_position + HeaderSize, available);
        if (_walkField < 0)
        {
            if (available < 2)
            {
                return Need(2, bodyLength);
            }

            int count = BinaryPrimitives.ReadInt16BigEndian(body);
            if (count < 0)
            {
                throw BackendMessage.Malformed("DataRow", "its field count is negative");
            }

            if (count > _limits.MaxColumns)
            {
                throw BackendMessage.LimitExceeded(
                    nameof(DatabaseLimits.MaxColumns),
                    _limits.MaxColumns,
                    count,
                    "DataRow",
                    "fields"
                );
            }

            if (2 + 4L * count > bodyLength)
            {
                throw BackendMessage.Malformed("DataRow", "its field count overruns its body");
            }

            if (_fieldOffsets.Length < count)
            {
                _fieldOffsets = new int[count];
                _fieldLengths = new int[count];
            }

            _walkCount = count;
            _walkField = 0;
            _walkPosition = 2;
        }

        while (_walkField < _walkCount)
        {
            if (available < _walkPosition + 4)
            {
                return Need(_walkPosition + 4, bodyLength);
            }

            int length = BinaryPrimitives.ReadInt32BigEndian(body[_walkPosition..]);
            if (length < -1)
            {
                throw BackendMessage.Malformed("DataRow", "a field length is below -1");
            }

            if (length > _limits.MaxFieldBytes)
            {
                throw BackendMessage.LimitExceeded(
                    nameof(DatabaseLimits.MaxFieldBytes),
                    _limits.MaxFieldBytes,
                    length,
                    "DataRow"
                );
            }

            int size = Math.Max(length, 0);
            if ((long)_walkPosition + 4 + size > bodyLength)
            {
                throw BackendMessage.Malformed("DataRow", "a field overruns its body");
            }

            if (available < _walkPosition + 4 + size)
            {
                return _walkPosition + 4 + size;
            }

            _fieldOffsets[_walkField] = _walkPosition + 4;
            _fieldLengths[_walkField] = length;
            _walkPosition += 4 + size;
            _walkField++;
        }

        if (_walkPosition != bodyLength)
        {
            throw BackendMessage.Malformed("DataRow", "bytes follow its last field");
        }

        _fieldCount = _walkCount;
        return -1;
    }

    // Makes at least `needed` bytes from the current position available, growing the buffer (doubling, clamped to
    // `total`, the size of the current message with its header) only when it cannot hold them.
    private async ValueTask EnsureAsync(int needed, int total, CancellationToken cancellationToken)
    {
        if (needed > total)
        {
            throw new UnreachableException("A read needed more bytes than its message holds.");
        }

        while (_filled - _position < needed)
        {
            if (_buffer.Length - _position < needed)
            {
                if (_buffer.Length < needed)
                {
                    Grow((int)Math.Min(Math.Max(2L * _buffer.Length, needed), total));
                }
                else
                {
                    Compact();
                }
            }

            int read;
            try
            {
                read = await _stream.ReadAsync(_buffer.AsMemory(_filled), cancellationToken).ConfigureAwait(false);
            }
            catch (IOException e)
            {
                throw new DatabaseConnectionException(
                    "The connection to the server broke while reading.",
                    isTransient: false,
                    outcomeUnknown: true,
                    e
                );
            }

            if (read == 0)
            {
                throw new DatabaseConnectionException(
                    "The server closed the connection.",
                    isTransient: false,
                    outcomeUnknown: true
                );
            }

            _filled += read;
        }
    }

    private void Grow(int size)
    {
        byte[] grown = DatabaseBuffers.Rent(size);
        _buffer.AsSpan(_position, _filled - _position).CopyTo(grown);
        DatabaseBuffers.Return(_buffer);
        _buffer = grown;
        _filled -= _position;
        _position = 0;
    }

    private void Compact()
    {
        _buffer.AsSpan(_position, _filled - _position).CopyTo(_buffer);
        _filled -= _position;
        _position = 0;
    }

    private void CountReady()
    {
        long largest = Math.Max(_limits.MaxMessageBytes, _limits.MaxRowBytes);
        while (!_aheadStopped)
        {
            long at = _position + _aheadOffset;
            if (_filled - at < HeaderSize)
            {
                return;
            }

            int length = BinaryPrimitives.ReadInt32BigEndian(_buffer.AsSpan((int)at + 1));
            if (length < 4 || length - 4L > largest)
            {
                _aheadStopped = true;
                return;
            }

            if (_buffer[(int)at] == (byte)'Z')
            {
                _readyAhead++;
            }

            _aheadOffset += 1L + length;
        }
    }

    // A row that needs bytes beyond its declared body is malformed; asking for them would wait on bytes that belong to
    // the next message.
    private static int Need(int bytes, int bodyLength) =>
        bytes <= bodyLength ? bytes : throw BackendMessage.Malformed("DataRow", "its fields overrun its body");

    private int CheckOrdinal(int ordinal) =>
        (uint)ordinal < (uint)_fieldCount ? ordinal : throw new ArgumentOutOfRangeException(nameof(ordinal));
}
