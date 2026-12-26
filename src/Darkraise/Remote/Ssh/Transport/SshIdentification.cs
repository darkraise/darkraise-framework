using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Transport;

// Reads the identification line of a peer, `SSH-protoversion-softwareversion comments` (RFC 4253 section 4.2), out of the
// bytes that were received. A server may send lines of text before it: a refusal, usually. Lines end in LF, and a CR in front
// of it is dropped. Each limit holds as soon as it is passed, whether or not the line has ended.
[Experimental("DRREMOTE001")]
internal sealed class SshIdentification(RemoteLimits limits, int maxLinesBefore, RemoteEndpoint? endpoint = null)
{
    private int _linesBefore;

    // This side's line, without its line end. RFC 4253 section 4.2 forbids a space and a hyphen in the software version, so
    // it is the assembly's version in digits and dots, without the label of a prerelease.
    public static string Client { get; } =
        "SSH-2.0-Darkraise_" + (typeof(SshIdentification).Assembly.GetName().Version?.ToString(3) ?? "0");

    // The identification, without its line end. The exchange hash takes these very bytes, so they are never decoded and encoded
    // again. It is set once TryRead returned true.
    public ReadOnlyMemory<byte> Line { get; private set; }

    // The last line before the identification, escaped, or null without one. When a server closes before it has said what it
    // is, this is where it says why.
    public string? LastLine { get; private set; }

    private static ReadOnlySpan<byte> Prefix => "SSH-"u8;

    // Takes whole lines from the start of the bytes and says how many bytes they are; the next call starts behind them. True
    // once the identification was among them: what stands behind it is the first packet, and is not touched.
    public bool TryRead(ReadOnlySpan<byte> received, out int consumed)
    {
        consumed = 0;
        while (true)
        {
            ReadOnlySpan<byte> line = received[consumed..];
            int lineFeed = line.IndexOf((byte)'\n');
            bool isWhole = lineFeed >= 0;
            if (isWhole)
            {
                line = line[..(lineFeed + 1)];
            }

            ReadOnlySpan<byte> text = WithoutLineEnd(line);
            bool isIdentification = text.StartsWith(Prefix);
            if (isIdentification)
            {
                Require(line.Length, limits.MaxIdentificationLength, nameof(RemoteLimits.MaxIdentificationLength));
            }
            else if (isWhole || !Prefix.StartsWith(text))
            {
                Require(_linesBefore + 1, maxLinesBefore, nameof(RemoteLimits.MaxLinesBeforeIdentification));
                Require(
                    text.Length,
                    limits.MaxLineLengthBeforeIdentification,
                    nameof(RemoteLimits.MaxLineLengthBeforeIdentification)
                );
            }

            if (!isWhole)
            {
                return false;
            }

            consumed += line.Length;
            if (isIdentification)
            {
                RequireVersion2(text);
                Line = text.ToArray();
                return true;
            }

            LastLine = RemoteText.EscapeShort(text);
            _linesBefore++;
        }
    }

    private static ReadOnlySpan<byte> WithoutLineEnd(ReadOnlySpan<byte> line)
    {
        if (line.EndsWith((byte)'\n'))
        {
            line = line[..^1];
        }

        return line.EndsWith((byte)'\r') ? line[..^1] : line;
    }

    private void Require(int value, int limit, string name)
    {
        if (value > limit)
        {
            throw RemoteProtocolException.Exceeds(name, limit, endpoint);
        }
    }

    // 1.99 is what a server says that has version 2.0 and an older one (RFC 4253 section 5.1).
    private void RequireVersion2(ReadOnlySpan<byte> text)
    {
        if (!text.StartsWith("SSH-2.0-"u8) && !text.StartsWith("SSH-1.99-"u8))
        {
            throw new RemoteProtocolException(
                $"The peer does not have version 2.0 of SSH: it identifies itself as \"{RemoteText.EscapeShort(text)}\".",
                endpoint
            );
        }
    }
}
