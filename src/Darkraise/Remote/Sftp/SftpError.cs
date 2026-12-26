using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp;

/// <summary>
/// Why an SFTP server refused something. The numbers are those of the protocol. A server can send another one, which is kept
/// as it is and has no name here.
/// </summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
[Experimental("DRREMOTE001")]
public enum SftpError
{
    /// <summary>No refusal.</summary>
    None = 0,

    /// <summary>There is nothing more to read.</summary>
    EndOfFile = 1,

    /// <summary>
    /// There is no such file or directory. Some servers send 10 when a directory on the way is missing, a number of later versions
    /// of the protocol; that is given as this one too.
    /// </summary>
    NoSuchFile = 2,

    /// <summary>The user may not do this, or the server's administrator has forbidden it for everybody.</summary>
    PermissionDenied = 3,

    /// <summary>
    /// Something else went wrong. This is the most common reason and the least telling: a full disk, a directory that is not
    /// empty and too many open files are all this one.
    /// </summary>
    Failure = 4,

    /// <summary>The server could make no sense of the request, or of the path in it.</summary>
    BadMessage = 5,

    /// <summary>There is no connection. No server should send this.</summary>
    NoConnection = 6,

    /// <summary>The connection is lost. No server should send this.</summary>
    ConnectionLost = 7,

    /// <summary>The server does not know this operation.</summary>
    OperationUnsupported = 8,

    /// <summary>
    /// The name is taken. Version 3 of the protocol, which this module speaks, has no number for this: most servers send
    /// <see cref="Failure"/>, and the client asks what is there and reports this one.
    /// </summary>
    FileAlreadyExists = 11,
}
