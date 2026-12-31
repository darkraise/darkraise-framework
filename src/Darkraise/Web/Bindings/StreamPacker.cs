using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Threading.Tasks.Sources;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

/// <summary>Packs bytes that come in pieces.</summary>
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "A script may leave a stream at any time; what the system holds for it is let go with the object."
)]
internal sealed class StreamPacker
{
    // About what the system's coder holds.
    internal const int OwnBytes = 256 * 1024;

    private readonly MemoryStream _packed = new();
    private readonly Stream _packer;
    private readonly string _format;
    private bool _hasBytes;

    public StreamPacker(string format)
    {
        Heap.Allocate(OwnBytes);
        _format = format;
        _packer = format switch
        {
            "gzip" => new GZipStream(_packed, CompressionLevel.Optimal, leaveOpen: true),
            "deflate" => new ZLibStream(_packed, CompressionLevel.Optimal, leaveOpen: true),
            _ => new DeflateStream(_packed, CompressionLevel.Optimal, leaveOpen: true),
        };
    }

    /// <summary>Takes some bytes and gives what is packed so far, which may be nothing.</summary>
    public byte[] Pack(ReadOnlySpan<byte> bytes)
    {
        _hasBytes |= bytes.Length > 0;
        _packer.Write(bytes);
        return Taken();
    }

    public byte[] End()
    {
        _packer.Dispose();
        return _hasBytes
            ? Taken()
            // The system's coder writes nothing at all for no bytes.
            : _format switch
            {
                "gzip" => Convert.FromHexString("1F8B080000000000000303000000000000000000"),
                "deflate" => Convert.FromHexString("789C030000000001"),
                _ => Convert.FromHexString("0300"),
            };
    }

    private byte[] Taken()
    {
        byte[] packed = _packed.ToArray();
        _packed.SetLength(0);
        return packed;
    }
}

/// <summary>
/// Unpacks bytes that come in pieces. The system's coder reads from a stream, which has a task wait here for bytes that are
/// not there yet; it goes on inside <see cref="Feed"/>, on the same thread.
/// </summary>
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "A script may leave a stream at any time; what the system holds for it is let go with the object."
)]
internal sealed class StreamUnpacker
{
    internal const int OwnBytes = 128 * 1024;

    private readonly Fed _fed = new();
    private readonly Stream _unpacker;
    private readonly byte[] _part = new byte[64 * 1024];
    private Task<int>? _reading;
    private bool _isDone;
    private readonly bool _mayGoOn;

    public StreamUnpacker(string format)
    {
        Heap.Allocate(OwnBytes);
        // One gzip stream may follow another.
        _mayGoOn = format == "gzip";
        _unpacker = format switch
        {
            "gzip" => new GZipStream(_fed, CompressionMode.Decompress),
            "deflate" => new ZLibStream(_fed, CompressionMode.Decompress),
            _ => new DeflateStream(_fed, CompressionMode.Decompress),
        };
    }

    /// <summary>Takes some bytes, which <see cref="Next"/> gives unpacked.</summary>
    /// <exception cref="InvalidDataException">There are bytes behind the end.</exception>
    public void Feed(ReadOnlySpan<byte> bytes)
    {
        if (_isDone && bytes.Length > 0)
            throw new InvalidDataException("There are bytes behind the end.");
        _fed.Give(bytes.ToArray());
    }

    /// <summary>No more bytes come.</summary>
    /// <exception cref="InvalidDataException">They end too early, which the system's coder says of none.</exception>
    public void End()
    {
        // Bytes that begin no other stream are ignored behind an end, and belong to no stream that has none yet.
        if (!_isDone && _mayGoOn)
            Feed(new byte[64]);
        if (Next() is not null || !_isDone)
            throw new InvalidDataException("The bytes end too early.");
    }

    /// <summary>Gets the next part; null when more bytes have to come first, and at the end.</summary>
    /// <exception cref="InvalidDataException">The bytes are none of the format, or end too early.</exception>
    public byte[]? Next()
    {
        if (_isDone)
            return null;
        _reading ??= _unpacker.ReadAsync(_part).AsTask();
        if (!_reading.IsCompleted)
            return null;
        int length = _reading.GetAwaiter().GetResult();
        _reading = null;
        if (length > 0)
            return _part.AsSpan(0, length).ToArray();
        _isDone = true;
        _unpacker.Dispose();
        return null;
    }

    // Bytes that a script gives, read by a coder that does not know that they are not all there.
    private sealed class Fed : Stream, IValueTaskSource<int>
    {
        private ManualResetValueTaskSourceCore<int> _wait;
        private ReadOnlyMemory<byte> _bytes;
        private Memory<byte> _into;
        private bool _isWaiting;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public void Give(byte[] bytes)
        {
            _bytes = bytes;
            if (!_isWaiting || bytes.Length == 0)
                return;
            _isWaiting = false;
            _wait.SetResult(Take(_into.Span));
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_bytes.Length > 0 || buffer.IsEmpty)
                return ValueTask.FromResult(Take(buffer.Span));
            (_into, _isWaiting) = (buffer, true);
            _wait.Reset();
            return new ValueTask<int>(this, _wait.Version);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        int IValueTaskSource<int>.GetResult(short token) => _wait.GetResult(token);

        ValueTaskSourceStatus IValueTaskSource<int>.GetStatus(short token) => _wait.GetStatus(token);

        void IValueTaskSource<int>.OnCompleted(
            Action<object?> continuation,
            object? state,
            short token,
            ValueTaskSourceOnCompletedFlags flags
        ) => _wait.OnCompleted(continuation, state, token, flags);

        private int Take(Span<byte> into)
        {
            int length = Math.Min(into.Length, _bytes.Length);
            _bytes.Span[..length].CopyTo(into);
            _bytes = _bytes[length..];
            return length;
        }
    }
}
