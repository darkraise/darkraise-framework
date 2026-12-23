using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Testing;

// What a call to the file system fails with, after the errors of Linux. The server makes its codes of them.
[Experimental("DRREMOTE001")]
internal enum SftpPeerErrno
{
    None,

    // ENOENT, ENOTDIR, EBADF, ELOOP: code 2.
    NoEntry,
    NotDirectory,
    BadDescriptor,
    LinkLoop,

    // EPERM, EACCES: code 3.
    NotPermitted,
    NoAccess,

    // ENAMETOOLONG, EINVAL: code 5.
    NameTooLong,
    Invalid,

    // EEXIST, ENOTEMPTY, EISDIR, EBUSY, EFBIG, EOPNOTSUPP: code 4, as everything else.
    Exists,
    NotEmpty,
    IsDirectory,
    Busy,
    TooLarge,
    NotSupported,
}
