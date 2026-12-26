using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp;

/// <summary>
/// What an SFTP server can do beyond version 3 of the protocol. An up-to-date OpenSSH server has all of it, other servers
/// have some.
/// </summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
[Experimental("DRREMOTE001")]
[Flags]
public enum SftpExtensions
{
    /// <summary>Nothing beyond the protocol.</summary>
    None = 0,

    /// <summary><c>posix-rename@openssh.com</c>: a rename that replaces what has the new name, in one step.</summary>
    PosixRename = 1,

    /// <summary><c>statvfs@openssh.com</c>: the size and the free space of the file system that holds a path.</summary>
    StatVfs = 2,

    /// <summary><c>fstatvfs@openssh.com</c>: the same for an open file.</summary>
    FStatVfs = 4,

    /// <summary><c>hardlink@openssh.com</c>: a second name for a file.</summary>
    HardLink = 8,

    /// <summary><c>fsync@openssh.com</c>: what was written to an open file reaches the disk before the answer comes.</summary>
    FSync = 16,

    /// <summary><c>lsetstat@openssh.com</c>: the attributes of a link itself are set and not those of what it leads to.</summary>
    LSetStat = 32,

    /// <summary><c>limits@openssh.com</c>: the server says how much it takes and gives at a time.</summary>
    Limits = 64,

    /// <summary><c>expand-path@openssh.com</c>: a path that starts with <c>~</c> or <c>~user</c> is made absolute.</summary>
    ExpandPath = 128,

    /// <summary><c>copy-data</c>: bytes go from one open file to another without crossing the network.</summary>
    CopyData = 256,

    /// <summary><c>home-directory</c>: the home directory of a user.</summary>
    HomeDirectory = 512,

    /// <summary><c>users-groups-by-id@openssh.com</c>: the names that belong to the numbers of users and groups.</summary>
    UsersGroupsById = 1024,
}
