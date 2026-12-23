using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.KnownHosts;

// Walks the lines of a known_hosts file. It looks at the token once a line, and throws at a line that is longer than the
// limit, whatever that line holds.
[Experimental("DRREMOTE001")]
internal ref struct KnownHostsFileLines(ReadOnlySpan<byte> content, KnownHostsFile file, CancellationToken cancellationToken)
{
    private ReadOnlySpan<byte> _rest = content;

    // Counted from 1, as an editor does.
    public int Number { get; private set; }

    // The line without its end.
    public ReadOnlySpan<byte> Text { get; private set; }

    // The `\n` and the `\r` before it, if there is one. The last line of a file may lack the first or both.
    public ReadOnlySpan<byte> End { get; private set; }

    public bool MoveNext()
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_rest.IsEmpty)
        {
            return false;
        }

        int lineFeed = _rest.IndexOf((byte)'\n');
        ReadOnlySpan<byte> line = lineFeed < 0 ? _rest : _rest[..(lineFeed + 1)];
        _rest = _rest[line.Length..];
        int length = lineFeed < 0 ? line.Length : lineFeed;
        if (length > 0 && line[length - 1] == (byte)'\r')
        {
            length--;
        }

        Number++;
        file.CheckLineLength(length, Number);
        Text = line[..length];
        End = line[length..];
        return true;
    }
}
