using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.KnownHosts;

// What known_hosts files, one or several, say about a host and about the key it has shown. Each file is read to its last line:
// a line that revokes a key outweighs all those that trust it, wherever it stands.
[Experimental("DRREMOTE001")]
internal sealed class KnownHostsFileFinding(RemoteEndpoint endpoint, SshPublicKey? offered)
{
    private readonly KnownHostsFileName _name = KnownHostsFileName.Of(endpoint);
    private readonly KnownHostsFileName _nameWithoutPort = KnownHostsFileName.WithoutPort(endpoint);
    private readonly List<SshPublicKey> _keys = [];

    // The same keys, each with the places of all lines that hold it: whoever takes a key out has to find every one.
    private readonly Dictionary<SshPublicKey, List<(string Path, int Line)>> _known = [];

    // The keys of the lines with a marker, each with the place of the first line that holds it.
    private readonly Dictionary<SshPublicKey, (string Path, int Line)> _revoked = [];
    private readonly Dictionary<SshPublicKey, (string Path, int Line)> _authorities = [];
    private readonly List<string> _unreadRevocations = [];

    // The keys of the host's own lines, each once, in the order of the files and their lines.
    public IReadOnlyList<SshPublicKey> Keys => _keys;

    // The authorities whose certificates count for the host, each once. One that is revoked anywhere is none.
    public IReadOnlyList<SshPublicKey> Authorities => [.. _authorities.Keys.Where(key => !_revoked.ContainsKey(key))];

    // File and line of the first line that names an authority for the host, null when none does. The authority need not count: a
    // line whose authority is revoked, or signs in a way that cannot be checked, still says that the host ought to show a
    // certificate, so a host with such a line is never simply new.
    public string? CoveredAt { get; private set; }

    // File and line of each line that should revoke a key for the host and revokes none, because the key or the certificate that
    // it holds cannot be read. Nobody can say which key was meant, so whoever wrote the line has to hear of it.
    public IReadOnlyList<string> UnreadRevocations => _unreadRevocations;

    // Whether one of the host's own lines holds the offered key, be it revoked or not.
    public bool IsKnown => offered is not null && _known.ContainsKey(offered);

    // File and line of the first line that revokes the offered key, null when none does.
    public string? RevokedAt => offered is null ? null : WhereRevoked(offered);

    // What is known of the offered key itself, whatever the authorities are. The types of the keys do not matter: the host was
    // asked for a key of a known type first, so one that shows a key of another type is not the host that was known.
    public HostKeyStatus Status =>
        RevokedAt is not null ? HostKeyStatus.Revoked
        : IsKnown ? HostKeyStatus.Trusted
        : _keys.Count > 0 ? HostKeyStatus.Changed
        : HostKeyStatus.Unknown;

    // File and line of each of the host's own lines that holds the key.
    public IEnumerable<string> WhereKnown(SshPublicKey key) =>
        _known.TryGetValue(key, out List<(string Path, int Line)>? places)
            ? places.Select(static place => TextOf(place.Path, place.Line))
            : [];

    // File and line of the first line that revokes a key for the host, null when none does.
    public string? WhereRevoked(SshPublicKey key) => PlaceOf(_revoked, key);

    // File and line of the first line that names a key as an authority of the host, null when none does.
    public string? WhereAuthority(SshPublicKey key) => PlaceOf(_authorities, key);

    public void Read(ReadOnlySpan<byte> content, KnownHostsFile file, CancellationToken cancellationToken)
    {
        var lines = new KnownHostsFileLines(content, file, cancellationToken);
        while (lines.MoveNext())
        {
            if (!KnownHostsFileLine.TryRead(lines.Text, out KnownHostsFileLine line))
            {
                continue;
            }

            if (line.IsRevoked || line.IsAuthority)
            {
                ReadMarked(line, file, lines.Number);
            }
            else if (line.TryReadOwn(_name, out SshPublicKey? key))
            {
                if (!_known.TryGetValue(key, out List<(string Path, int Line)>? places))
                {
                    _known.Add(key, places = []);
                    _keys.Add(key);
                }

                places.Add((file.Path, lines.Number));
            }
        }
    }

    // A marked line that names no port holds on every port. The private half of a revoked key is lost, whichever server of the
    // host uses it, and an authority signs for the host and not for one of its servers.
    private void ReadMarked(KnownHostsFileLine line, KnownHostsFile file, int number)
    {
        if (!(line.Covers(_name) || line.Covers(_nameWithoutPort)))
        {
            return;
        }

        // Null when it cannot be read.
        _ = line.TryReadKey(out SshPublicKey? key);
        if (line.IsRevoked)
        {
            if (key is not null && PlainKeyOf(key) is { } revoked)
            {
                _revoked.TryAdd(revoked, (file.Path, number));
            }
            else
            {
                _unreadRevocations.Add(TextOf(file.Path, number));
            }
        }
        else if (key is not null)
        {
            CoveredAt ??= TextOf(file.Path, number);

            // A certificate signs nothing, and what a key of an unknown type has signed cannot be checked.
            if (key.IsSupported)
            {
                _authorities.TryAdd(key, (file.Path, number));
            }
        }
    }

    // A certificate in a line that revokes stands for the key in it, whoever signed it. Null when it cannot be read. No limit on
    // its lists may keep it from revoking, and none is needed: they fit in a line, which has a limit of its own.
    private static SshPublicKey? PlainKeyOf(SshPublicKey key)
    {
        if (!SshCertificate.KeyTypes.Contains(key.KeyType))
        {
            return key;
        }

        var limits = new RemoteLimits { MaxCertificateEntries = key.Blob.Length };
        try
        {
            return SshCertificate.ReadUnverified(key.Blob.Span, limits).Key;
        }
        catch (SshKeyException)
        {
            return null;
        }
    }

    private static string? PlaceOf(Dictionary<SshPublicKey, (string Path, int Line)> places, SshPublicKey key) =>
        places.TryGetValue(key, out (string Path, int Line) place) ? TextOf(place.Path, place.Line) : null;

    private static string TextOf(string path, int line) =>
        string.Create(CultureInfo.InvariantCulture, $"{RemoteText.EscapePath(path)}:{line}");
}
