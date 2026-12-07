using System.Text;

namespace Darkraise.Mailing;

/// <summary>
/// Reads SMTP reply lines from a stream it does not own, holding at most 8,192 unread bytes.
/// </summary>
internal sealed class SmtpReplyReader(Stream stream)
{
    internal const int MaxLineBytes = 4096;

    private const string LineTooLong = "SMTP reply line exceeded 4096 bytes.";

    private readonly byte[] _buffer = new byte[2 * MaxLineBytes];
    private int _start;
    private int _end;

    /// <summary>
    /// Gets whether the reader holds bytes beyond the last line it returned.
    /// </summary>
    internal bool HasBufferedData => _end > _start;

    /// <summary>
    /// Returns the next line without its line end, decoded as UTF-8. A line ends at LF, and one CR directly
    /// before that LF belongs to the line end. Throws <see cref="InvalidOperationException"/> when the stream
    /// ends before the line does or the line is longer than <see cref="MaxLineBytes"/>.
    /// </summary>
    internal async ValueTask<string> ReadLineAsync(CancellationToken cancellationToken)
    {
        var scanned = _start;
        while (true)
        {
            var lineFeed = Array.IndexOf(_buffer, (byte)'\n', scanned, _end - scanned);
            if (lineFeed >= 0)
            {
                var length = lineFeed - _start;
                if (length > 0 && _buffer[lineFeed - 1] == (byte)'\r')
                    length--;
                if (length > MaxLineBytes)
                    throw new InvalidOperationException(LineTooLong);

                var line = Encoding.UTF8.GetString(_buffer, _start, length);
                _start = lineFeed + 1;
                return line;
            }

            // One byte past the limit may still be the CR of the line end.
            var pending = _end - _start;
            if (pending > MaxLineBytes + 1 || (pending == MaxLineBytes + 1 && _buffer[_end - 1] != (byte)'\r'))
                throw new InvalidOperationException(LineTooLong);

            if (_start > 0)
            {
                Buffer.BlockCopy(_buffer, _start, _buffer, 0, _end - _start);
                _end -= _start;
                _start = 0;
            }

            scanned = _end;
            var read = await stream.ReadAsync(_buffer.AsMemory(_end), cancellationToken);
            if (read == 0)
                throw new InvalidOperationException("Connection closed unexpectedly.");

            _end += read;
        }
    }
}
