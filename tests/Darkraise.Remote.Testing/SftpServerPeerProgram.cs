using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Remote.Testing;

// What OpenSSH's sftp-server does with each request, and what the habits make of it. Several checks may fail for one request, and
// they stand in the order of the original, for the first one gives the code.
[Experimental("DRREMOTE001")]
internal sealed class SftpServerPeerProgram(SftpPeerFiles files, SftpServerPeerOptions options)
{
    // The most that one READ brings, and what the server announces for a WRITE, although it takes any that fits a message.
    private const int MaxLength = 261_120;

    // SftpServerHabits.ShortAnswers.
    private const int ShortLength = 65_536;

    // A copy-data reads and writes so much at a time.
    private const int CopyLength = 65_536;

    private const int NamesInAnswer = 100;

    // What a file and a directory get without permissions in the request, before the umask: 0666 and 0777.
    private const uint FilePermissions = 0x1B6;
    private const uint DirectoryPermissions = 0x1FF;

    // 01777: mkdir(2) takes no set-id bits.
    private const uint DirectoryMask = 0x3FF;

    // bsize, frsize, blocks, bfree, bavail, files, ffree, favail, fsid, flag, namemax: 10 GiB, half of them free.
    private static readonly ulong[] Volume = [4096, 4096, 2_621_440, 1_310_720, 1_179_648, 655_360, 655_000, 655_000, 1, 0, 255];

    private static readonly (SftpExtensions Extension, string Name, string Version)[] Known =
    [
        (SftpExtensions.PosixRename, "posix-rename@openssh.com", "1"),
        (SftpExtensions.StatVfs, "statvfs@openssh.com", "2"),
        (SftpExtensions.FStatVfs, "fstatvfs@openssh.com", "2"),
        (SftpExtensions.HardLink, "hardlink@openssh.com", "1"),
        (SftpExtensions.FSync, "fsync@openssh.com", "1"),
        (SftpExtensions.LSetStat, "lsetstat@openssh.com", "1"),
        (SftpExtensions.Limits, "limits@openssh.com", "1"),
        (SftpExtensions.ExpandPath, "expand-path@openssh.com", "1"),
        (SftpExtensions.CopyData, "copy-data", "1"),
        (SftpExtensions.HomeDirectory, "home-directory", "1"),
        (SftpExtensions.UsersGroupsById, "users-groups-by-id@openssh.com", "1"),
    ];

    public SftpServerPeerHandles Handles { get; } = new();

    private long Now => options.Time.GetUtcNow().ToUnixTimeSeconds();

    // The extension of this name, None when the server has not announced it.
    public SftpExtensions Find(string name) => Known.FirstOrDefault(known => known.Name == name).Extension & options.Extensions;

    // Any thread, any number at a time. The caller sees to it that each request comes once.
    public SftpPeerReply Serve(SftpPeerRequest request) =>
        request.Type switch
        {
            SftpMessageType.Init => Greet(),
            SftpMessageType.Open => Open(request),
            SftpMessageType.Close => Status(request, Handles.Close(request.Handle) ? SftpPeerErrno.None : SftpPeerErrno.NoEntry),
            SftpMessageType.Read => Read(request),
            SftpMessageType.Write => Write(request),
            SftpMessageType.LStat => Stat(request, follows: false),
            SftpMessageType.Stat => Stat(request, follows: true),
            SftpMessageType.FStat => OpenFile(request.Handle) is { } file
                ? Describe(request, file)
                : Status(request, SftpError.Failure),
            SftpMessageType.SetStat => SetStat(request, follows: true),
            SftpMessageType.FSetStat => SetStat(request),
            SftpMessageType.OpenDir => OpenDirectory(request),
            SftpMessageType.ReadDir => ReadDirectory(request),
            SftpMessageType.Remove => Status(request, files.Unlink(request.Path!, Now)),
            SftpMessageType.MkDir => Status(request, MakeDirectory(request)),
            SftpMessageType.RmDir => Status(request, files.RemoveDirectory(request.Path!, Now)),
            SftpMessageType.RealPath => RealPath(request, request.Path!),
            SftpMessageType.ReadLink => ReadLink(request),
            SftpMessageType.Rename => Status(request, Rename(request.Path!, request.NewPath!)),
            SftpMessageType.SymLink => Status(request, MakeLink(request.Path!, request.NewPath!)),
            SftpMessageType.Extended => ServeExtended(request),
            _ => Status(request, SftpError.OperationUnsupported),
        };

    private SftpPeerReply ServeExtended(SftpPeerRequest request) =>
        request.Asked switch
        {
            SftpExtensions.PosixRename => Status(request, files.Rename(request.Path!, request.NewPath!, Now)),
            SftpExtensions.StatVfs => files.Stat(request.Path!, follows: true, out _) is var error and not SftpPeerErrno.None
                ? Status(request, error)
                : Numbers(request, Volume),
            SftpExtensions.FStatVfs => OpenFile(request.Handle) is null
                ? Status(request, SftpError.Failure)
                : Numbers(request, Volume),
            SftpExtensions.HardLink => Status(request, files.Link(request.Path!, request.NewPath!, Now)),
            SftpExtensions.FSync => Status(
                request,
                OpenFile(request.Handle) is null ? SftpPeerErrno.NoEntry : SftpPeerErrno.None
            ),
            SftpExtensions.LSetStat => request.Changes.Size is null
                ? SetStat(request, follows: false)
                : Status(request, SftpError.BadMessage),
            SftpExtensions.Limits => Numbers(
                request,
                [SftpServerPeerInbox.MaxLength, MaxLength, MaxLength, SftpServerPeerHandles.Most]
            ),
            SftpExtensions.ExpandPath => ExpandPath(request),
            SftpExtensions.CopyData => Copy(request),
            SftpExtensions.HomeDirectory => HomeOf(request.UserName) is { } home
                ? Name(request, home)
                : Status(request, SftpError.Failure),
            SftpExtensions.UsersGroupsById => NamesOfIds(request),
            _ => Status(request, SftpError.OperationUnsupported),
        };

    private static SftpError CodeOf(SftpPeerErrno error) =>
        error switch
        {
            SftpPeerErrno.None => SftpError.None,
            SftpPeerErrno.NoEntry or SftpPeerErrno.NotDirectory or SftpPeerErrno.BadDescriptor or SftpPeerErrno.LinkLoop =>
                SftpError.NoSuchFile,
            SftpPeerErrno.NotPermitted or SftpPeerErrno.NoAccess => SftpError.PermissionDenied,
            SftpPeerErrno.NameTooLong or SftpPeerErrno.Invalid => SftpError.BadMessage,
            _ => SftpError.Failure,
        };

    private static SftpPeerReply Status(SftpPeerRequest request, SftpError code, string? message = null) =>
        new(SftpPeerMessages.Status(request.Id, code, message));

    private static SftpPeerReply Name(SftpPeerRequest request, string name) =>
        new(SftpPeerMessages.Names(request.Id, new SftpPeerName(name, longName: name)));

    private static SftpPeerReply Numbers(SftpPeerRequest request, ReadOnlySpan<ulong> numbers)
    {
        using var body = new WireBuffer();
        foreach (ulong number in numbers)
        {
            body.WriteUInt64(number);
        }

        return new SftpPeerReply(SftpPeerMessages.Message(SftpMessageType.ExtendedReply, request.Id, body.Span));
    }

    private static string? HomeOf(string user) =>
        user switch
        {
            "" or "user" => SftpPeerFiles.Home,
            "root" => "/root",
            _ => null,
        };

    // Of a user, and of the group that has the same number.
    private static string? NameOf(uint id) =>
        id switch
        {
            0 => "root",
            SftpPeerFiles.UserId => "user",
            _ => null,
        };

    private static SftpPeerReply NamesOfIds(SftpPeerRequest request)
    {
        using var users = new WireBuffer();
        using var groups = new WireBuffer();
        using var body = new WireBuffer();
        foreach (uint id in request.UserIds)
        {
            users.WriteText(NameOf(id) ?? "");
        }

        foreach (uint id in request.GroupIds)
        {
            groups.WriteText(NameOf(id) ?? "");
        }

        body.WriteString(users.Span);
        body.WriteString(groups.Span);
        return new SftpPeerReply(SftpPeerMessages.Message(SftpMessageType.ExtendedReply, request.Id, body.Span));
    }

    // The ten letters of `ls -l`.
    private static string LettersOf(SftpFileType type, uint permissions)
    {
        const string All = "rwxrwxrwx";
        Span<char> letters = stackalloc char[1 + All.Length];
        letters[0] = type switch
        {
            SftpFileType.Directory => 'd',
            SftpFileType.SymbolicLink => 'l',
            _ => '-',
        };
        for (int i = 0; i < All.Length; i++)
        {
            letters[1 + i] = (permissions & (0x100u >> i)) == 0 ? '-' : All[i];
        }

        // Set-user-id, set-group-id and the sticky bit stand where the right to execute does.
        Mark(letters, 3, (permissions & 0x800) != 0, 's');
        Mark(letters, 6, (permissions & 0x400) != 0, 's');
        Mark(letters, 9, (permissions & 0x200) != 0, 't');
        return new string(letters);

        static void Mark(Span<char> letters, int at, bool isSet, char letter)
        {
            if (isSet)
            {
                letters[at] = letters[at] == 'x' ? letter : char.ToUpperInvariant(letter);
            }
        }
    }

    private bool Has(SftpServerHabits habit) => options.Habits.HasFlag(habit);

    private SftpPeerReply Status(SftpPeerRequest request, SftpPeerErrno error) =>
        error == SftpPeerErrno.Exists && Has(SftpServerHabits.CodesAboveEight)
            ? Status(request, SftpError.FileAlreadyExists, "File already exists")
            : Status(request, CodeOf(error));

    private SftpPeerReply Greet() =>
        new(
            SftpPeerMessages.Version(
                3,
                [
                    .. Known
                        .Where(known => options.Extensions.HasFlag(known.Extension))
                        .Select(static known => (known.Name, known.Version)),
                ]
            )
        );

    // What a handle of OPEN stands for. Null for one of OPENDIR.
    private SftpPeerNode? OpenFile(uint? handle) => Handles.Find(handle)?.Node;

    private uint WithoutUmask(uint permissions) => permissions & ~(uint)options.Umask;

    private SftpAttributes Shown(SftpAttributes attributes) =>
        Has(SftpServerHabits.NoPermissions) ? attributes with { Type = SftpFileType.Unknown, Permissions = null } : attributes;

    private SftpPeerReply Describe(SftpPeerRequest request, SftpPeerNode node) =>
        new(SftpPeerMessages.Attributes(request.Id, Shown(files.Stat(node))));

    private SftpPeerReply Stat(SftpPeerRequest request, bool follows)
    {
        SftpPeerErrno error = files.Stat(request.Path!, follows, out SftpPeerNode? node);
        return node is null ? Status(request, error) : Describe(request, node);
    }

    private SftpPeerReply Open(SftpPeerRequest request)
    {
        if (Handles.Count >= SftpServerPeerHandles.Most)
        {
            return Status(request, SftpError.Failure);
        }

        uint permissions = Has(SftpServerHabits.IgnoresPermissions)
            ? FilePermissions
            : request.Changes.Permissions ?? FilePermissions;
        SftpPeerErrno error = files.Open(request.Path!, request.Flags, WithoutUmask(permissions), Now, out SftpPeerNode? node);
        return node is null
            ? Status(request, error)
            : Give(request, new SftpServerPeerHandle(request.Path!, node, request.Flags));
    }

    private SftpPeerReply Give(SftpPeerRequest request, SftpServerPeerHandle handle) =>
        new(SftpPeerMessages.Handle(request.Id, Handles.Add(handle)));

    private SftpPeerReply Read(SftpPeerRequest request)
    {
        const int DataStart = SftpPeerMessages.HeaderLength + sizeof(uint);
        if (Handles.Find(request.Handle) is not { Node: { } node } handle)
        {
            return Status(request, SftpError.Failure);
        }

        if (request.Offset < 0)
        {
            return Status(request, SftpPeerErrno.Invalid);
        }

        int length = Math.Min(request.Length, Has(SftpServerHabits.ShortAnswers) ? ShortLength : MaxLength);
        if (length > 0 && !handle.Reads)
        {
            return Status(request, SftpPeerErrno.BadDescriptor);
        }

        byte[] message = ArrayPool<byte>.Shared.Rent(DataStart + length);
        int count = length == 0 ? 0 : files.Read(node, request.Offset, message.AsSpan(DataStart, length));
        if (count < 0 || (count == 0 && length > 0))
        {
            ArrayPool<byte>.Shared.Return(message);
            return count < 0 ? Status(request, SftpPeerErrno.IsDirectory) : Status(request, SftpError.EndOfFile);
        }

        SftpPeerMessages.WriteHeader(message.AsSpan(0, DataStart + count), SftpMessageType.Data, request.Id);
        BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(SftpPeerMessages.HeaderLength), (uint)count);
        return new SftpPeerReply(message, DataStart + count, IsRented: true);
    }

    // Where a write through this handle goes. Null: behind the end.
    private long? PlaceOf(SftpServerPeerHandle handle, long offset) =>
        handle.Appends && !Has(SftpServerHabits.IgnoresAppend) ? null : offset;

    private SftpPeerReply Write(SftpPeerRequest request)
    {
        if (Handles.Find(request.Handle) is not { Node: { } node } handle)
        {
            return Status(request, SftpError.Failure);
        }

        long? place = PlaceOf(handle, request.Offset);
        if (place < 0)
        {
            return Status(request, SftpPeerErrno.Invalid);
        }

        return handle.Writes
            ? Store(request, node, place, request.Data) ?? Status(request, SftpPeerErrno.None)
            : Status(request, SftpPeerErrno.BadDescriptor);
    }

    // Null when the bytes are stored, else why they are not.
    private SftpPeerReply? Store(SftpPeerRequest request, SftpPeerNode node, long? place, ReadOnlySpan<byte> data)
    {
        if (options.KeepsNothing)
        {
            long start = place ?? files.Stat(node).Length ?? 0;
            if (!SftpPeerFiles.IsPattern(start, data))
            {
                string message = string.Create(
                    CultureInfo.InvariantCulture,
                    $"The {data.Length} bytes for {start} are not the pattern's"
                );
                return Status(request, SftpError.Failure, message);
            }
        }

        SftpPeerErrno error = files.Write(node, place, data, Now, isPattern: options.KeepsNothing);
        return error == SftpPeerErrno.None ? null : Status(request, error);
    }

    // SETSTAT and lsetstat.
    private SftpPeerReply SetStat(SftpPeerRequest request, bool follows)
    {
        SftpPeerErrno error = files.Stat(request.Path!, follows, out SftpPeerNode? node);
        if (node is not null)
        {
            return Status(request, Change(node, request.Changes, canTruncate: null));
        }

        // Each call looks the path up for itself, so it takes one to notice that it is not there.
        return Status(request, request.Changes == default ? SftpPeerErrno.None : error);
    }

    private SftpPeerReply SetStat(SftpPeerRequest request) =>
        Handles.Find(request.Handle) is { Node: { } node } handle
            ? Status(request, Change(node, request.Changes, handle.Writes))
            : Status(request, SftpError.Failure);

    // Does all that is asked, and answers with the last failure. `canTruncate`: whether the handle was opened to write; null
    // without one, where the permissions decide.
    private SftpPeerErrno Change(SftpPeerNode node, SftpPeerChanges changes, bool? canTruncate)
    {
        SftpPeerErrno last = SftpPeerErrno.None;
        if (changes.Size is { } size)
        {
            Note(canTruncate == false ? SftpPeerErrno.Invalid : files.Truncate(node, size, Now, asks: canTruncate is null));
        }

        if (changes.Permissions is { } permissions)
        {
            Note(files.ChangeMode(node, permissions));
        }

        if (changes.Times is { } times)
        {
            Note(files.ChangeTimes(node, times.Access, times.Write));
        }

        if (changes.Owner is { } owner)
        {
            Note(files.ChangeOwner(node, owner.User, owner.Group));
        }

        return last;

        void Note(SftpPeerErrno error) => last = error == SftpPeerErrno.None ? last : error;
    }

    private SftpPeerReply OpenDirectory(SftpPeerRequest request)
    {
        if (Handles.Count >= SftpServerPeerHandles.Most)
        {
            return Status(request, SftpError.Failure);
        }

        SftpPeerErrno error = files.OpenDirectory(request.Path!, out string[]? names);
        return names is null ? Status(request, error) : Give(request, new SftpServerPeerHandle(request.Path!, names));
    }

    private SftpPeerReply ReadDirectory(SftpPeerRequest request)
    {
        if (Handles.Find(request.Handle) is not { Node: null } directory)
        {
            return Status(request, SftpError.Failure);
        }

        List<SftpPeerName> names = [];
        string start = directory.Path == "/" ? "/" : directory.Path + "/";
        while (names.Count < NamesInAnswer && directory.TakeName() is { } name)
        {
            // What was taken away meanwhile is left out.
            _ = files.Stat(start + name, follows: false, out SftpPeerNode? node);
            if (node is not null)
            {
                SftpAttributes attributes = files.Stat(node);
                names.Add(new SftpPeerName(name, Shown(attributes), LongName(name, attributes, files.CountLinks(node))));
            }
        }

        return names.Count == 0
            ? Status(request, SftpError.EndOfFile)
            : new SftpPeerReply(SftpPeerMessages.Names(request.Id, [.. names]));
    }

    // As `ls -l` has it, in UTC: with the hour for the last half year, else with the year.
    private string LongName(string name, SftpAttributes attributes, int links)
    {
        DateTimeOffset time = attributes.LastWriteTime ?? default;
        TimeSpan age = options.Time.GetUtcNow() - time;
        bool isRecent = age >= TimeSpan.Zero && age < TimeSpan.FromDays(182.5);
        string month = time.ToString("MMM", CultureInfo.InvariantCulture);
        string end = time.ToString(isRecent ? "HH:mm" : " yyyy", CultureInfo.InvariantCulture);
        string letters = LettersOf(attributes.Type, (uint)(attributes.Permissions ?? default));
        string user = Owner(attributes.UserId);
        string group = Owner(attributes.GroupId);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{letters}  {links, 3} {user, -8} {group, -8} {attributes.Length, 8} {month} {time.Day, 2} {end} {name}"
        );

        static string Owner(uint? id) => NameOf(id ?? 0) ?? (id ?? 0).ToString(CultureInfo.InvariantCulture);
    }

    private SftpPeerErrno MakeDirectory(SftpPeerRequest request)
    {
        uint permissions = Has(SftpServerHabits.IgnoresPermissions)
            ? DirectoryPermissions
            : request.Changes.Permissions ?? DirectoryPermissions;
        return files.MakeDirectory(request.Path!, WithoutUmask(permissions & DirectoryMask), Now);
    }

    private SftpPeerReply RealPath(SftpPeerRequest request, string path)
    {
        SftpPeerErrno error = files.RealPath(path, out string? resolved);
        return resolved is null ? Status(request, error) : Name(request, resolved);
    }

    // `~` and `~user` at the start are a home directory.
    private SftpPeerReply ExpandPath(SftpPeerRequest request)
    {
        string path = request.Path!;
        if (!path.StartsWith('~'))
        {
            return RealPath(request, path);
        }

        int slash = path.IndexOf('/');
        int end = slash < 0 ? path.Length : slash;
        return HomeOf(path[1..end]) is { } home
            ? RealPath(request, home + path[end..])
            : Status(request, SftpError.NoSuchFile, "no such user");
    }

    private SftpPeerReply ReadLink(SftpPeerRequest request)
    {
        SftpPeerErrno error = files.ReadLink(request.Path!, out string? target);
        return target is null ? Status(request, error) : Name(request, target);
    }

    // The two paths in the order of the message.
    private SftpPeerErrno MakeLink(string first, string second) =>
        Has(SftpServerHabits.DraftSymlinkOrder)
            ? files.MakeLink(target: second, path: first, Now)
            : files.MakeLink(target: first, path: second, Now);

    // A file gets the new name before it loses the old one, and that fails for a name that is taken. Anything else is renamed
    // when nothing answers to the new name, which a link that leads nowhere does not.
    private SftpPeerErrno Rename(string path, string newPath)
    {
        if (Has(SftpServerHabits.RenameReplaces))
        {
            return files.Rename(path, newPath, Now);
        }

        SftpPeerErrno error = files.Stat(path, follows: false, out SftpPeerNode? node);
        if (node is null)
        {
            return error;
        }

        if (node.Content is null)
        {
            return files.Stat(newPath, follows: true, out _) == SftpPeerErrno.None
                ? SftpPeerErrno.Exists
                : files.Rename(path, newPath, Now);
        }

        error = files.Link(path, newPath, Now);
        if (error != SftpPeerErrno.None)
        {
            return error;
        }

        error = files.Unlink(path, Now);
        if (error != SftpPeerErrno.None)
        {
            _ = files.Unlink(newPath, Now);
        }

        return error;
    }

    // A length of 0 copies to the end. Any other one that finds the end too soon is refused with EndOfFile, behind what was
    // copied.
    private SftpPeerReply Copy(SftpPeerRequest request)
    {
        SftpServerPeerHandle? from = Handles.Find(request.Handle);
        SftpServerPeerHandle? to = Handles.Find(request.TargetHandle);
        if (from is not { Node: { } source } || to is not { Node: { } target })
        {
            return Status(request, SftpPeerErrno.BadDescriptor);
        }

        if (source == target || from.Path == to.Path)
        {
            return Status(request, SftpError.Failure);
        }

        long? place = PlaceOf(to, request.TargetOffset);
        if (request.Offset < 0 || place < 0)
        {
            return Status(request, SftpPeerErrno.Invalid);
        }

        bool endsWell = request.CopyLength == 0 || Has(SftpServerHabits.CopyDataNeverEnds);
        ulong left = request.CopyLength == 0 ? ulong.MaxValue : request.CopyLength;
        long offset = request.Offset;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(CopyLength);
        try
        {
            while (left > 0)
            {
                int length = (int)Math.Min(left, CopyLength);
                left -= (ulong)length;
                if (!from.Reads)
                {
                    return Status(request, SftpPeerErrno.BadDescriptor);
                }

                int count = files.Read(source, offset, buffer.AsSpan(0, length));
                if (count < 0)
                {
                    return Status(request, SftpPeerErrno.IsDirectory);
                }

                if (count == 0)
                {
                    return Status(request, endsWell ? SftpError.None : SftpError.EndOfFile);
                }

                if (!to.Writes)
                {
                    return Status(request, SftpPeerErrno.BadDescriptor);
                }

                if (Store(request, target, place, buffer.AsSpan(0, count)) is { } refusal)
                {
                    return refusal;
                }

                offset += count;
                place += count;
            }

            return Status(request, SftpPeerErrno.None);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
