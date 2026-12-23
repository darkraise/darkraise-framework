using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Sftp;

namespace Darkraise.Remote.Testing;

// A file, a directory or a link of SftpPeerFiles, whose lock guards it. A file may stand under several names, and one that has
// none left lives on in the handles that hold it. Times are seconds since 1970.
[Experimental("DRREMOTE001")]
internal sealed class SftpPeerNode
{
    // The type in st_mode: 0040000, 0100000 and 0120000 of 0170000.
    public const uint Directory = 0x4000;
    public const uint File = 0x8000;
    public const uint Link = 0xA000;
    private const uint TypeMask = 0xF000;

    // The low twelve bits.
    private const uint PermissionMask = 0xFFF;

    // What a new directory of ext4 has.
    private const int DirectoryLength = 4096;

    public SftpPeerNode(uint type, uint permissions, long time, uint owner = SftpPeerFiles.UserId)
    {
        Mode = type | (permissions & PermissionMask);
        UserId = owner;
        GroupId = owner;
        AccessTime = time;
        WriteTime = time;
        switch (type)
        {
            case Directory:
                Entries = new OrderedDictionary<string, SftpPeerNode>(StringComparer.Ordinal);
                break;
            case File:
                Content = new SftpPeerContent();
                break;
        }
    }

    // st_mode, with the type.
    public uint Mode { get; private set; }

    public uint UserId { get; set; }

    public uint GroupId { get; set; }

    public long AccessTime { get; set; }

    public long WriteTime { get; set; }

    // Under how many names it stands.
    public int NameCount { get; set; }

    // Of a file.
    public SftpPeerContent? Content { get; }

    // Of a directory, in the order they were made.
    public OrderedDictionary<string, SftpPeerNode>? Entries { get; }

    // Of a directory: where `..` leads. Null for the root.
    public SftpPeerNode? Parent { get; set; }

    // Of a link.
    public string? Target { get; init; }

    public uint Permissions
    {
        get => Mode & PermissionMask;
        set => Mode = (Mode & TypeMask) | (value & PermissionMask);
    }

    // st_nlink: a directory counts its own `.` and the `..` of each directory in it.
    public int LinkCount => Entries is null ? NameCount : 2 + Entries.Values.Count(static entry => entry.Entries is not null);

    // What STAT says about it.
    public SftpAttributes ToAttributes() =>
        new()
        {
            Type = (Mode & TypeMask) switch
            {
                Directory => SftpFileType.Directory,
                Link => SftpFileType.SymbolicLink,
                _ => SftpFileType.File,
            },
            Length = Content?.Length ?? (Target is null ? DirectoryLength : SftpPeerText.Encode(Target).Length),
            UserId = UserId,
            GroupId = GroupId,
            Permissions = (UnixFileMode)Permissions,
            LastAccessTime = DateTimeOffset.FromUnixTimeSeconds(AccessTime),
            LastWriteTime = DateTimeOffset.FromUnixTimeSeconds(WriteTime),
        };
}
