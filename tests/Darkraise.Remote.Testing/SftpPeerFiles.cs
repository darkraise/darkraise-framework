using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Sftp;

namespace Darkraise.Remote.Testing;

// What outlives a session: the files, directories and links of a server, in memory, with bits, owners and times. Any number of
// sessions work on them, from any thread. The one user, `user` with the ids 1000, owns what is added; `/` and `/home` are
// root's, 0755. A path that does not start with a slash starts in /home/user, as a session does. The members here ask for no
// permission, and make the missing directories on the way to what they add. What sessions do is in the other half.
[Experimental("DRREMOTE001")]
internal sealed partial class SftpPeerFiles
{
    // Where a session starts.
    public const string Home = "/home/user";

    // The user's id, and that of its group.
    public const uint UserId = 1000;

    // 0755 and 0644.
    private const uint DirectoryPermissions = 0x1ED;
    private const uint FilePermissions = 0x1A4;

    // Of everything that is added without a time.
    private static readonly long DefaultTime = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero).ToUnixTimeSeconds();

    private readonly Lock _gate = new();
    private readonly SftpPeerNode _root = new(SftpPeerNode.Directory, DirectoryPermissions, DefaultTime, owner: 0);
    private readonly SftpPeerNode _homes = new(SftpPeerNode.Directory, DirectoryPermissions, DefaultTime, owner: 0);
    private readonly SftpPeerNode _home = new(SftpPeerNode.Directory, DirectoryPermissions, DefaultTime);

    public SftpPeerFiles()
    {
        Attach(_root, "home", _homes);
        Attach(_homes, "user", _home);
    }

    // Every file, directory and link by its whole path, in ordinal order, without /, /home and /home/user.
    public IReadOnlyList<string> Paths
    {
        get
        {
            lock (_gate)
            {
                var paths = new List<string>();
                Collect(_root, "", paths);
                paths.Sort(StringComparer.Ordinal);
                return paths;
            }
        }
    }

    // The bytes that a file of AddPattern has at this offset, and every WRITE to a server that KeepsNothing. No eight of them
    // that start at a multiple of eight come twice, and they are never all zero, so what is in the wrong place shows.
    public static void FillPattern(long offset, Span<byte> bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        Span<byte> edge = stackalloc byte[sizeof(ulong)];
        long block = offset / sizeof(ulong);
        int start = (int)(offset % sizeof(ulong));
        if (start > 0)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(edge, PatternOf(block++));
            int count = Math.Min(sizeof(ulong) - start, bytes.Length);
            edge.Slice(start, count).CopyTo(bytes);
            bytes = bytes[count..];
        }

        while (bytes.Length >= sizeof(ulong))
        {
            BinaryPrimitives.WriteUInt64LittleEndian(bytes, PatternOf(block++));
            bytes = bytes[sizeof(ulong)..];
        }

        BinaryPrimitives.WriteUInt64LittleEndian(edge, PatternOf(block));
        edge[..bytes.Length].CopyTo(bytes);
    }

    // False too for bytes behind the last that a file can have.
    public static bool IsPattern(long offset, ReadOnlySpan<byte> bytes)
    {
        if (offset > long.MaxValue - bytes.Length)
        {
            return false;
        }

        Span<byte> expected = stackalloc byte[1024];
        while (!bytes.IsEmpty)
        {
            Span<byte> part = expected[..Math.Min(expected.Length, bytes.Length)];
            FillPattern(offset, part);
            if (!bytes[..part.Length].SequenceEqual(part))
            {
                return false;
            }

            offset += part.Length;
            bytes = bytes[part.Length..];
        }

        return true;
    }

    // A file that is there gets the content, the bits and the time, and a handle that is open on it sees them; a link there gives
    // way to the file. 0644, and without a time 2026-01-02 03:04:05 UTC.
    public void AddFile(
        string path,
        ReadOnlySpan<byte> content,
        UnixFileMode permissions =
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead,
        DateTimeOffset? time = null
    )
    {
        lock (_gate)
        {
            SftpPeerNode file = FileAt(path);
            SftpPeerContent bytes = file.Content!;
            bytes.SetLength(0);
            bytes.Write(0, content);
            file.Permissions = (uint)permissions;
            file.WriteTime = time?.ToUnixTimeSeconds() ?? DefaultTime;
            file.AccessTime = file.WriteTime;
        }
    }

    // A file of any length that takes no memory: its bytes are computed from their offset. Otherwise as AddFile.
    public void AddPattern(string path, long length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        lock (_gate)
        {
            AddFile(path, []);
            if (length > 0)
            {
                FileAt(path).Content!.WritePattern(0, length);
            }
        }
    }

    // 0755. A directory that is there gets the bits.
    public void AddDirectory(
        string path,
        UnixFileMode permissions =
            UnixFileMode.UserRead
            | UnixFileMode.UserWrite
            | UnixFileMode.UserExecute
            | UnixFileMode.GroupRead
            | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead
            | UnixFileMode.OtherExecute
    )
    {
        lock (_gate)
        {
            Place place = PlaceOf(path);
            if (place.Node is { Entries: null })
            {
                throw new ArgumentException($"{path} is there and no directory.", nameof(path));
            }

            if (place.Node is { } directory)
            {
                directory.Permissions = (uint)permissions;
            }
            else
            {
                Attach(place.Directory, place.Name, new SftpPeerNode(SftpPeerNode.Directory, (uint)permissions, DefaultTime));
            }
        }
    }

    // Takes the place of a file or another link.
    public void AddLink(string path, string target)
    {
        ArgumentException.ThrowIfNullOrEmpty(target);
        lock (_gate)
        {
            Attach(FreePlace(path), new SftpPeerNode(SftpPeerNode.Link, LinkPermissions, DefaultTime) { Target = target });
        }
    }

    // A file, a link, or a directory with all that is in it. False: nothing was there.
    public bool Remove(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            if (Walk(path, LinkAtEnd.Stays, out Place place, asks: false) != SftpPeerErrno.None || place.Node is null)
            {
                return false;
            }

            Detach(place);
            return true;
        }
    }

    // The whole content of a file, or of the one a link leads to. A FileNotFoundException when there is none.
    public byte[] Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            if (
                Walk(path, LinkAtEnd.Followed, out Place place, asks: false) != SftpPeerErrno.None
                || place.Node?.Content is not { } content
            )
            {
                throw new FileNotFoundException($"The server has no file {path}.", path);
            }

            byte[] bytes = new byte[checked((int)content.Length)];
            content.Read(0, bytes);
            return bytes;
        }
    }

    // What an LSTAT says, a link not followed, or null when nothing is there. Times are whole seconds.
    public SftpAttributes? Find(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            return Walk(path, LinkAtEnd.FollowedBySlash, out Place place, asks: false) == SftpPeerErrno.None
                ? place.Node?.ToAttributes()
                : null;
        }
    }

    // The block's number times an odd one, which gives each block another value and none of them 0.
    private static ulong PatternOf(long block) => (ulong)(block + 1) * 0x9E37_79B9_7F4A_7C15;

    private static void Attach(SftpPeerNode directory, string name, SftpPeerNode node)
    {
        directory.Entries!.Add(name, node);
        node.NameCount++;
        if (node.Entries is not null)
        {
            node.Parent = directory;
        }
    }

    private static void Detach(Place place)
    {
        place.Directory.Entries!.Remove(place.Name);
        place.Node!.NameCount--;
    }

    private void Collect(SftpPeerNode directory, string path, List<string> into)
    {
        foreach ((string name, SftpPeerNode node) in directory.Entries!)
        {
            string whole = $"{path}/{name}";
            if (node != _homes && node != _home)
            {
                into.Add(whole);
            }

            if (node.Entries is not null)
            {
                Collect(node, whole, into);
            }
        }
    }

    private SftpPeerNode FileAt(string path)
    {
        if (PlaceOf(path).Node is { Content: not null } file)
        {
            return file;
        }

        var made = new SftpPeerNode(SftpPeerNode.File, FilePermissions, DefaultTime);
        Attach(FreePlace(path), made);
        return made;
    }

    private static void Attach(Place place, SftpPeerNode node) => Attach(place.Directory, place.Name, node);

    // The place of a path with nothing there any more.
    private Place FreePlace(string path)
    {
        Place place = PlaceOf(path);
        if (place.Node is { Entries: not null })
        {
            throw new ArgumentException($"{path} is a directory.", nameof(path));
        }

        if (place.Node is not null)
        {
            Detach(place);
        }

        return place;
    }

    // Where a path leads to, its missing directories made.
    private Place PlaceOf(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        int slash = path.LastIndexOf('/');
        if (slash > 0)
        {
            string directory = path[..slash];
            SftpPeerErrno missing = Walk(directory, LinkAtEnd.Followed, out Place parent, asks: false);
            if (missing == SftpPeerErrno.NoEntry || (missing == SftpPeerErrno.None && parent.Node is null))
            {
                AddDirectory(directory);
            }
        }

        SftpPeerErrno error = Walk(path, LinkAtEnd.Stays, out Place place, asks: false);
        return error == SftpPeerErrno.None
            ? place
            : throw new ArgumentException($"{path} cannot be added: {error}.", nameof(path));
    }
}
