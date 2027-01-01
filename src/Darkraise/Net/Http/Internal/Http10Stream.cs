using System.Text;

namespace Darkraise.Net.Http.Internal;

/// <summary>
/// The stream of one connection, which says in the words of HTTP/1.1 that a server of HTTP/1.0 ends it after the answer.
/// </summary>
/// <remarks>
/// A connection of HTTP/1.0 ends with its answer unless the server says "keep-alive" (RFC 9112, section 9.3). The handler of .NET
/// does not know that and gives the connection to the next request, whose body is then lost when the end arrives. It only heeds a
/// "Connection: close", so an answer that leaves it out gets one.
/// </remarks>
internal sealed class Http10Stream(Stream inner) : Stream
{
    // As many bytes of headers as .NET accepts by default. A longer head is passed on as it came, and refused there.
    private const int MaxHeadBytes = 64 * 1024;

    private static ReadOnlySpan<byte> Version => "HTTP/1.0"u8;

    private bool _isChecked;
    private ReadOnlyMemory<byte> _held;

    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => inner.CanWrite;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (!_held.IsEmpty)
            return new ValueTask<int>(TakeHeld(buffer.Span));
        return _isChecked || buffer.IsEmpty
            ? inner.ReadAsync(buffer, cancellationToken)
            : ReadFirstAsync(buffer, cancellationToken);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

    public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

    public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(buffer);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
        inner.WriteAsync(buffer, cancellationToken);

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        inner.WriteAsync(buffer, offset, count, cancellationToken);

    public override void Flush() => inner.Flush();

    public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            inner.Dispose();
        base.Dispose(disposing);
    }

    private async ValueTask<int> ReadFirstAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        if (read == 0 || !MayBeHttp10(buffer.Span[..read]))
        {
            _isChecked = true;
            return read;
        }

        var start = new byte[Math.Max(read, 1024)];
        buffer.Span[..read].CopyTo(start);
        var length = read;
        var line = 0;
        bool isWhole;
        while (!(isWhole = FindHeadEnd(start.AsSpan(0, length), ref line)) && length < MaxHeadBytes)
        {
            if (length == start.Length)
                Array.Resize(ref start, length * 2);
            read = await inner.ReadAsync(start.AsMemory(length), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            length += read;
        }

        _isChecked = true;
        _held =
            isWhole && start.AsSpan().StartsWith(Version) && !SaysWhatFollows(start.AsSpan(0, line))
                ? (byte[])[.. start.AsSpan(0, line), .. "Connection: close\r\n"u8, .. start.AsSpan(line, length - line)]
                : start.AsMemory(0, length);
        return TakeHeld(buffer.Span);
    }

    private int TakeHeld(Span<byte> buffer)
    {
        var count = Math.Min(buffer.Length, _held.Length);
        _held.Span[..count].CopyTo(buffer);
        _held = _held[count..];
        return count;
    }

    private static bool MayBeHttp10(ReadOnlySpan<byte> start) =>
        start.Length < Version.Length ? Version.StartsWith(start) : start.StartsWith(Version);

    /// <summary>Goes on from the line that begins at <paramref name="line"/> to the empty one after the headers.</summary>
    private static bool FindHeadEnd(ReadOnlySpan<byte> bytes, ref int line)
    {
        while (bytes[line..].IndexOf((byte)'\n') is >= 0 and var length)
        {
            if (bytes.Slice(line, length) is [] or [(byte)'\r'])
                return true;
            line += length + 1;
        }
        return false;
    }

    private static bool SaysWhatFollows(ReadOnlySpan<byte> head) =>
        Encoding
            .Latin1.GetString(head)
            .Split('\n')
            .Any(line =>
                (
                    line.StartsWith("Connection:", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("Proxy-Connection:", StringComparison.OrdinalIgnoreCase)
                )
                && (
                    line.Contains("keep-alive", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("close", StringComparison.OrdinalIgnoreCase)
                )
            );
}
