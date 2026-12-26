using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp;

/// <summary>One entry of a tree that was left out, or that was transferred with a flaw.</summary>
/// <remarks>
/// The entry can be a directory. With every kind but <see cref="SftpProblemKind.AttributesRefused"/> nothing in it was
/// transferred then, and what lies in it has no problem of its own. Only with <see cref="SftpProblemKind.SourceChanged"/> and
/// <see cref="SftpProblemKind.AttributesRefused"/> is the entry there, and in one case of <see cref="SftpProblemKind.Failed"/>:
/// a <see cref="Failure"/> that is an <see cref="SftpReplaceException"/> is a replacement in several steps that stopped between two
/// of them, and says which file is where.
/// </remarks>
/// <param name="Path">
/// The entry on the side that is read: the remote path in a download, the local one in an upload. A server chose the names in a
/// remote path, and they may be the very reason of the problem, so this is untrusted text: it may hold control characters, and
/// nothing may use it as a local path.
/// </param>
/// <param name="Kind">What the problem is.</param>
/// <exception cref="ArgumentNullException"><paramref name="Path"/> is null.</exception>
[Experimental("DRREMOTE001")]
public sealed record SftpTransferProblem(string Path, SftpProblemKind Kind)
{
    /// <summary>
    /// The entry on the side that is read: the remote path in a download, the local one in an upload. A remote path is untrusted
    /// text, for a server chose its names: it may hold control characters, and nothing may use it as a local path.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public string Path
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value, nameof(Path));
            field = value;
        }
    } = Path ?? throw new ArgumentNullException(nameof(Path));

    /// <summary>
    /// What refused the entry: a <see cref="RemoteException"/> when it was the server, as a rule an <see cref="SftpException"/>, or
    /// the <see cref="SftpReplaceException"/> of a replacement that stopped half way; an <see cref="ArgumentException"/> when the name cannot be used; else the <see cref="IOException"/> or
    /// <see cref="UnauthorizedAccessException"/> of the local system. A <see cref="RemoteException"/> is an
    /// <see cref="IOException"/> too, so test for it first. Null where <see cref="Kind"/> says it all.
    /// </summary>
    /// <remarks>
    /// The message of a <see cref="RemoteException"/> has the names of the server escaped. That of a local failure can hold the
    /// path as it is, and with it those names: escape it with <see cref="RemoteText"/> before you show or log it.
    /// </remarks>
    public Exception? Failure { get; init; }

    /// <summary>The kind and the path, for a log.</summary>
    /// <returns>One line of text. The path in it is escaped.</returns>
    public override string ToString() => $"{Kind}: {RemoteText.Escape(Path)}";
}
