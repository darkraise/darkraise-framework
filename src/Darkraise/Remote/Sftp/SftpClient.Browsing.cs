using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Remote.Sftp;

public sealed partial class SftpClient
{
    // How many READDIR are open at a time. With one alone every hundred names would cost a round trip of waiting.
    private const int ListingsAhead = 2;

    // Of both kinds together in one request.
    private const int MaxOwnersPerRequest = 1_000;

    // What a server may name as somebody's home, which goes back to it in a request.
    private const int MaxHomeLength = 4_096;

    // Who may read, write and enter: 0777. A server may add bits of the other kind, such as the set-group bit that a directory
    // gets from the one it is made in, and those stay.
    private const UnixFileMode AccessBits = (UnixFileMode)0x1FF;

    /// <summary>
    /// Lists one directory, in the order in which the server gives it and without <c>.</c> and <c>..</c>. The entries come as
    /// the server sends them, so a directory of a million files needs no more memory than a small one.
    /// </summary>
    /// <remarks>
    /// The names, <see cref="SftpEntry.Path"/> and <see cref="SftpEntry.LongName"/> are untrusted text: escape them with
    /// <see cref="RemoteText"/> before they are shown or logged. A name that is empty, longer than 1,024 bytes or holds <c>/</c>
    /// or U+0000 is left out, and one warning in the log says how many were. Every other one comes as it is. Leaving the loop
    /// early is fine: it closes the directory on the server.
    /// </remarks>
    /// <param name="path">The directory. A link to one is followed.</param>
    /// <param name="cancellationToken">Cancels the listing, which looks at it before every entry.</param>
    /// <returns>The entries. Each enumeration asks the server anew.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is none that can be sent.</exception>
    /// <exception cref="SftpException">
    /// While enumerating: the server refused to list it. The reason is <see cref="SftpError.NoSuchFile"/> when nothing is there,
    /// and with some servers also when a file is.
    /// </exception>
    /// <exception cref="RemoteProtocolException">
    /// While enumerating: the directory holds more than <see cref="RemoteLimits.MaxDirectoryEntries"/>. That ends this listing
    /// and not the client.
    /// </exception>
    /// <exception cref="RemoteException">While enumerating: the session has ended.</exception>
    /// <exception cref="ObjectDisposedException">While enumerating: the client is disposed.</exception>
    /// <exception cref="OperationCanceledException">While enumerating: the token was cancelled.</exception>
    public IAsyncEnumerable<SftpEntry> EnumerateAsync(string path, CancellationToken cancellationToken = default)
    {
        Require(path);
        return ListAsync(path, cancellationToken);
    }

    /// <summary>
    /// Asks for the absolute path of a path, with links, <c>.</c> and <c>..</c> resolved. <c>.</c> gives the directory in which
    /// relative paths start.
    /// </summary>
    /// <remarks>
    /// Here alone <c>~</c>, <c>~/x</c> and <c>~user/x</c> name home directories. <c>~</c> is the directory the session starts
    /// in, as in OpenSSH's <c>sftp</c>. A file whose own name begins with <c>~</c> is written <c>./~x</c>. OpenSSH also answers
    /// for a path whose last name is not there yet, other servers refuse one.
    /// </remarks>
    /// <param name="path">The path, or one that begins with <c>~</c>.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>
    /// The path as the server gives it. It is untrusted text: escape it with <see cref="RemoteText"/> before it is shown or
    /// logged.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is none that can be sent.</exception>
    /// <exception cref="SftpException">
    /// The server refused. The reason is <see cref="SftpError.NoSuchFile"/> when a part of the path or the user is not there, and
    /// <see cref="SftpError.OperationUnsupported"/> for the home of a named user when the server has neither
    /// <see cref="SftpExtensions.ExpandPath"/> nor <see cref="SftpExtensions.HomeDirectory"/>.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task<string> GetRealPathAsync(string path, CancellationToken cancellationToken = default)
    {
        Require(path);
        return path.StartsWith('~') ? ExpandAsync(path, cancellationToken) : ResolveAsync(path, path, cancellationToken);
    }

    /// <summary>Reads what the server says about a file, a directory or a link.</summary>
    /// <param name="path">The path.</param>
    /// <param name="followLinks">True for what a link leads to, false for the link itself.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The attributes. One that the server did not send is null.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is none that can be sent.</exception>
    /// <exception cref="SftpException">
    /// The server refused. The reason is <see cref="SftpError.NoSuchFile"/> when nothing is there, which is also what a link that
    /// leads nowhere gives when it is followed. <see cref="TryGetAttributesAsync"/> returns null then.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task<SftpAttributes> GetAttributesAsync(
        string path,
        bool followLinks = true,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(path);
        RemoteEndpoint? endpoint = Session.Settings.Endpoint;
        return Session.AskAsync(
            new SftpMessage(followLinks ? SftpMessageType.Stat : SftpMessageType.LStat).Path(path),
            SftpMessageType.Attributes,
            body => SftpAnswers.Attributes(body, endpoint),
            "read the attributes of",
            path,
            cancellationToken
        );
    }

    /// <summary>
    /// Reads what the server says about a file, a directory or a link, when there is one. It is the way to ask whether something
    /// exists.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="followLinks">True for what a link leads to, false for the link itself.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>
    /// The attributes, or null when nothing is there. That includes a link that leads nowhere, when it is followed, and a path
    /// that goes through a file as if it were a directory. An attribute that the server did not send is null.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is none that can be sent.</exception>
    /// <exception cref="SftpException">
    /// The server refused for another reason, such as <see cref="SftpError.PermissionDenied"/>.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task<SftpAttributes?> TryGetAttributesAsync(
        string path,
        bool followLinks = true,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await GetAttributesAsync(path, followLinks, cancellationToken).ConfigureAwait(false);
        }
        catch (SftpException e) when (IsMissing(e))
        {
            return null;
        }
    }

    /// <summary>Creates a directory. The one it goes into has to be there.</summary>
    /// <param name="path">The directory.</param>
    /// <param name="permissions">
    /// Who may use it, or null to leave that to the server. The server takes its umask from these bits, so the directory is never
    /// open to more people than they say, and perhaps to fewer. <see cref="SetPermissionsAsync"/> sets bits exactly.
    /// </param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>
    /// True when it was created, false when a directory, or a link to one, was there already. That one keeps its permissions.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is none that can be sent.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="permissions"/> has bits that are no permission.
    /// </exception>
    /// <exception cref="SftpException">
    /// The server refused. The reason is <see cref="SftpError.FileAlreadyExists"/> when something that is no directory is there,
    /// and as a rule <see cref="SftpError.NoSuchFile"/> when the directory it goes into is missing. When the server gave the new
    /// directory more permissions than it was asked for and refuses to take them back, the directory stays.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task<bool> CreateDirectoryAsync(
        string path,
        UnixFileMode? permissions = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(path);
        SftpAttributes? asked = permissions is null ? null : new SftpAttributes { Permissions = permissions };
        Task made = TellAsync(
            new SftpMessage(SftpMessageType.MkDir).Path(path).Attributes(asked),
            "create the directory",
            path,
            cancellationToken
        );
        // Some servers do not look at the bits of a MKDIR, so what they made is looked at. The question leaves with the request
        // and costs no round trip.
        Task<SftpAttributes?> seen = permissions is null
            ? Task.FromResult<SftpAttributes?>(null)
            : PeekAsync(path, followLinks: false, cancellationToken);
        try
        {
            await Task.WhenAll(made, seen).ConfigureAwait(false);
        }
        catch (SftpException e)
        {
            // The draft has no code for a name that is taken, so whatever reason the server gave, a look decides.
            SftpAttributes? taken = await PeekAsync(path, followLinks: true, cancellationToken).ConfigureAwait(false);
            if (taken is null)
            {
                throw;
            }

            if (!await IsDirectoryAsync(path, taken, cancellationToken).ConfigureAwait(false))
            {
                throw AlreadyExists(path, e.ServerMessage);
            }

            return false;
        }

        // A link is not what was made. Somebody put it there since, and the bits would go to what it leads to.
        if (
            permissions is { } wanted
            && await seen.ConfigureAwait(false) is { Type: not SftpFileType.SymbolicLink, Permissions: { } given }
        )
        {
            UnixFileMode kept = given & (wanted | ~AccessBits);
            if (kept != given)
            {
                await SetPermissionsAsync(path, kept, followLinks: true, cancellationToken).ConfigureAwait(false);
            }
        }

        return true;
    }

    /// <summary>Deletes a file, or a link without what it leads to.</summary>
    /// <param name="path">The file or link.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>True when it was deleted, false when nothing was there.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is none that can be sent.</exception>
    /// <exception cref="SftpException">
    /// The server refused: the user may not delete it, or it is a directory, which <see cref="DeleteDirectoryAsync"/> deletes.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task<bool> DeleteFileAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            await TellAsync(new SftpMessage(SftpMessageType.Remove).Path(path), "delete", path, cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (SftpException e) when (IsMissing(e))
        {
            return false;
        }
    }

    /// <summary>Deletes a directory, which has to be empty.</summary>
    /// <param name="path">The directory.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>True when it was deleted, false when nothing was there.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is none that can be sent.</exception>
    /// <exception cref="SftpException">
    /// The server refused: the directory is not empty, the user may not delete it, or it is no directory. For the first and the
    /// last the reason is <see cref="SftpError.Failure"/> as a rule.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task<bool> DeleteDirectoryAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            await TellAsync(new SftpMessage(SftpMessageType.RmDir).Path(path), "delete the directory", path, cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (SftpException e) when (IsMissing(e))
        {
            // OpenSSH says "no such file" of a file as well, because it is no directory.
            SftpAttributes? found = await TryGetAttributesAsync(path, followLinks: false, cancellationToken)
                .ConfigureAwait(false);
            if (found is null)
            {
                return false;
            }

            if (found.Type == SftpFileType.Directory)
            {
                throw;
            }

            throw new SftpException(
                $"{Quote(path)} is no directory.",
                SftpError.Failure,
                path,
                Session.Settings.Endpoint,
                e.ServerMessage
            );
        }
    }

    /// <summary>
    /// Gives a file, a link or a directory another name. It can move it into another directory of the same file system.
    /// </summary>
    /// <remarks>
    /// <para>
    /// With <paramref name="overwrite"/> a server that has <see cref="SftpExtensions.PosixRename"/> replaces what has the new
    /// name in one step. Without the extension it takes several, and the replacement is not atomic: what has the new name is
    /// moved to a name of its own beside it, <c>&lt;name&gt;.&lt;16 hex digits&gt;.old</c>, the file takes its place, and the
    /// old one is deleted. From the first of these steps on the token no longer counts. A call that stops between two of them
    /// throws an <see cref="SftpReplaceException"/> that names the files that are left, with the cause as its inner exception. The
    /// new content is always under one of these names, and so is the old one until it is deleted.
    /// </para>
    /// <para>
    /// Without <paramref name="overwrite"/> the server is asked first what has the new name, and anything there ends the call.
    /// OpenSSH's server refuses a name that is taken anyway. Others in use replace what has it, so with those a file that
    /// somebody makes between the question and the renaming is lost. A change of case alone, <c>a</c> to <c>A</c>, wants
    /// <paramref name="overwrite"/> where the server's disk does not tell the two apart.
    /// </para>
    /// </remarks>
    /// <param name="path">What is renamed.</param>
    /// <param name="newPath">Its new path, the name included.</param>
    /// <param name="overwrite">
    /// True to replace a file or link that has the new name. A directory is not replaced by a file.
    /// </param>
    /// <param name="cancellationToken">Cancels the call, as long as nothing was moved aside.</param>
    /// <returns>A task that completes when it has the new name.</returns>
    /// <exception cref="ArgumentNullException">A path is null.</exception>
    /// <exception cref="ArgumentException">A path is none that can be sent.</exception>
    /// <exception cref="SftpException">
    /// The server refused, and nothing has changed. The reason is <see cref="SftpError.FileAlreadyExists"/> when the new name is
    /// taken and <paramref name="overwrite"/> is false, and <see cref="SftpError.NoSuchFile"/> when there is nothing to rename or
    /// the directory it goes into is missing.
    /// </exception>
    /// <exception cref="SftpReplaceException">
    /// A replacement in several steps stopped between two of them, because the session has ended or the server refused one.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended, and nothing was moved aside.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task RenameAsync(string path, string newPath, bool overwrite = false, CancellationToken cancellationToken = default) =>
        MoveAsync(path, newPath, overwrite, cancellationToken);

    /// <summary>Gives a file a second name, which is as good as the first: the file goes when both are deleted.</summary>
    /// <param name="path">The new name. Nothing may have it yet.</param>
    /// <param name="existingPath">The file. It has to be on the same file system.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when the file has the name.</returns>
    /// <exception cref="ArgumentNullException">A path is null.</exception>
    /// <exception cref="ArgumentException">A path is none that can be sent.</exception>
    /// <exception cref="SftpException">
    /// The server refused. The reason is <see cref="SftpError.FileAlreadyExists"/> when the name is taken, and
    /// <see cref="SftpError.OperationUnsupported"/> when the server lacks <see cref="SftpExtensions.HardLink"/>, which it is
    /// then not even asked for.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task CreateHardLinkAsync(string path, string existingPath, CancellationToken cancellationToken = default)
    {
        Require(path);
        Require(existingPath);
        if (!Extensions.HasFlag(SftpExtensions.HardLink))
        {
            throw Unsupported($"make {Quote(path)} a second name of {Quote(existingPath)}", path);
        }

        await MakeNameAsync(
                Extended("hardlink@openssh.com").Path(existingPath).Path(path),
                path,
                $"give {Quote(existingPath)} the second name",
                path,
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <summary>Creates a symbolic link.</summary>
    /// <param name="path">The link. Nothing may have this name yet.</param>
    /// <param name="target">
    /// Where the link leads, stored as it is given: a relative one starts in the directory of the link. Nothing has to be there.
    /// </param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when the link is there.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> or <paramref name="target"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="path"/> or <paramref name="target"/> is none that can be sent.
    /// </exception>
    /// <exception cref="SftpException">
    /// The server refused. The reason is <see cref="SftpError.FileAlreadyExists"/> when the name is taken.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task CreateSymbolicLinkAsync(string path, string target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(target);
        var request = new SftpMessage(SftpMessageType.SymLink);
        request = ReadsLinkFirst(Session.Settings.ServerIdentification)
            ? request.Path(path).Path(target)
            : request.Path(target).Path(path);
        await MakeNameAsync(request, path, "create the link", path, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads where a symbolic link leads.</summary>
    /// <param name="path">The link.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>
    /// The target as the link holds it, relative to the link's directory unless it starts with <c>/</c>. Nothing has to be
    /// there. It is untrusted text: escape it with <see cref="RemoteText"/> before it is shown or logged.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is none that can be sent.</exception>
    /// <exception cref="SftpException">
    /// The server refused. The reason is <see cref="SftpError.NoSuchFile"/> when nothing is there. For what is no link OpenSSH
    /// says <see cref="SftpError.BadMessage"/>, other servers <see cref="SftpError.Failure"/>.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task<string> ReadSymbolicLinkAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        return AskNameAsync(new SftpMessage(SftpMessageType.ReadLink).Path(path), "read the link", path, cancellationToken);
    }

    /// <summary>Sets the permissions of a file or directory.</summary>
    /// <param name="path">The file or directory.</param>
    /// <param name="permissions">The permissions it has afterwards. A server without such bits may pass over them.</param>
    /// <param name="followLinks">
    /// True for what a link leads to, false for the link itself, which needs <see cref="SftpExtensions.LSetStat"/>.
    /// </param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when they are set.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is none that can be sent.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="permissions"/> has bits that are no permission.
    /// </exception>
    /// <exception cref="SftpException">
    /// The server refused. The reason is <see cref="SftpError.OperationUnsupported"/> when <paramref name="followLinks"/> is
    /// false and the server lacks the extension.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task SetPermissionsAsync(
        string path,
        UnixFileMode permissions,
        bool followLinks = true,
        CancellationToken cancellationToken = default
    )
    {
        var attributes = new SftpAttributes { Permissions = permissions };
        return SetAttributesAsync(path, attributes, followLinks, "set the permissions of", cancellationToken);
    }

    /// <summary>Changes the owner and the group of a file or directory. As a rule only an administrator may.</summary>
    /// <param name="path">The file or directory.</param>
    /// <param name="userId">The number of the user on the server.</param>
    /// <param name="groupId">The number of the group on the server.</param>
    /// <param name="followLinks">
    /// True for what a link leads to, false for the link itself, which needs <see cref="SftpExtensions.LSetStat"/>.
    /// </param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when they are changed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is none that can be sent.</exception>
    /// <exception cref="SftpException">
    /// The server refused. The reason is <see cref="SftpError.OperationUnsupported"/> when <paramref name="followLinks"/> is
    /// false and the server lacks the extension.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task SetOwnerAsync(
        string path,
        uint userId,
        uint groupId,
        bool followLinks = true,
        CancellationToken cancellationToken = default
    )
    {
        var attributes = new SftpAttributes { UserId = userId, GroupId = groupId };
        return SetAttributesAsync(path, attributes, followLinks, "change the owner of", cancellationToken);
    }

    /// <summary>
    /// Sets the times of a file or directory. The protocol counts whole seconds from 1970 to 7 February 2106: a fraction is cut
    /// off, and a time outside becomes the nearest one inside.
    /// </summary>
    /// <param name="path">The file or directory.</param>
    /// <param name="lastAccessTime">When it was last read.</param>
    /// <param name="lastWriteTime">When its content last changed.</param>
    /// <param name="followLinks">
    /// True for what a link leads to, false for the link itself, which needs <see cref="SftpExtensions.LSetStat"/>.
    /// </param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when they are set.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is none that can be sent.</exception>
    /// <exception cref="SftpException">
    /// The server refused. The reason is <see cref="SftpError.OperationUnsupported"/> when <paramref name="followLinks"/> is
    /// false and the server lacks the extension.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task SetTimesAsync(
        string path,
        DateTimeOffset lastAccessTime,
        DateTimeOffset lastWriteTime,
        bool followLinks = true,
        CancellationToken cancellationToken = default
    )
    {
        var attributes = new SftpAttributes { LastAccessTime = lastAccessTime, LastWriteTime = lastWriteTime };
        return SetAttributesAsync(path, attributes, followLinks, "set the times of", cancellationToken);
    }

    /// <summary>Reads how large the file system is that holds a path, and how much of it is free.</summary>
    /// <param name="path">Any file or directory on it.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>
    /// The figures, or null when the server cannot give any, because it lacks <see cref="SftpExtensions.StatVfs"/>, and when
    /// nothing is at <paramref name="path"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is none that can be sent.</exception>
    /// <exception cref="SftpException">The server refused for another reason.</exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task<SftpVolume?> TryGetVolumeAsync(string path, CancellationToken cancellationToken = default)
    {
        Require(path);
        if (!Extensions.HasFlag(SftpExtensions.StatVfs))
        {
            return null;
        }

        try
        {
            RemoteEndpoint? endpoint = Session.Settings.Endpoint;
            return await Session
                .AskAsync(
                    Extended("statvfs@openssh.com").Path(path),
                    SftpMessageType.ExtendedReply,
                    body => SftpAnswers.Volume(body, endpoint),
                    "describe the file system of",
                    path,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (SftpException e) when (IsMissing(e) || e.Reason == SftpError.OperationUnsupported)
        {
            return null;
        }
    }

    /// <summary>Asks for a user's home directory.</summary>
    /// <param name="userName">The user's name on the server, or null for the user who is logged in.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>
    /// The absolute path, or null when the server knows no such user or directory, and when it cannot say: for a named user it
    /// needs <see cref="SftpExtensions.ExpandPath"/> or <see cref="SftpExtensions.HomeDirectory"/>. The path is untrusted text:
    /// escape it with <see cref="RemoteText"/> before it is shown or logged.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="userName"/> is empty, holds <c>/</c>, or is none that can be sent.
    /// </exception>
    /// <exception cref="SftpException">The server refused for another reason.</exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task<string?> TryGetHomeDirectoryAsync(string? userName = null, CancellationToken cancellationToken = default)
    {
        if (userName is not null)
        {
            Require(userName);
            if (userName.Contains('/'))
            {
                throw new ArgumentException("A user's name does not hold a slash.", nameof(userName));
            }
        }

        try
        {
            return await ExpandAsync($"~{userName}", cancellationToken).ConfigureAwait(false);
        }
        catch (SftpException e) when (IsMissing(e) || e.Reason == SftpError.OperationUnsupported)
        {
            return null;
        }
    }

    /// <summary>
    /// Asks for the names behind numbers of users and groups, such as those in <see cref="SftpAttributes.UserId"/> and
    /// <see cref="SftpAttributes.GroupId"/>.
    /// </summary>
    /// <param name="userIds">The numbers of users. One that occurs twice is asked for once.</param>
    /// <param name="groupIds">The numbers of groups.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>
    /// The names, or null when the server cannot say, because it lacks <see cref="SftpExtensions.UsersGroupsById"/>. A number
    /// that the server has no name for is not among them. The names are untrusted text: escape them with
    /// <see cref="RemoteText"/> before they are shown or logged.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="userIds"/> or <paramref name="groupIds"/> is null.
    /// </exception>
    /// <exception cref="SftpException">The server refused.</exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task<SftpOwnerNames?> TryGetOwnerNamesAsync(
        IReadOnlyCollection<uint> userIds,
        IReadOnlyCollection<uint> groupIds,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(userIds);
        ArgumentNullException.ThrowIfNull(groupIds);
        if (!Extensions.HasFlag(SftpExtensions.UsersGroupsById))
        {
            return null;
        }

        uint[] users = [.. userIds.Distinct()];
        uint[] groups = [.. groupIds.Distinct()];
        var userNames = new Dictionary<uint, string>(users.Length);
        var groupNames = new Dictionary<uint, string>(groups.Length);
        RemoteEndpoint? endpoint = Session.Settings.Endpoint;
        int user = 0;
        int group = 0;
        while (user < users.Length || group < groups.Length)
        {
            int userCount = Math.Min(users.Length - user, MaxOwnersPerRequest);
            int groupCount = Math.Min(groups.Length - group, MaxOwnersPerRequest - userCount);
            SftpMessage request = Extended("users-groups-by-id@openssh.com")
                .Bytes(Pack(users.AsSpan(user, userCount)))
                .Bytes(Pack(groups.AsSpan(group, groupCount)));
            (string[] Users, string[] Groups) names;
            try
            {
                names = await Session
                    .AskAsync(
                        request,
                        SftpMessageType.ExtendedReply,
                        body => SftpAnswers.Owners(body, userCount, groupCount, endpoint),
                        "name the owners of files",
                        path: null,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }
            catch (SftpException e) when (e.Reason == SftpError.OperationUnsupported)
            {
                return null;
            }

            AddNames(userNames, users.AsSpan(user, userCount), names.Users);
            AddNames(groupNames, groups.AsSpan(group, groupCount), names.Groups);
            user += userCount;
            group += groupCount;
        }

        return new SftpOwnerNames { Users = userNames, Groups = groupNames };
    }

    private async IAsyncEnumerable<SftpEntry> ListAsync(string path, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        SftpHandle directory = await OpenDirectoryAsync(path, cancellationToken).ConfigureAwait(false);
        var asked = new Queue<SftpCall>(ListingsAhead);
        var refused = new SftpRefusedNames();
        var entries = new List<SftpEntry>();
        long count = 0;
        int limit = Session.Settings.Limits.MaxDirectoryEntries;
        try
        {
            await AskAheadAsync(asked, directory, cancellationToken).ConfigureAwait(false);
            while (true)
            {
                // Answers that are there already do not look at the token, and a server may send names without end that are all
                // left out.
                cancellationToken.ThrowIfCancellationRequested();
                // The answers count in the order of the requests, whichever arrives first. The call stays in the queue until its
                // answer was taken, so that a wait that ends otherwise leaves it to the end below.
                SftpReply reply = await asked.Peek().Answer.WaitAsync(cancellationToken).ConfigureAwait(false);
                asked.Dequeue();
                entries.Clear();
                int arrived = ReadEntries(reply, path, entries, refused);
                if (arrived == 0)
                {
                    yield break;
                }

                count += arrived;
                if (count > limit)
                {
                    throw PassedLimit(nameof(RemoteLimits.MaxDirectoryEntries), limit, path);
                }

                // Before the entries are handed on, so that the server works while the caller does.
                await AskAheadAsync(asked, directory, cancellationToken).ConfigureAwait(false);
                foreach (SftpEntry entry in entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    yield return entry;
                }
            }
        }
        finally
        {
            foreach (SftpCall call in asked)
            {
                call.Abandon();
            }

            directory.Leave();
            refused.Log(Session.Settings.Logger, path);
        }
    }

    private async Task AskAheadAsync(Queue<SftpCall> asked, SftpHandle directory, CancellationToken cancellationToken)
    {
        while (asked.Count < ListingsAhead)
        {
            await Session.TakePlaceAsync(cancellationToken).ConfigureAwait(false);
            asked.Enqueue(
                Session.Start(new SftpMessage(SftpMessageType.ReadDir).Bytes(directory.Value.Span), SftpMessageType.Name)
            );
        }
    }

    // How many names an answer brought, the ones left out included, and 0 at the end of the directory.
    private int ReadEntries(SftpReply reply, string path, List<SftpEntry> entries, SftpRefusedNames refused)
    {
        using (reply)
        {
            RemoteEndpoint? endpoint = Session.Settings.Endpoint;
            ReadOnlySpan<byte> body = reply.Body.Span;
            try
            {
                if (reply.Type == SftpMessageType.Name)
                {
                    return SftpAnswers.Entries(body, path, entries, refused, endpoint);
                }

                return SftpAnswers.Code(body, endpoint) == SftpError.EndOfFile
                    ? 0
                    : throw SftpAnswers.Refusal(body, "list", path, endpoint);
            }
            catch (RemoteProtocolException e)
            {
                Session.Fail(e);
                throw;
            }
        }
    }

    // A path that begins with "~". The server's own name for a home directory goes first: OpenSSH 9.1 to 9.7 answers the other
    // request with the caller's own directory, whatever the name.
    private async Task<string> ExpandAsync(string path, CancellationToken cancellationToken)
    {
        int end = path.IndexOf('/');
        string rest = end < 0 ? "" : path[end..];
        string user = end < 0 ? path[1..] : path[1..end];
        if (user.Length == 0)
        {
            return await ResolveAsync("." + rest, path, cancellationToken).ConfigureAwait(false);
        }

        if (Extensions.HasFlag(SftpExtensions.ExpandPath))
        {
            try
            {
                return await AskNameAsync(Extended("expand-path@openssh.com").Path(path), "resolve", path, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (SftpException e) when (e.Reason == SftpError.OperationUnsupported)
            {
                // Announced and yet not there: it goes on as with a server that never spoke of it.
            }
        }

        if (!Extensions.HasFlag(SftpExtensions.HomeDirectory))
        {
            throw Unsupported($"say where {Quote(path)} is", path);
        }

        string home;
        try
        {
            home = await AskNameAsync(Extended("home-directory").Path(user), "resolve", path, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SftpException e) when (e.Reason == SftpError.Failure)
        {
            // All that it says of a user it does not know.
            throw new SftpException(
                $"The server knows no user {Quote(user)}.",
                SftpError.NoSuchFile,
                path,
                Session.Settings.Endpoint,
                e.ServerMessage
            );
        }

        // An empty one would make the root of `rest`.
        if (home.Length is 0 or > MaxHomeLength || home.Contains('\0'))
        {
            throw new SftpException(
                $"The server gave no usable home directory for the user {Quote(user)}.",
                SftpError.Failure,
                path,
                Session.Settings.Endpoint
            );
        }

        return await ResolveAsync(home + rest, path, cancellationToken).ConfigureAwait(false);
    }

    // `asked` is what the caller asked about, which a refusal names.
    private Task<string> ResolveAsync(string path, string asked, CancellationToken cancellationToken) =>
        AskNameAsync(new SftpMessage(SftpMessageType.RealPath).Path(path), "resolve", asked, cancellationToken);

    private Task<string> AskNameAsync(SftpMessage request, string operation, string path, CancellationToken cancellationToken)
    {
        RemoteEndpoint? endpoint = Session.Settings.Endpoint;
        return Session.AskAsync(
            request,
            SftpMessageType.Name,
            body => SftpAnswers.Name(body, endpoint),
            operation,
            path,
            cancellationToken
        );
    }

    private async Task<SftpHandle> OpenDirectoryAsync(string path, CancellationToken cancellationToken)
    {
        RemoteEndpoint? endpoint = Session.Settings.Endpoint;
        byte[] value = await Session
            .AskAsync(
                new SftpMessage(SftpMessageType.OpenDir).Path(path),
                SftpMessageType.Handle,
                body => SftpAnswers.Handle(body, endpoint),
                "list",
                path,
                cancellationToken
            )
            .ConfigureAwait(false);
        return new SftpHandle(Session, path, value);
    }

    // A server that sends no permissions does not say what anything is. There only a directory can be opened as one.
    private async Task<bool> IsDirectoryAsync(string path, SftpAttributes attributes, CancellationToken cancellationToken)
    {
        if (attributes.Type != SftpFileType.Unknown)
        {
            return attributes.Type == SftpFileType.Directory;
        }

        try
        {
            SftpHandle directory = await OpenDirectoryAsync(path, cancellationToken).ConfigureAwait(false);
            directory.Leave();
            return true;
        }
        catch (SftpException)
        {
            return false;
        }
    }

    // One group of attributes at a time: OpenSSH sets several one after another and reports only the last failure.
    private async Task SetAttributesAsync(
        string path,
        SftpAttributes attributes,
        bool followLinks,
        string operation,
        CancellationToken cancellationToken
    )
    {
        Require(path);
        if (!followLinks && !Extensions.HasFlag(SftpExtensions.LSetStat))
        {
            throw Unsupported($"{operation} {Quote(path)} without following links", path);
        }

        SftpMessage request = followLinks ? new SftpMessage(SftpMessageType.SetStat) : Extended("lsetstat@openssh.com");
        await TellAsync(request.Path(path).Attributes(attributes), operation, path, cancellationToken).ConfigureAwait(false);
    }

    // SYMLINK carries the target first with OpenSSH, whose order most servers took over, and the link first in the draft. These
    // three read the draft's order from every client that does not call itself OpenSSH.
    private static bool ReadsLinkFirst(string serverIdentification) =>
        serverIdentification.Contains("AsyncSSH", StringComparison.Ordinal)
        || serverIdentification.Contains("libssh", StringComparison.Ordinal)
        || serverIdentification.Contains("ssh2js", StringComparison.Ordinal);

    private static byte[] Pack(ReadOnlySpan<uint> ids)
    {
        byte[] packed = new byte[ids.Length * sizeof(uint)];
        for (int i = 0; i < ids.Length; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(packed.AsSpan(i * sizeof(uint)), ids[i]);
        }

        return packed;
    }

    // An empty name says that the server has none for the number.
    private static void AddNames(Dictionary<uint, string> into, ReadOnlySpan<uint> ids, string[] names)
    {
        for (int i = 0; i < ids.Length; i++)
        {
            if (names[i].Length > 0)
            {
                into.Add(ids[i], names[i]);
            }
        }
    }

    // For a call that sends more than one request, or perhaps none: what no request can carry is refused before the first leaves.
    private static void Require(string path, [CallerArgumentExpression(nameof(path))] string parameter = "")
    {
        ArgumentNullException.ThrowIfNull(path, parameter);
        _ = SftpText.Encode(path, parameter);
    }

    private RemoteProtocolException PassedLimit(string limit, long value, string path)
    {
        RemoteProtocolException breach = RemoteProtocolException.Exceeds(limit, value, Session.Settings.Endpoint);
        SftpLog.LimitPassed(Session.Settings, path, breach);
        return breach;
    }

    private SftpException Unsupported(string operation, string path) =>
        new($"The server cannot {operation}.", SftpError.OperationUnsupported, path, Session.Settings.Endpoint);
}
