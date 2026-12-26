using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp;

/// <summary>Why the transfer of a tree left an entry out, or what is wrong with one that it transferred.</summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
[Experimental("DRREMOTE001")]
public enum SftpProblemKind
{
    /// <summary>The server or the local system refused the entry. <see cref="SftpTransferProblem.Failure"/> says why.</summary>
    Failed,

    /// <summary>Something has that name already, and <see cref="SftpTransferOptions.Overwrite"/> is false.</summary>
    Exists,

    /// <summary>It is a symbolic link, and <see cref="SftpTransferOptions.FollowLinks"/> is false.</summary>
    LinkSkipped,

    /// <summary>It is a link that leads back to a directory it lies in, or that holds what such a one does.</summary>
    LinkLoop,

    /// <summary>A directory is needed there, but the local folder has a link of that name, which is not entered.</summary>
    LocalLink,

    /// <summary>It is neither a file, nor a directory, nor a link: a device, a pipe or a socket.</summary>
    NotRegular,

    /// <summary>The other side cannot hold the name, or it is one that would lead out of the target folder.</summary>
    NameRefused,

    /// <summary>
    /// The other side takes the name for that of an earlier entry of the same directory, or for that of another file that was in
    /// the local folder. Nothing was replaced.
    /// </summary>
    NameCollision,

    /// <summary>
    /// The directory lies deeper than <see cref="RemoteLimits.MaxDirectoryDepth"/>, or is a link inside eight others that were
    /// followed. Nothing in it was transferred.
    /// </summary>
    TooDeep,

    /// <summary>The file changed while it was read. It was transferred, but may mix the two contents.</summary>
    SourceChanged,

    /// <summary>The entry was transferred, but its times or its permissions were refused.</summary>
    AttributesRefused,
}
