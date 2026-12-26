using System.Buffers;
using System.Buffers.Text;

namespace Darkraise.Net.JsonRpc;

/// <summary>Splits an input stream into JSON-RPC message payloads according to a <see cref="JsonRpcFraming"/>.</summary>
internal sealed class JsonRpcMessageReader(Stream input, JsonRpcFraming framing, int maxMessageBytes)
{
    private const int MaxHeaderLineBytes = 8192;
    private const int InitialMessageBytes = 1024;

    /// <summary>The largest message buffer that is used again. A longer message costs its memory once, not for good.</summary>
    internal const int MaxKeptMessageBytes = 1024 * 1024;

    private readonly byte[] _buffer = new byte[16384];
    private ArrayBufferWriter<byte> _message = new(InitialMessageBytes);
    private int _start;
    private int _end;
    private int _trim;
    private bool _begun;

    internal enum Status
    {
        /// <summary><see cref="Payload"/> holds one message.</summary>
        Message,

        /// <summary>A message longer than the bound was skipped.</summary>
        TooLarge,

        /// <summary>The input ended.</summary>
        End,
    }

    private static ReadOnlySpan<byte> ByteOrderMark => [0xEF, 0xBB, 0xBF];

    /// <summary>The bytes of the last message read. Valid until the next read.</summary>
    public ReadOnlyMemory<byte> Payload => _message.WrittenMemory[..(_message.WrittenCount - _trim)];

    /// <summary>The size of the message buffer, for tests.</summary>
    internal int MessageCapacity => _message.Capacity;

    public ValueTask<Status> ReadAsync(CancellationToken cancellationToken) =>
        framing == JsonRpcFraming.ContentLength ? ReadFramedAsync(cancellationToken) : ReadLineMessageAsync(cancellationToken);

    private async ValueTask<Status> ReadLineMessageAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var status = await ReadLineAsync(maxMessageBytes, cancellationToken).ConfigureAwait(false);
            if (status != Status.Message || Payload.Span.ContainsAnyExcept((byte)' ', (byte)'\t'))
                return status;
        }
    }

    private async ValueTask<Status> ReadFramedAsync(CancellationToken cancellationToken)
    {
        long length = -1;
        while (true)
        {
            var status = await ReadLineAsync(MaxHeaderLineBytes, cancellationToken).ConfigureAwait(false);
            if (status == Status.End)
                return Status.End;
            if (status == Status.TooLarge)
                throw new InvalidDataException("A JSON-RPC header line is too long.");
            if (Payload.IsEmpty)
                break;
            ParseHeader(Payload.Span, ref length);
        }
        if (length < 0)
            throw new InvalidDataException("A JSON-RPC message has no Content-Length header.");

        var tooLarge = length > maxMessageBytes;
        _message.Clear();
        _trim = 0;
        var remaining = length;
        while (remaining > 0)
        {
            if (_start == _end && !await FillAsync(cancellationToken).ConfigureAwait(false))
                return Status.End;
            var take = (int)Math.Min(remaining, _end - _start);
            if (!tooLarge)
                _message.Write(_buffer.AsSpan(_start, take));
            _start += take;
            remaining -= take;
        }
        return tooLarge ? Status.TooLarge : Status.Message;
    }

    private static void ParseHeader(ReadOnlySpan<byte> line, ref long length)
    {
        var colon = line.IndexOf((byte)':');
        if (colon < 0)
            throw new InvalidDataException("A JSON-RPC header line has no colon.");
        if (!System.Text.Ascii.EqualsIgnoreCase(line[..colon].Trim((byte)' '), "Content-Length"u8))
            return;
        var value = line[(colon + 1)..].Trim((byte)' ');
        if (!Utf8Parser.TryParse(value, out long parsed, out var consumed) || consumed != value.Length || parsed < 0)
            throw new InvalidDataException("A JSON-RPC Content-Length header is not a number.");
        length = parsed;
    }

    /// <summary>Reads up to a line feed into the message buffer, without the line end. The last line needs no line feed.</summary>
    private async ValueTask<Status> ReadLineAsync(int maxBytes, CancellationToken cancellationToken)
    {
        // A large buffer goes before the wait for the next message, which may last for hours.
        if (_message.Capacity > MaxKeptMessageBytes)
            _message = new ArrayBufferWriter<byte>(InitialMessageBytes);
        else
            _message.Clear();
        _trim = 0;
        if (!_begun)
        {
            await SkipByteOrderMarkAsync(cancellationToken).ConfigureAwait(false);
            _begun = true;
        }
        var tooLarge = false;
        var any = false;
        while (true)
        {
            if (_start == _end && !await FillAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!any)
                    return Status.End;
                break;
            }
            any = true;
            var newline = _buffer.AsSpan(_start, _end - _start).IndexOf((byte)'\n');
            var count = newline < 0 ? _end - _start : newline;
            if (!tooLarge && _message.WrittenCount + count > maxBytes)
            {
                tooLarge = true;
                _message.Clear();
            }
            if (!tooLarge)
                _message.Write(_buffer.AsSpan(_start, count));
            _start += count;
            if (newline >= 0)
            {
                _start++;
                break;
            }
        }
        if (tooLarge)
            return Status.TooLarge;
        if (_message.WrittenCount > 0 && _message.WrittenSpan[^1] == (byte)'\r')
            _trim = 1;
        return Status.Message;
    }

    /// <summary>
    /// Skips the byte order mark that some writers put before their first message. It may come in pieces, and bytes that
    /// turn out to be none stay in the buffer.
    /// </summary>
    private async ValueTask SkipByteOrderMarkAsync(CancellationToken cancellationToken)
    {
        while (_end < ByteOrderMark.Length && ByteOrderMark.StartsWith(_buffer.AsSpan(0, _end)))
        {
            var read = await ReadInputAsync(_buffer.AsMemory(_end), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                return;
            _end += read;
        }
        if (_buffer.AsSpan(0, _end).StartsWith(ByteOrderMark))
            _start = ByteOrderMark.Length;
    }

    private async ValueTask<bool> FillAsync(CancellationToken cancellationToken)
    {
        var read = await ReadInputAsync(_buffer, cancellationToken).ConfigureAwait(false);
        _start = 0;
        _end = read;
        return read > 0;
    }

    // WaitAsync: a console or pipe read does not observe the token by itself.
    private Task<int> ReadInputAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
        input.ReadAsync(buffer, cancellationToken).AsTask().WaitAsync(cancellationToken);
}
