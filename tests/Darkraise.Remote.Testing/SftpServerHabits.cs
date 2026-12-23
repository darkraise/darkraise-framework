using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Testing;

// What servers in use do otherwise than OpenSSH's sftp-server.
[Flags]
[Experimental("DRREMOTE001")]
internal enum SftpServerHabits
{
    None = 0,

    // Every request but a CLOSE runs ahead of the WRITEs that are open, and those run in any order. The answers still leave in
    // the order of the requests (Go's pkg/sftp, and SFTPGo on it).
    WritesInParallel = 1,

    // A WRITE goes to its offset, whatever the flags of the OPEN say (Go's pkg/sftp).
    IgnoresAppend = 2,

    // A RENAME takes the place of what is there (SFTPGo, and Go's pkg/sftp up to 1.13.10).
    RenameReplaces = 4,

    // A copy-data that reaches or starts behind the end has succeeded, each time (ProFTPD, AsyncSSH).
    CopyDataNeverEnds = 8,

    // 11 for what exists, which version 3 does not have (Apache MINA).
    CodesAboveEight = 16,

    // A READ brings 64 KiB at the most.
    ShortAnswers = 32,

    // SYMLINK is read as link, target, the order of the draft (AsyncSSH, libssh, ssh2js).
    DraftSymlinkOrder = 64,

    // Later answers leave ahead of earlier ones.
    AnswersOvertake = 128,

    // ATTRS come without permissions, so nothing says what it is.
    NoPermissions = 256,

    // The bits of OPEN and MKDIR are passed over (Go's pkg/sftp).
    IgnoresPermissions = 512,
}
