using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>remote-ssh-knownhosts-file</c> target: the first byte picks a host, and whether its name is hashed, and the rest is a
/// <c>known_hosts</c> file. The file is asked about that host and three neighbours, then a key is added for the host, and the
/// host is taken out of the file.
/// </summary>
/// <remarks>
/// A file fails with a <see cref="RemoteException"/> alone, for a length past its limit. A run is a finding too when an edit
/// breaks what <see cref="KnownHostsFile"/> promises: the host is then known by the new key and no other of its type, or by none
/// at all, no neighbour's answer changes, no revocation is lost or won, and adding a key twice is adding it once.
/// </remarks>
public static class RemoteKnownHostsTarget
{
    /// <summary>
    /// The largest input. A line for the host whose key cannot be read costs an exception, and a run reads the file some twenty
    /// times, so a larger file would measure exceptions.
    /// </summary>
    public const int MaxInputBytes = 16_384;

    // Short enough for an input to hold several lines that pass it.
    private const int MaxLineBytes = 4_096;

    // An edit may put an exception into every line, which makes a file of short ones two and a half times as long. It is read
    // again all the same.
    private const int MaxFileBytes = 4 * MaxInputBytes;

    // An edited file holds the input, an exception for each of its lines and one entry, in a buffer that doubles as it grows.
    private const long MaxRequest = 65_536;

    // The exceptions of the lines whose key cannot be read are most of what a run allocates: 23 MB for a file that is nothing but
    // `* a b` lines.
    private const long HeapCeiling = 67_108_864;

    private const byte HashesName = 4;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "remote-ssh-knownhosts-file",
            [RemoteRun.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/RemoteKnownHostsTarget.cs",
                "src/Darkraise/Remote/RemotePattern.cs",
                "src/Darkraise/Remote/Ssh/Keys",
                "src/Darkraise/Remote/Ssh/KnownHosts",
                .. RemoteRun.SharedSources,
            ],
            RemoteRun.Budgets(MaxRequest) with
            {
                HeapCeiling = HeapCeiling,
            },
            "remote-ssh-knownhosts-file.dict",
            false,
            Run,
            RemoteRun.IsExpected
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length is 0 or > MaxInputBytes)
        {
            return;
        }

        context.MarkIdentifyDone();
        RemoteRun.Counted(() => Edit(input.Span[0], input[1..], context.CancellationToken));
    }

    private static void Edit(byte selector, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var limits = new RemoteLimits { MaxKnownHostsFileLength = MaxFileBytes, MaxKnownHostsLineLength = MaxLineBytes };
        var file = new KnownHostsFile("/known_hosts", limits);
        RemoteEndpoint[] hosts =
        [
            new("host.example.org", 22),
            new("host.example.org", 2222),
            new("other.example.org", 22),
            new("2001:db8::1", 22),
        ];
        RemoteEndpoint host = hosts[selector % hosts.Length];
        var key = SshPublicKey.FromBlob([0, 0, 0, 11, .. "ssh-ed25519"u8, 0, 0, 0, 32, .. new byte[32]]);
        byte[] salt = (selector & HashesName) == 0 ? [] : [.. "a salt of 20 bytes.."u8];
        KnownHostsFileFinding[] before = [.. hosts.Select(neighbour => Find(content.Span, neighbour))];
        KnownHostsFileFinding known = before[Array.IndexOf(hosts, host)];
        var editor = new KnownHostsFileEditor(file, host, cancellationToken);

        using var added = new WireBuffer();
        int left = editor.Add(content.Span, key, salt, added);
        CheckNeighbours(added.Span);
        KnownHostsFileFinding now = Find(added.Span, host);
        Promise(now.IsKnown, "The key that was added is not known.");
        Promise(now.Keys.Count(IsSameType) == 1, "Another key of the type is still known.");
        Promise(
            now.Keys.Where(other => !IsSameType(other)).SequenceEqual(known.Keys.Where(other => !IsSameType(other))),
            "A key of another type changed."
        );
        Promise(!known.IsKnown || left > 0 || added.Span.SequenceEqual(content.Span), "A file that had the key changed.");

        using var again = new WireBuffer();
        Promise(editor.Add(added.Span, key, salt, again) == 0, "Adding the key again finds a line to change.");
        Promise(again.Span.SequenceEqual(added.Span), "Adding the key again changes the file.");

        using var removed = new WireBuffer();
        int lines = editor.Remove(content.Span, removed);
        CheckNeighbours(removed.Span);
        Promise(Find(removed.Span, host).Keys.Count == 0, "The host that was removed is still known.");
        Promise((lines > 0) == (known.Keys.Count > 0), "The number of lines is not that of the host's own.");

        KnownHostsFileFinding Find(ReadOnlySpan<byte> text, RemoteEndpoint endpoint)
        {
            var finding = new KnownHostsFileFinding(endpoint, key);
            finding.Read(text, file, cancellationToken);
            return finding;
        }

        bool IsSameType(SshPublicKey other) => other.KeyType == key.KeyType;

        void CheckNeighbours(ReadOnlySpan<byte> edited)
        {
            for (int i = 0; i < hosts.Length; i++)
            {
                KnownHostsFileFinding after = Find(edited, hosts[i]);
                Promise((after.RevokedAt is null) == (before[i].RevokedAt is null), "The edit changed what is revoked.");
                Promise(hosts[i] == host || after.Keys.SequenceEqual(before[i].Keys), "The edit changed another host's keys.");
            }
        }
    }

    private static void Promise(bool holds, string broken)
    {
        if (!holds)
        {
            throw new InvalidOperationException(broken);
        }
    }
}
