using System.Diagnostics.CodeAnalysis;
using System.Text;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.KnownHosts;

// One line of a known_hosts file, `[marker] hosts keytype base64 [comment]` with blanks between the fields. The host list is
// a hashed name or patterns with commas between them, a negated one behind a '!'.
[Experimental("DRREMOTE001")]
internal readonly ref struct KnownHostsFileLine
{
    private readonly ReadOnlySpan<byte> _hosts;

    private KnownHostsFileLine(
        ReadOnlySpan<byte> before,
        ReadOnlySpan<byte> hosts,
        ReadOnlySpan<byte> after,
        bool isRevoked,
        bool isAuthority
    )
    {
        Before = before;
        _hosts = hosts;
        After = after;
        IsRevoked = isRevoked;
        IsAuthority = isAuthority;
    }

    // What stands in front of the host list, and what follows it, for a line that is written back with another list.
    public ReadOnlySpan<byte> Before { get; }

    public ReadOnlySpan<byte> After { get; }

    // Whether the hosts of the line have lost trust in its key, instead of being known by it.
    public bool IsRevoked { get; }

    // Whether the key of the line is an authority that signs the certificates of its hosts. They are not known by it.
    public bool IsAuthority { get; }

    private bool IsHashed => _hosts[0] == (byte)'|';

    // False for a line that says nothing about the key of a host: an empty one, a comment, and one with any other marker than
    // the two or with a second one.
    public static bool TryRead(ReadOnlySpan<byte> text, out KnownHostsFileLine line)
    {
        line = default;
        ReadOnlySpan<byte> rest = text;
        ReadOnlySpan<byte> hosts = NextField(ref rest);
        bool isRevoked = hosts.SequenceEqual("@revoked"u8);
        bool isAuthority = hosts.SequenceEqual("@cert-authority"u8);
        bool isMarked = isRevoked || isAuthority;
        if (isMarked)
        {
            hosts = NextField(ref rest);
        }

        // A '#' makes a comment only of a line that starts with it. Behind a marker it is a part of the hosts, and a line that
        // revokes a key is not to be missed.
        if (hosts.IsEmpty || hosts[0] == (byte)'@' || (!isMarked && hosts[0] == (byte)'#'))
        {
            return false;
        }

        int end = text.Length - rest.Length;
        line = new KnownHostsFileLine(text[..(end - hosts.Length)], hosts, text[end..], isRevoked, isAuthority);
        return true;
    }

    // Whether one of the patterns matches the name and none of the negated ones does.
    public bool Covers(KnownHostsFileName name)
    {
        if (IsHashed)
        {
            return name.IsHashedIn(_hosts);
        }

        string hosts = KnownHostsFileName.Lower(_hosts);
        bool covers = false;
        foreach (Range range in hosts.AsSpan().Split(','))
        {
            ReadOnlySpan<char> pattern = hosts.AsSpan(range);
            bool isNegated = pattern is ['!', ..];
            if (RemotePattern.Matches(name.Text, isNegated ? pattern[1..] : pattern, ignoreCase: false))
            {
                if (isNegated)
                {
                    return false;
                }

                covers = true;
            }
        }

        return covers;
    }

    // False when the module cannot read the key. One of a type it does not know is read.
    public bool TryReadKey([NotNullWhen(true)] out SshPublicKey? key)
    {
        ReadOnlySpan<byte> rest = After;
        ReadOnlySpan<byte> type = NextField(ref rest);
        ReadOnlySpan<byte> blob = NextField(ref rest);
        key = null;
        return !blob.IsEmpty
            && SshPublicKey.TryParse($"{Encoding.Latin1.GetString(type)} {Encoding.Latin1.GetString(blob)}", out key);
    }

    // Whether this is one of the host's own lines, those by which it is known, and the key in it.
    public bool TryReadOwn(KnownHostsFileName name, [NotNullWhen(true)] out SshPublicKey? key)
    {
        key = null;
        return !IsRevoked && !IsAuthority && Covers(name) && TryReadKey(out key);
    }

    // The host list of a line that covers `name`, changed so that it does not and that nothing changes for any other host.
    // Null when no other host is left in it.
    public string? HostsWithout(KnownHostsFileName name)
    {
        if (IsHashed)
        {
            return null;
        }

        string written = Encoding.Latin1.GetString(_hosts);
        string lowered = KnownHostsFileName.Lower(_hosts);
        List<string> kept = [];
        bool coversOthers = false;
        bool coversName = false;
        foreach (Range range in lowered.AsSpan().Split(','))
        {
            ReadOnlySpan<char> pattern = lowered.AsSpan(range);
            if (pattern.SequenceEqual(name.Text))
            {
                continue;
            }

            kept.Add(written[range]);
            if (pattern is not ([] or ['!', ..]))
            {
                coversOthers = true;
                coversName |= RemotePattern.Matches(name.Text, pattern, ignoreCase: false);
            }
        }

        if (!coversOthers)
        {
            return null;
        }

        if (coversName)
        {
            kept.Add("!" + name.Text);
        }

        // In front of a list each of these means something else: a hashed name, a comment, a marker. An empty pattern
        // before it matches no host and keeps it what it was.
        if (kept[0] is ['|' or '#' or '@', ..])
        {
            kept.Insert(0, "");
        }

        return string.Join(',', kept);
    }

    private static ReadOnlySpan<byte> NextField(scoped ref ReadOnlySpan<byte> rest)
    {
        rest = rest.TrimStart(" \t"u8);
        int blank = rest.IndexOfAny((byte)' ', (byte)'\t');
        ReadOnlySpan<byte> field = blank < 0 ? rest : rest[..blank];
        rest = rest[field.Length..];
        return field;
    }
}
