using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Remote.Testing;

// The calls to the system that sftp-server makes, named after them, for the user 1000. Each asks for the permission it needs,
// the owner's, the group's or the others' bits, but for one that every owner has here and Linux gives to root alone: to give a
// file away. `now` is what a change sets a time to. A node is null when the call failed.
internal sealed partial class SftpPeerFiles
{
    // Bits of one of the three triples.
    private const uint MayRead = 4;
    private const uint MayWrite = 2;
    private const uint MaySearch = 1;

    // 0777, which nobody looks at.
    private const uint LinkPermissions = 0x1FF;

    // NAME_MAX, PATH_MAX without its NUL, and the links that Linux follows in one path.
    private const int MaxName = 255;
    private const int MaxPath = 4095;
    private const int MaxLinks = 40;

    private enum LinkAtEnd
    {
        // stat(2), open(2).
        Followed,

        // lstat(2): `link/` is what it leads to.
        FollowedBySlash,

        // Where the call makes, takes away or renames the last name itself.
        Stays,
    }

    // stat(2) and lstat(2).
    public SftpPeerErrno Stat(string path, bool follows, out SftpPeerNode? node)
    {
        lock (_gate)
        {
            SftpPeerErrno error = Walk(path, follows ? LinkAtEnd.Followed : LinkAtEnd.FollowedBySlash, out Place place);
            node = place.Node;
            return error == SftpPeerErrno.None && node is null ? SftpPeerErrno.NoEntry : error;
        }
    }

    // fstat(2).
    public SftpAttributes Stat(SftpPeerNode node)
    {
        lock (_gate)
        {
            return node.ToAttributes();
        }
    }

    public int CountLinks(SftpPeerNode node)
    {
        lock (_gate)
        {
            return node.LinkCount;
        }
    }

    // open(2). The permissions are those of a new file, the umask taken off.
    public SftpPeerErrno Open(string path, SftpOpenFlags flags, uint permissions, long now, out SftpPeerNode? node)
    {
        node = null;
        bool creates = flags.HasFlag(SftpOpenFlags.Create);
        bool isExclusive = creates && flags.HasFlag(SftpOpenFlags.Exclusive);
        bool truncates = flags.HasFlag(SftpOpenFlags.Truncate);
        bool writes = flags.HasFlag(SftpOpenFlags.Write);
        bool reads = flags.HasFlag(SftpOpenFlags.Read) || !writes;
        bool stays = isExclusive || (creates && path.EndsWith('/'));
        lock (_gate)
        {
            SftpPeerErrno error = Walk(path, stays ? LinkAtEnd.Stays : LinkAtEnd.Followed, out Place place);
            if (error != SftpPeerErrno.None)
            {
                return error;
            }

            if (creates && place.HasSlash)
            {
                return SftpPeerErrno.IsDirectory;
            }

            if (place.Node is not { } found)
            {
                if (!creates)
                {
                    return SftpPeerErrno.NoEntry;
                }

                return Make(place, () => new SftpPeerNode(SftpPeerNode.File, permissions, now), now, out node);
            }

            if (isExclusive)
            {
                return SftpPeerErrno.Exists;
            }

            if (found.Entries is not null && (creates || truncates || writes))
            {
                return SftpPeerErrno.IsDirectory;
            }

            if (!Allows(found, (reads ? MayRead : 0) | (writes || truncates ? MayWrite : 0)))
            {
                return SftpPeerErrno.NoAccess;
            }

            if (truncates)
            {
                found.Content!.SetLength(0);
                found.WriteTime = now;
            }

            node = found;
            return SftpPeerErrno.None;
        }
    }

    // pread(2). -1: the node is a directory.
    public int Read(SftpPeerNode node, long offset, Span<byte> into)
    {
        lock (_gate)
        {
            return node.Content?.Read(offset, into) ?? -1;
        }
    }

    // pwrite(2), and write(2) on a file opened to append when there is no offset. `isPattern`: the bytes are those of
    // AddPattern at that place, and none is kept.
    public SftpPeerErrno Write(SftpPeerNode node, long? offset, ReadOnlySpan<byte> data, long now, bool isPattern = false)
    {
        lock (_gate)
        {
            if (node.Content is not { } content)
            {
                return SftpPeerErrno.IsDirectory;
            }

            if (data.IsEmpty)
            {
                return SftpPeerErrno.None;
            }

            long start = offset ?? content.Length;
            if (start > long.MaxValue - data.Length)
            {
                return SftpPeerErrno.TooLarge;
            }

            if (isPattern)
            {
                content.WritePattern(start, start + data.Length);
            }
            else
            {
                content.Write(start, data);
            }

            node.WriteTime = now;
            return SftpPeerErrno.None;
        }
    }

    // truncate(2), and ftruncate(2) for a handle that may write.
    public SftpPeerErrno Truncate(SftpPeerNode node, ulong length, long now, bool asks)
    {
        lock (_gate)
        {
            if (length > long.MaxValue)
            {
                return SftpPeerErrno.Invalid;
            }

            if (node.Content is not { } content)
            {
                return SftpPeerErrno.IsDirectory;
            }

            if (asks && !Allows(node, MayWrite))
            {
                return SftpPeerErrno.NoAccess;
            }

            if (content.Length != (long)length)
            {
                content.SetLength((long)length);
                node.WriteTime = now;
            }

            return SftpPeerErrno.None;
        }
    }

    // chmod(2). Linux has no bits for a link.
    public SftpPeerErrno ChangeMode(SftpPeerNode node, uint permissions)
    {
        lock (_gate)
        {
            if (node.Target is not null)
            {
                return SftpPeerErrno.NotSupported;
            }

            if (node.UserId != UserId)
            {
                return SftpPeerErrno.NotPermitted;
            }

            node.Permissions = permissions;
            return SftpPeerErrno.None;
        }
    }

    // utimes(2).
    public SftpPeerErrno ChangeTimes(SftpPeerNode node, long access, long write)
    {
        lock (_gate)
        {
            if (node.UserId != UserId)
            {
                return SftpPeerErrno.NotPermitted;
            }

            node.AccessTime = access;
            node.WriteTime = write;
            return SftpPeerErrno.None;
        }
    }

    // chown(2). An id of 2^32 - 1 leaves the old one.
    public SftpPeerErrno ChangeOwner(SftpPeerNode node, uint userId, uint groupId)
    {
        lock (_gate)
        {
            if (node.UserId != UserId)
            {
                return SftpPeerErrno.NotPermitted;
            }

            node.UserId = userId == uint.MaxValue ? node.UserId : userId;
            node.GroupId = groupId == uint.MaxValue ? node.GroupId : groupId;
            return SftpPeerErrno.None;
        }
    }

    // opendir(3), and the names that readdir(3) gives.
    public SftpPeerErrno OpenDirectory(string path, out string[]? names)
    {
        lock (_gate)
        {
            names = null;
            SftpPeerErrno error = Stat(path, follows: true, out SftpPeerNode? node);
            if (node is null)
            {
                return error;
            }

            if (node.Entries is null)
            {
                return SftpPeerErrno.NotDirectory;
            }

            if (!Allows(node, MayRead))
            {
                return SftpPeerErrno.NoAccess;
            }

            names = [".", "..", .. node.Entries.Keys];
            return SftpPeerErrno.None;
        }
    }

    // mkdir(2). The permissions have the umask taken off.
    public SftpPeerErrno MakeDirectory(string path, uint permissions, long now)
    {
        lock (_gate)
        {
            SftpPeerErrno error = Walk(path, LinkAtEnd.Stays, out Place place);
            if (error != SftpPeerErrno.None)
            {
                return error;
            }

            return Make(
                place with
                {
                    HasSlash = false,
                },
                () => new SftpPeerNode(SftpPeerNode.Directory, permissions, now),
                now,
                out _
            );
        }
    }

    // rmdir(2).
    public SftpPeerErrno RemoveDirectory(string path, long now)
    {
        lock (_gate)
        {
            SftpPeerErrno error = Walk(path, LinkAtEnd.Stays, out Place place);
            if (error != SftpPeerErrno.None || !place.IsName)
            {
                return error != SftpPeerErrno.None ? error
                    : place.Name == "." ? SftpPeerErrno.Invalid
                    : place.Name == ".." ? SftpPeerErrno.NotEmpty
                    : SftpPeerErrno.Busy;
            }

            return place.Node switch
            {
                null => SftpPeerErrno.NoEntry,
                _ when !MayChange(place.Directory) => SftpPeerErrno.NoAccess,
                { Entries: null } => SftpPeerErrno.NotDirectory,
                { Entries.Count: > 0 } => SftpPeerErrno.NotEmpty,
                _ => Take(place, now),
            };
        }
    }

    // unlink(2).
    public SftpPeerErrno Unlink(string path, long now)
    {
        lock (_gate)
        {
            SftpPeerErrno error = Walk(path, LinkAtEnd.Stays, out Place place);
            if (error != SftpPeerErrno.None)
            {
                return error;
            }

            return place.Node switch
            {
                null => SftpPeerErrno.NoEntry,
                { Entries: null } when place.HasSlash => SftpPeerErrno.NotDirectory,
                _ when !place.IsName => SftpPeerErrno.IsDirectory,
                _ when !MayChange(place.Directory) => SftpPeerErrno.NoAccess,
                { Entries: not null } => SftpPeerErrno.IsDirectory,
                _ => Take(place, now),
            };
        }
    }

    // link(2). A link is not followed, it gets a second name itself.
    public SftpPeerErrno Link(string path, string newPath, long now)
    {
        lock (_gate)
        {
            SftpPeerErrno error = Stat(path, follows: false, out SftpPeerNode? node);
            if (node is null)
            {
                return error;
            }

            error = Walk(newPath, LinkAtEnd.Stays, out Place place);
            if (error != SftpPeerErrno.None)
            {
                return error;
            }

            return place.Node is null && node.Entries is not null
                ? SftpPeerErrno.NotPermitted
                : Make(place, () => node, now, out _);
        }
    }

    // symlink(2).
    public SftpPeerErrno MakeLink(string target, string path, long now)
    {
        lock (_gate)
        {
            if (target.Length == 0)
            {
                return SftpPeerErrno.NoEntry;
            }

            if (IsLonger(target, MaxPath))
            {
                return SftpPeerErrno.NameTooLong;
            }

            SftpPeerErrno error = Walk(path, LinkAtEnd.Stays, out Place place);
            return error != SftpPeerErrno.None
                ? error
                : Make(place, () => new SftpPeerNode(SftpPeerNode.Link, LinkPermissions, now) { Target = target }, now, out _);
        }
    }

    // readlink(2).
    public SftpPeerErrno ReadLink(string path, out string? target)
    {
        lock (_gate)
        {
            SftpPeerErrno error = Stat(path, follows: false, out SftpPeerNode? node);
            target = node?.Target;
            return node is not null && target is null ? SftpPeerErrno.Invalid : error;
        }
    }

    // rename(2).
    public SftpPeerErrno Rename(string path, string newPath, long now)
    {
        lock (_gate)
        {
            SftpPeerErrno error = Walk(path, LinkAtEnd.Stays, out Place from);
            if (error != SftpPeerErrno.None)
            {
                return error;
            }

            error = Walk(newPath, LinkAtEnd.Stays, out Place to);
            if (error != SftpPeerErrno.None)
            {
                return error;
            }

            if (!from.IsName || !to.IsName)
            {
                return SftpPeerErrno.Busy;
            }

            if (from.Node is not { } node)
            {
                return SftpPeerErrno.NoEntry;
            }

            error = CheckRename(from, to, node);
            if (error != SftpPeerErrno.None || node == to.Node)
            {
                // Two names of one file stay both.
                return error;
            }

            if (to.Node is not null)
            {
                Take(to, now);
            }

            Take(from, now);
            Attach(to, node);
            to.Directory.WriteTime = now;
            return SftpPeerErrno.None;
        }
    }

    // realpath(3) as sftp-server has it: the last name need not be there, and `..` takes off a name whatever it is of.
    public SftpPeerErrno RealPath(string path, out string? resolved)
    {
        lock (_gate)
        {
            resolved = null;
            List<string> names = path.StartsWith('/') ? [] : ["home", "user"];
            string rest = path;
            int links = 0;
            while (rest.Length > 0)
            {
                int slash = rest.IndexOf('/');
                string name = slash < 0 ? rest : rest[..slash];
                rest = slash < 0 ? "" : rest[(slash + 1)..];
                if (name is "" or ".")
                {
                    continue;
                }

                if (name == "..")
                {
                    names.RemoveRange(Math.Max(names.Count - 1, 0), Math.Min(names.Count, 1));
                    continue;
                }

                names.Add(name);
                SftpPeerErrno error = Stat("/" + string.Join('/', names), follows: false, out SftpPeerNode? node);
                if (node is null && (error != SftpPeerErrno.NoEntry || slash >= 0))
                {
                    return error;
                }

                if (node?.Target is { } target)
                {
                    links++;
                    if (links > MaxLinks)
                    {
                        return SftpPeerErrno.LinkLoop;
                    }

                    names.RemoveAt(names.Count - 1);
                    if (target.StartsWith('/'))
                    {
                        names.Clear();
                    }

                    rest = slash < 0 ? target : $"{target}/{rest}";
                }
            }

            resolved = "/" + string.Join('/', names);
            return SftpPeerErrno.None;
        }
    }

    // In bytes, of which a character takes three at the most, so a short text need not be counted.
    private static bool IsLonger(string text, int length) =>
        text.Length > length / 3 && SftpPeerText.Encode(text).Length > length;

    private static bool Allows(SftpPeerNode node, uint bits)
    {
        int shift =
            node.UserId == UserId ? 6
            : node.GroupId == UserId ? 3
            : 0;
        return ((node.Permissions >> shift) & bits) == bits;
    }

    // Whether names may be made in this directory and taken away.
    private static bool MayChange(SftpPeerNode directory) => Allows(directory, MayWrite | MaySearch);

    private static bool IsWithin(SftpPeerNode directory, SftpPeerNode other)
    {
        for (SftpPeerNode? at = directory; at is not null; at = at.Parent)
        {
            if (at == other)
            {
                return true;
            }
        }

        return false;
    }

    private static SftpPeerErrno CheckRename(Place from, Place to, SftpPeerNode node)
    {
        bool isDirectory = node.Entries is not null;
        if (!isDirectory && (from.HasSlash || to.HasSlash))
        {
            return SftpPeerErrno.NotDirectory;
        }

        if (isDirectory && IsWithin(to.Directory, node))
        {
            return SftpPeerErrno.Invalid;
        }

        if (to.Node is { Entries: not null } && IsWithin(from.Directory, to.Node))
        {
            return SftpPeerErrno.NotEmpty;
        }

        if (node == to.Node)
        {
            return SftpPeerErrno.None;
        }

        // The `..` of a directory that moves is written, too.
        bool moves = isDirectory && from.Directory != to.Directory;
        if (!MayChange(from.Directory) || !MayChange(to.Directory) || (moves && !Allows(node, MayWrite)))
        {
            return SftpPeerErrno.NoAccess;
        }

        return to.Node switch
        {
            null => SftpPeerErrno.None,
            { Entries: null } when isDirectory => SftpPeerErrno.NotDirectory,
            { Entries: not null } when !isDirectory => SftpPeerErrno.IsDirectory,
            { Entries.Count: > 0 } => SftpPeerErrno.NotEmpty,
            _ => SftpPeerErrno.None,
        };
    }

    // Puts what `make` gives under a name that has to be free. A slash behind it is for a directory alone.
    private static SftpPeerErrno Make(Place place, Func<SftpPeerNode> make, long now, out SftpPeerNode? node)
    {
        node = null;
        if (place.Node is not null)
        {
            return SftpPeerErrno.Exists;
        }

        if (place.HasSlash)
        {
            return SftpPeerErrno.NoEntry;
        }

        if (!MayChange(place.Directory))
        {
            return SftpPeerErrno.NoAccess;
        }

        node = make();
        Attach(place, node);
        place.Directory.WriteTime = now;
        return SftpPeerErrno.None;
    }

    private static SftpPeerErrno Take(Place place, long now)
    {
        Detach(place);
        place.Directory.WriteTime = now;
        return SftpPeerErrno.None;
    }

    // Goes along a path as the kernel does. `asks`: every directory on the way has to let the user through.
    private SftpPeerErrno Walk(string path, LinkAtEnd link, out Place place, bool asks = true)
    {
        place = default;
        if (path.Length == 0)
        {
            return SftpPeerErrno.NoEntry;
        }

        if (IsLonger(path, MaxPath))
        {
            return SftpPeerErrno.NameTooLong;
        }

        SftpPeerNode directory = path.StartsWith('/') ? _root : _home;
        string rest = path;
        int links = 0;
        while (true)
        {
            rest = rest.TrimStart('/');
            if (rest.Length == 0)
            {
                place = new Place(directory, "/", directory, HasSlash: true);
                return SftpPeerErrno.None;
            }

            int slash = rest.IndexOf('/');
            string name = slash < 0 ? rest : rest[..slash];
            rest = slash < 0 ? "" : rest[slash..];
            bool isLast = rest.AsSpan().TrimStart('/').IsEmpty;
            bool hasSlash = rest.Length > 0;
            if (asks && !Allows(directory, MaySearch))
            {
                return SftpPeerErrno.NoAccess;
            }

            if (IsLonger(name, MaxName))
            {
                return SftpPeerErrno.NameTooLong;
            }

            SftpPeerNode? node = Entry(directory, name);
            bool follows = !isLast || link == LinkAtEnd.Followed || (hasSlash && link == LinkAtEnd.FollowedBySlash);
            if (follows && node?.Target is { } target)
            {
                links++;
                if (links > MaxLinks)
                {
                    return SftpPeerErrno.LinkLoop;
                }

                directory = target.StartsWith('/') ? _root : directory;
                rest = target + rest;
                continue;
            }

            if (!isLast && node is null)
            {
                return SftpPeerErrno.NoEntry;
            }

            if (follows && hasSlash && node is { Entries: null })
            {
                return SftpPeerErrno.NotDirectory;
            }

            if (isLast)
            {
                place = new Place(directory, name, node, hasSlash);
                return SftpPeerErrno.None;
            }

            directory = node!;
        }
    }

    private static SftpPeerNode? Entry(SftpPeerNode directory, string name) =>
        name switch
        {
            "." => directory,
            ".." => directory.Parent ?? directory,
            _ => directory.Entries!.TryGetValue(name, out SftpPeerNode? node) ? node : null,
        };

    // What a path comes to: the directory its last name stands in, that name, and what is there, if anything is.
    private readonly record struct Place(SftpPeerNode Directory, string Name, SftpPeerNode? Node, bool HasSlash)
    {
        public bool IsName => Name is not ("." or ".." or "/");
    }
}
