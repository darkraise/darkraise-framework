namespace Darkraise.Web.Networking;

/// <summary>Gives a body on and, when it was read to its end and is not too large, a copy of it to the cache.</summary>
/// <param name="body">The body.</param>
/// <param name="maxBytes">The most bytes to copy.</param>
/// <param name="length">How many the server says there are; null when it does not.</param>
/// <param name="whole">Told the bytes, once.</param>
internal sealed class KeptBody(Stream body, int maxBytes, long? length, Action<byte[]> whole) : Stream
{
    // Null once the copy was given on or given up.
    private byte[]? _copy = [];
    private int _count;

    /// <inheritdoc/>
    public override bool CanRead => true;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => false;

    /// <inheritdoc/>
    public override long Length => throw new NotSupportedException();

    /// <inheritdoc/>
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    /// <inheritdoc/>
    public override int Read(Span<byte> buffer)
    {
        int read = body.Read(buffer);
        Copy(buffer[..read], buffer.IsEmpty);
        return read;
    }

    /// <inheritdoc/>
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    /// <inheritdoc/>
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        int read = await body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        Copy(buffer.Span[..read], buffer.IsEmpty);
        return read;
    }

    /// <inheritdoc/>
    public override void Flush() { }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _copy = null;
            body.Dispose();
        }
        base.Dispose(disposing);
    }

    private void Copy(ReadOnlySpan<byte> bytes, bool isWaiting)
    {
        if (_copy is not { } copy || bytes.IsEmpty && isWaiting)
            return;
        if (bytes.IsEmpty)
        {
            _copy = null;
            Array.Resize(ref copy, _count);
            whole(copy);
            return;
        }
        if (_count + bytes.Length > maxBytes)
        {
            _copy = null;
            return;
        }
        if (_count + bytes.Length > copy.Length)
            Array.Resize(ref _copy, NetworkResponse.Grown(copy.Length, _count + bytes.Length, length, maxBytes));
        bytes.CopyTo(_copy.AsSpan(_count));
        _count += bytes.Length;
    }
}
