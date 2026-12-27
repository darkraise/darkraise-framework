using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Darkraise.Net.Sse;

/// <summary>
/// Reads server-sent events from a byte stream following the WHATWG event-stream parsing rules: UTF-8, one optional
/// leading byte order mark, lines ended by CR, LF or CRLF, comment lines, multi-line data joined with a line feed, and
/// an unfinished event at the end of the stream discarded.
/// </summary>
public static class SseReader
{
    /// <summary>The default bound on the bytes of one line: 1 MiB.</summary>
    public const int DefaultMaxLineBytes = 1024 * 1024;

    /// <summary>How many times the line bound the accumulated data of one event may reach.</summary>
    private const int EventDataFactor = 8;

    private static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];

    /// <summary>Reads events until the stream ends, with lines bounded to <see cref="DefaultMaxLineBytes"/>.</summary>
    /// <param name="stream">The event stream. It is not disposed.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The events in stream order.</returns>
    public static IAsyncEnumerable<ServerSentEvent> ReadAsync(Stream stream, CancellationToken cancellationToken = default) =>
        ReadAsync(stream, DefaultMaxLineBytes, cancellationToken);

    /// <summary>Reads events until the stream ends.</summary>
    /// <param name="stream">The event stream. It is not disposed.</param>
    /// <param name="maxLineBytes">
    /// The bound on the bytes of one line. The data of one event is bounded to eight times this value. A stream that
    /// exceeds either bound fails with <see cref="InvalidDataException"/>.
    /// </param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The events in stream order.</returns>
    /// <exception cref="InvalidDataException">A line or an event's data is longer than the bound.</exception>
    public static IAsyncEnumerable<ServerSentEvent> ReadAsync(
        Stream stream,
        int maxLineBytes,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLineBytes);
        return ReadCoreAsync(stream, maxLineBytes, cancellationToken);
    }

    private static async IAsyncEnumerable<ServerSentEvent> ReadCoreAsync(
        Stream stream,
        int maxLineBytes,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var state = new EventState((long)maxLineBytes * EventDataFactor);
        var line = new ArrayBufferWriter<byte>(256);
        var buffer = ArrayPool<byte>.Shared.Rent(8192);
        var firstLine = true;
        var skipLineFeed = false;
        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    yield break; // An event without its closing blank line is discarded.

                var offset = 0;
                while (offset < read)
                {
                    if (skipLineFeed)
                    {
                        skipLineFeed = false;
                        if (buffer[offset] == (byte)'\n')
                        {
                            offset++;
                            continue;
                        }
                    }

                    var end = buffer.AsSpan(offset, read - offset).IndexOfAny((byte)'\r', (byte)'\n');
                    var count = end < 0 ? read - offset : end;
                    if (line.WrittenCount + count > maxLineBytes)
                        throw new InvalidDataException($"A server-sent event line is longer than {maxLineBytes} bytes.");
                    line.Write(buffer.AsSpan(offset, count));
                    if (end < 0)
                        break;

                    skipLineFeed = buffer[offset + end] == (byte)'\r';
                    offset += end + 1;

                    var bytes = line.WrittenSpan;
                    if (firstLine)
                    {
                        firstLine = false;
                        if (bytes.StartsWith(Utf8Bom))
                            bytes = bytes[Utf8Bom.Length..];
                    }
                    var dispatched = state.ProcessLine(bytes);
                    line.Clear();
                    if (dispatched is not null)
                        yield return dispatched;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private sealed class EventState(long maxDataChars)
    {
        private readonly StringBuilder _data = new();
        private string? _event;
        private string? _lastId;
        private int? _retry;
        private bool _hasData;

        public ServerSentEvent? ProcessLine(ReadOnlySpan<byte> line)
        {
            if (line.IsEmpty)
                return Dispatch();
            if (line[0] == (byte)':')
                return null;

            var colon = line.IndexOf((byte)':');
            var name = colon < 0 ? line : line[..colon];
            var valueBytes = colon < 0 ? default : line[(colon + 1)..];
            if (!valueBytes.IsEmpty && valueBytes[0] == (byte)' ')
                valueBytes = valueBytes[1..];

            if (name.SequenceEqual("data"u8))
            {
                if (_data.Length + valueBytes.Length + 1 > maxDataChars)
                    throw new InvalidDataException($"A server-sent event carries more than {maxDataChars} bytes of data.");
                _data.Append(Encoding.UTF8.GetString(valueBytes)).Append('\n');
                _hasData = true;
            }
            else if (name.SequenceEqual("event"u8))
            {
                _event = Encoding.UTF8.GetString(valueBytes);
            }
            else if (name.SequenceEqual("id"u8))
            {
                if (!valueBytes.Contains((byte)0))
                    _lastId = Encoding.UTF8.GetString(valueBytes);
            }
            else if (name.SequenceEqual("retry"u8))
            {
                if (
                    !valueBytes.IsEmpty
                    && !valueBytes.ContainsAnyExceptInRange((byte)'0', (byte)'9')
                    && int.TryParse(valueBytes, NumberStyles.None, CultureInfo.InvariantCulture, out var retry)
                )
                    _retry = retry;
            }
            return null;
        }

        private ServerSentEvent? Dispatch()
        {
            ServerSentEvent? result = null;
            if (_hasData)
            {
                _data.Length--; // The line feed after the last data line.
                result = new ServerSentEvent(
                    string.IsNullOrEmpty(_event) ? ServerSentEvent.DefaultEvent : _event,
                    _data.ToString(),
                    _lastId,
                    _retry
                );
                _retry = null; // Kept until then: a server may send the time in a block of its own.
            }
            _data.Clear();
            _event = null;
            _hasData = false;
            return result;
        }
    }
}
