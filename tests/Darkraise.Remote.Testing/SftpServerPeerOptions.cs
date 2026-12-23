using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Sftp;

namespace Darkraise.Remote.Testing;

// What a scripted SFTP server is. What is not set makes OpenSSH's.
[Experimental("DRREMOTE001")]
internal sealed class SftpServerPeerOptions
{
    // What it announces. A request for another extension is answered with OperationUnsupported.
    public SftpExtensions Extensions { get; init; } =
        SftpExtensions.PosixRename
        | SftpExtensions.StatVfs
        | SftpExtensions.FStatVfs
        | SftpExtensions.HardLink
        | SftpExtensions.FSync
        | SftpExtensions.LSetStat
        | SftpExtensions.Limits
        | SftpExtensions.ExpandPath
        | SftpExtensions.CopyData
        | SftpExtensions.HomeDirectory
        | SftpExtensions.UsersGroupsById;

    public SftpServerHabits Habits { get; init; }

    // What a new file or directory does not get: 0022.
    public UnixFileMode Umask { get; init; } = UnixFileMode.GroupWrite | UnixFileMode.OtherWrite;

    // The sink is called by a loop of the server's own. Else that happens inside WriteAsync, Send and End, before they return,
    // unless another thread is at it, which then does that work too. WritesInParallel and AnswersOvertake have the loop anyway.
    public bool OwnLoop { get; init; }

    // A WRITE is held against the bytes that AddPattern gives a file at that offset, and refused with Failure when it is not the
    // same. No byte of it is kept: what was written reads as the pattern. For files that are larger than a test's memory.
    public bool KeepsNothing { get; init; }

    // The time that a file, a directory or a link gets when it is made or written.
    public TimeProvider Time { get; init; } = TimeProvider.System;

    // Sees each request when its turn has come, before anything is done about it. Null: the server does what was asked. It runs
    // on the thread that serves, outside every lock, and may call each member of the server. What it throws ends the session.
    public Func<SftpPeerRequest, SftpPeerAnswer?>? Script { get; init; }
}
