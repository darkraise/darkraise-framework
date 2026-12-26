using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Connections;

// What an HTTP proxy answers to CONNECT: interim answers, which are skipped, then the one that counts (RFC 9110 section
// 9.3.6, RFC 9112 section 4). It ends at the empty line behind its fields, for the answer that opens a tunnel has no body
// whatever its fields say. A line may end in a bare LF (RFC 9112 section 2.2). It wants one byte at a time, because every
// byte may be the last before the tunnel.
[Experimental("DRREMOTE001")]
internal sealed class HttpConnectRouteAnswer(RemoteEndpoint proxy, RemoteEndpoint target, RemoteLimits limits)
    : ProxyAnswer(proxy, target, limits, 1)
{
    // "HTTP/1.1 200": the part of a status line that is always there.
    private const int StatusLineHead = 12;

    // The proxy wants a login, or another one (RFC 9110 section 15.5.8).
    private const int ProxyAuthenticationRequired = 407;

    // 0 while the status line is still being read.
    private int _status;

    // Of the field line that is being read: how many bytes it has, and whether the first of them is a CR.
    private int _fieldLength;
    private bool _startsWithReturn;

    protected override int Read(ReadOnlySpan<byte> part)
    {
        byte next = part[0];
        if (_status == 0)
        {
            ReadStatusLine(next);
            return 1;
        }

        if (next != (byte)'\n')
        {
            _startsWithReturn = _fieldLength == 0 && next == (byte)'\r';
            _fieldLength++;
            return 1;
        }

        bool isEmpty = _fieldLength == 0 || (_fieldLength == 1 && _startsWithReturn);
        _fieldLength = 0;
        if (!isEmpty)
        {
            return 1;
        }

        if (_status >= 200)
        {
            return 0;
        }

        // An interim answer is over, and another one follows it.
        _status = 0;
        Kept.Reset();
        return 1;
    }

    // Judges each byte as it comes, for a peer that does not speak HTTP may never end the line.
    private void ReadStatusLine(byte next)
    {
        if (next != (byte)'\n')
        {
            Kept.WriteByte(next);
            if (!Fits(Kept.Length - 1, next))
            {
                throw NotHttp();
            }

            return;
        }

        ReadOnlySpan<byte> line = Kept.Span;
        if (line.Length < StatusLineHead)
        {
            throw NotHttp();
        }

        int status = ((line[9] - '0') * 100) + ((line[10] - '0') * 10) + (line[11] - '0');
        if (status is < 100 or > 299)
        {
            string words = RemoteText.EscapeShort(line.TrimEnd((byte)'\r'));
            if (status == ProxyAuthenticationRequired)
            {
                throw NotLoggedIn(words);
            }

            throw Refused(words, isTransient: status is >= 500 and <= 599);
        }

        _status = status;
    }

    // Whether the byte can stand at this place of `HTTP/1.x nnn reason`. The space behind the number may be missing with
    // the reason, as servers in use leave it out.
    private static bool Fits(int index, byte value) =>
        index switch
        {
            < 7 => value == "HTTP/1."u8[index],
            7 or 9 or 10 or 11 => value is >= (byte)'0' and <= (byte)'9',
            8 => value == (byte)' ',
            StatusLineHead => value is (byte)' ' or (byte)'\r',
            _ => true,
        };

    private RemoteProtocolException NotHttp() =>
        Malformed($"does not speak HTTP/1.1: its answer starts with \"{RemoteText.EscapeShort(Kept.Span)}\"");
}
