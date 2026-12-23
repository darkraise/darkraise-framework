using System.Diagnostics.CodeAnalysis;
using System.Text;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.KnownHosts;

// Writes what a known_hosts file becomes when a host is taken out of lines of its own. No other host's answer changes: a line
// about this host alone goes, a list loses the name, and a line that covers the host by a wildcard gets the name as an
// exception. Every other line is written as it was, byte for byte.
[Experimental("DRREMOTE001")]
internal sealed class KnownHostsFileEditor(KnownHostsFile file, RemoteEndpoint endpoint, CancellationToken cancellationToken)
{
    // Takes the host out of every line of its own. Returns how many those were.
    public int Remove(ReadOnlySpan<byte> content, WireBuffer output) => Write(content, static _ => true, [], output);

    // Takes the host out of its own lines with another key of the same type, and lists the key unless a line does already.
    // The name goes under `salt`, or stays in the clear when that is empty. Returns how many lines the host was taken out of.
    public int Add(ReadOnlySpan<byte> content, SshPublicKey key, ReadOnlySpan<byte> salt, WireBuffer output)
    {
        var finding = new KnownHostsFileFinding(endpoint, key);
        finding.Read(content, file, cancellationToken);
        KnownHostsFileName name = KnownHostsFileName.Of(endpoint);
        string entry = finding.IsKnown ? "" : $"{(salt.IsEmpty ? name.Text : name.Hashed(salt))} {key}\n";
        return Write(
            content,
            other => other.KeyType == key.KeyType && !other.Equals(key),
            Encoding.Latin1.GetBytes(entry),
            output
        );
    }

    // `leaves` picks the lines by their key. The new entry takes the place of the first line that was about this host alone,
    // under the comment that may stand above it, and goes to the end of the file when there is none.
    private int Write(ReadOnlySpan<byte> content, Func<SshPublicKey, bool> leaves, ReadOnlySpan<byte> entry, WireBuffer output)
    {
        KnownHostsFileName name = KnownHostsFileName.Of(endpoint);
        int left = 0;
        var lines = new KnownHostsFileLines(content, file, cancellationToken);
        while (lines.MoveNext())
        {
            if (
                !KnownHostsFileLine.TryRead(lines.Text, out KnownHostsFileLine line)
                || !line.TryReadOwn(name, out SshPublicKey? key)
                || !leaves(key)
            )
            {
                output.WriteBytes(lines.Text);
                output.WriteBytes(lines.End);
                continue;
            }

            left++;
            if (line.HostsWithout(name) is { } hosts)
            {
                output.WriteBytes(line.Before);
                output.WriteBytes(Encoding.Latin1.GetBytes(hosts));
                output.WriteBytes(line.After);
                output.WriteBytes(lines.End);
            }
            else
            {
                output.WriteBytes(entry);
                entry = [];
            }
        }

        if (!entry.IsEmpty)
        {
            if (output.Length > 0 && output.Span[^1] != (byte)'\n')
            {
                output.WriteByte((byte)'\n');
            }

            output.WriteBytes(entry);
        }

        CheckLimits(output.Span);
        return left;
    }

    // What is written has to be readable: a file that passed a limit would fail every connect from then on.
    private void CheckLimits(ReadOnlySpan<byte> written)
    {
        file.CheckLength(written.Length);
        var lines = new KnownHostsFileLines(written, file, cancellationToken);
        while (lines.MoveNext()) { }
    }
}
