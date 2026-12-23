using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.KnownHosts;

// What known_hosts files, one or several, say about a host and about the key it has shown. Each file is read to its last line:
// a line that revokes the key outweighs all those that trust it, wherever it stands.
[Experimental("DRREMOTE001")]
internal sealed class KnownHostsFileFinding(RemoteEndpoint endpoint, SshPublicKey? offered)
{
    private readonly KnownHostsFileName _name = KnownHostsFileName.Of(endpoint);
    private readonly KnownHostsFileName _nameWithoutPort = KnownHostsFileName.WithoutPort(endpoint);
    private readonly HashSet<SshPublicKey> _known = [];
    private readonly List<SshPublicKey> _keys = [];

    // The keys of the host's own lines, each once, in the order of the files and their lines.
    public IReadOnlyList<SshPublicKey> Keys => _keys;

    // Whether one of the host's own lines holds the offered key, be it revoked or not.
    public bool IsKnown => offered is not null && _known.Contains(offered);

    // File and line of the first line that revokes the offered key, null when none does.
    public string? RevokedAt { get; private set; }

    // The types of the keys do not matter: the host was asked for a key of a known type first, so one that shows a key of
    // another type is not the host that was known.
    public HostKeyStatus Status =>
        RevokedAt is not null ? HostKeyStatus.Revoked
        : IsKnown ? HostKeyStatus.Trusted
        : _keys.Count > 0 ? HostKeyStatus.Changed
        : HostKeyStatus.Unknown;

    public void Read(ReadOnlySpan<byte> content, KnownHostsFile file, CancellationToken cancellationToken)
    {
        var lines = new KnownHostsFileLines(content, file, cancellationToken);
        while (lines.MoveNext())
        {
            if (!KnownHostsFileLine.TryRead(lines.Text, out KnownHostsFileLine line))
            {
                continue;
            }

            if (line.IsRevoked)
            {
                if (RevokedAt is null && Revokes(line))
                {
                    RevokedAt = string.Create(CultureInfo.InvariantCulture, $"{file.Path}:{lines.Number}");
                }
            }
            else if (line.TryReadOwn(_name, out SshPublicKey? key) && _known.Add(key))
            {
                _keys.Add(key);
            }
        }
    }

    // A revocation that names no port holds on every port: the private half is lost, whichever server of the host uses it.
    private bool Revokes(KnownHostsFileLine line) =>
        offered is not null
        && (line.Covers(_name) || line.Covers(_nameWithoutPort))
        && line.TryReadKey(out SshPublicKey? key)
        && key.Equals(offered);
}
