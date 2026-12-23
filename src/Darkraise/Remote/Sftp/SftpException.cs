using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp;

/// <summary>
/// The SFTP server refused a request, or a request cannot be made of this server or of this file. It concerns the one call: the
/// client and the connection go on. It is never transient.
/// </summary>
/// <remarks>
/// <see cref="Reason"/> says what kind of refusal it is. Servers say <see cref="SftpError.Failure"/> to much that has a number
/// of its own in later versions of the protocol, so a program that has to know why asks for the file's attributes.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SftpException : RemoteException
{
    // `serverMessage` comes escaped, and `path` as it was sent.
    internal SftpException(string message, SftpError reason, string? path, RemoteEndpoint? endpoint, string serverMessage = "")
        : base(message, isTransient: false, endpoint)
    {
        Reason = reason;
        Path = path;
        ServerMessage = serverMessage;
    }

    /// <summary>
    /// What kind of refusal it is. A number that the server sent and <see cref="SftpError"/> has no name for is kept.
    /// </summary>
    public SftpError Reason { get; }

    /// <summary>
    /// The path that was refused, or null when the request named none. In an upload and a copy it can be that of the unfinished
    /// file beside the target, and in a download the local one, when a file is there that is not to be replaced. It is untrusted
    /// text when it was made from a name that the server listed: escape it with <see cref="RemoteText"/> before it is shown or
    /// logged. In <see cref="Exception.Message"/> it is escaped.
    /// </summary>
    public string? Path { get; }

    /// <summary>
    /// What the server said about it, with control characters escaped and cut behind 256 characters. An empty string when it
    /// said nothing, or when no server was asked.
    /// </summary>
    public string ServerMessage { get; }
}
