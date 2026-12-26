using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp;

/// <summary>
/// A file on the server was being replaced in several steps, and the call stopped between two of them. Neither content is lost:
/// the properties say under which names the two are. <see cref="Exception.InnerException"/> is the cause.
/// </summary>
/// <remarks>
/// <para>
/// Only a server that cannot replace a file in one step meets it, in <see cref="SftpClient.RenameAsync"/>, an upload or a copy.
/// When the answer to a request was lost, nobody knows whether the server has carried it out, so a content can also be at
/// <see cref="Path"/> in place of the name that is given for it: look there too before you move anything.
/// </para>
/// <para>
/// With <see cref="RemoteException.IsTransient"/> the same call may be made again, and loses neither content. What lies at
/// <see cref="OldContentPath"/> stays there. An upload or a copy sends the new content once more. A renaming that the server had
/// carried out finds nothing to rename, and ends with <see cref="SftpError.NoSuchFile"/> while the file has its new name.
/// </para>
/// <para>
/// The paths are untrusted text when a server chose a name in them: escape them with <see cref="RemoteText"/> before they are
/// shown or logged. In <see cref="Exception.Message"/> they are escaped.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SftpReplaceException : RemoteException
{
    // The paths come as they were sent.
    internal SftpReplaceException(
        string message,
        string path,
        string oldContentPath,
        string? newContentPath,
        bool isTransient,
        RemoteEndpoint? endpoint,
        Exception cause
    )
        : base(message, isTransient, endpoint, cause)
    {
        Path = path;
        OldContentPath = oldContentPath;
        NewContentPath = newContentPath;
    }

    /// <summary>The file that was to be replaced.</summary>
    public string Path { get; }

    /// <summary>
    /// The name beside <see cref="Path"/> that the old file was given, <c>&lt;name&gt;.&lt;16 hex digits&gt;.old</c>. When nothing
    /// is there, the old file is still at <see cref="Path"/> or is there again; or, when <see cref="NewContentPath"/> is null, it
    /// was deleted, as it was to be.
    /// </summary>
    public string OldContentPath { get; }

    /// <summary>
    /// Where the new content is, or null once it is at <see cref="Path"/>. In an upload and a copy it is the unfinished file
    /// beside the target, which is whole by then, and in a renaming the file that was to get the name. When nothing is there, the
    /// new content is at <see cref="Path"/>, or, when both were names of one file, where the old one is.
    /// </summary>
    public string? NewContentPath { get; }
}
