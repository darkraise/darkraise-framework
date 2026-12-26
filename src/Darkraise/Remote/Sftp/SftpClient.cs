using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Sftp.Transfers;
using Darkraise.Remote.Ssh;

namespace Darkraise.Remote.Sftp;

/// <summary>
/// The files of a host, reached over an SSH connection: it lists, reads, writes, copies and renames them, one at a time or a
/// whole tree.
/// </summary>
/// <remarks>
/// <para>
/// A client is one SFTP session on a channel of its own. Every member may be called from any thread, beside others. The server
/// answers one session in order, so a listing beside a transfer waits for what the transfer has asked for: an application that
/// shows a directory while files move opens a second client on the same connection.
/// </para>
/// <para>
/// A path is separated by <c>/</c>, whatever system the server runs on, and one that does not start with <c>/</c> starts in the
/// directory that the server gives the user, which is the home directory as a rule. <c>~</c> stands for a home directory in
/// <see cref="GetRealPathAsync"/> alone. A name is bytes to a server. They are read and written as UTF-8, and a byte that is no
/// UTF-8 becomes one unpaired surrogate from U+DC80 to U+DCFF, which stands for that byte on the way back, so that every listed
/// name can be opened, renamed and deleted. A path that is empty, holds U+0000 or another unpaired surrogate, or is longer than
/// the server takes in one message, is refused with an <see cref="ArgumentException"/> before anything is sent.
/// </para>
/// <para>
/// Every name and path that comes from the server is untrusted text: it can hold control characters that drive a terminal, and
/// characters that turn round or hide what stands beside them. Escape it with <see cref="RemoteText"/> before you show or log
/// it, and never make a local path of it unchecked. The messages of the module's own exceptions have it escaped already.
/// </para>
/// <para>
/// What the server refuses is an <see cref="SftpException"/>, whose <see cref="SftpException.Reason"/> and
/// <see cref="SftpException.Path"/> say why and what, and the client goes on. A server that breaks the protocol or passes
/// <see cref="RemoteLimits.MaxSftpMessageLength"/> ends the client with a <see cref="RemoteProtocolException"/>, and never the
/// connection and what else runs on it.
/// </para>
/// <para>
/// A call that is cancelled ends at once and leaves the client as it was. Its request is on the way by then, so the server may
/// carry it out all the same. There is no time limit of the client's own, because a server may work on a request for minutes: a
/// connection that is dead ends by its keep-alive, and for a server that is only slow the token is the way out.
/// </para>
/// <para>
/// The client belongs to whoever opened it, and so does the connection, which disposing the client leaves open.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed partial class SftpClient : IAsyncDisposable
{
    private SftpClient(SftpSession session) => Session = session;

    /// <summary>
    /// What the server can do beyond the protocol itself, as it said when the client was opened. A member that needs an extension
    /// says what it does without it.
    /// </summary>
    public SftpExtensions Extensions => Session.Hello.Extensions;

    /// <summary>
    /// Completes when the client was disposed. When the session ended in any other way, the task faults with the
    /// <see cref="RemoteException"/> that calls get from then on: what ended the connection, a transient
    /// <see cref="RemoteConnectionException"/> when the server closed the session, or a
    /// <see cref="RemoteProtocolException"/> when it broke the protocol. An application that does not wait for it need not look
    /// at it.
    /// </summary>
    public Task Completion => Session.Completion;

    internal SftpSession Session { get; }

    /// <summary>Opens an SFTP session on a connection.</summary>
    /// <param name="connection">
    /// The connection. It stays the caller's, and any number of clients may be open on it at the same time.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels the call, which then closes what it had opened. It has no effect on a client that was returned.
    /// </param>
    /// <returns>The client. The caller disposes it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is null.</exception>
    /// <exception cref="Ssh.Channels.SshChannelException">The server refused the session, or offers no SFTP.</exception>
    /// <exception cref="RemoteProtocolException">
    /// What the server sent is not version 3 of SFTP. The message shows how it begins: the usual cause is a login script of the
    /// user that prints something.
    /// </exception>
    /// <exception cref="RemoteException">
    /// The server ended the session before it had answered, as it does where its program for SFTP is missing, or the connection
    /// has ended.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The connection is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static Task<SftpClient> OpenAsync(SshConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var settings = new SftpSessionSettings(
            connection.Endpoint,
            connection.Info.ServerIdentification,
            connection.Limits,
            connection.Logger,
            connection.Time
        );
        return OpenAsync(OpenLinkAsync, settings, cancellationToken);

        async Task<ISftpLink> OpenLinkAsync(IRemoteByteSink sink, CancellationToken token) =>
            new SshSubsystemLink(await connection.OpenSubsystemAsync("sftp", sink, token).ConfigureAwait(false));
    }

    /// <summary>
    /// Closes the session. It does not wait for the server and never throws, and later calls do nothing. Calls that are under way
    /// and later ones throw <see cref="ObjectDisposedException"/>, and <see cref="Completion"/> completes. Dispose the streams of
    /// the client first: what they have not written yet is lost with it.
    /// </summary>
    /// <returns>A task that is complete.</returns>
    public ValueTask DisposeAsync() => Session.DisposeAsync();

    // Over any link: the seam for tests, which bring a scripted server or the streams of a program.
    internal static async Task<SftpClient> OpenAsync(
        Func<IRemoteByteSink, CancellationToken, Task<ISftpLink>> open,
        SftpSessionSettings settings,
        CancellationToken cancellationToken
    ) => new(await SftpSession.OpenAsync(open, settings, cancellationToken).ConfigureAwait(false));

    // Gives a file or a directory a new name, for renames and as the last step of an upload and of a copy. What it throws is a
    // refusal while nothing has changed, and an SftpReplaceException, which names the files that are left, when a replacement in
    // several steps stopped between two of them.
    internal Task MoveAsync(string path, string newPath, bool overwrite, CancellationToken cancellationToken)
    {
        // Measured with both paths, because the first request may hold only one of them.
        SftpMessage both = new SftpMessage(SftpMessageType.Rename).Path(path).Path(newPath);
        int length = both.Length;
        both.Release();
        if (length > Session.Hello.MaxRequestLength)
        {
            throw new ArgumentException("The two paths are longer than what the server takes in one message.", nameof(newPath));
        }

        return overwrite ? ReplaceAsync(path, newPath, cancellationToken) : TakeFreeNameAsync(path, newPath, cancellationToken);
    }

    // OpenSSH refuses a name that is taken. Other servers in use replace what has it without a word, so with them this look
    // before the request is all the protection there is.
    private async Task TakeFreeNameAsync(string path, string newPath, CancellationToken cancellationToken)
    {
        if (await TryGetAttributesAsync(newPath, followLinks: false, cancellationToken).ConfigureAwait(false) is not null)
        {
            throw AlreadyExists(newPath);
        }

        await MakeNameAsync(
                new SftpMessage(SftpMessageType.Rename).Path(path).Path(newPath),
                newPath,
                NamingOperation(newPath),
                path,
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    private async Task ReplaceAsync(string path, string newPath, CancellationToken cancellationToken)
    {
        if (Extensions.HasFlag(SftpExtensions.PosixRename))
        {
            try
            {
                SftpMessage request = Extended("posix-rename@openssh.com").Path(path).Path(newPath);
                await TellAsync(request, NamingOperation(newPath), path, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (SftpException e) when (e.Reason == SftpError.OperationUnsupported)
            {
                // Announced and yet not there: it goes on as with a server that never spoke of it.
            }
        }

        try
        {
            await RenameOnceAsync(path, newPath, cancellationToken).ConfigureAwait(false);
            return;
        }
        catch (SftpException e) when (MayBeTaken(e))
        {
            SftpAttributes? taken = await PeekAsync(newPath, followLinks: false, cancellationToken).ConfigureAwait(false);
            if (taken is null || await IsDirectoryAsync(newPath, taken, cancellationToken).ConfigureAwait(false))
            {
                throw;
            }
        }

        await ReplaceInStepsAsync(path, newPath, cancellationToken).ConfigureAwait(false);
    }

    // For a server whose RENAME refuses a name that is taken: the old file is moved aside, the other one takes its place, and
    // only then is the old one deleted. To delete it first would cost it where the other one cannot follow, because it is not
    // there, or because both names are the same file. So between any two steps each of the two has a name, and whoever is
    // stopped there is told which.
    private async Task ReplaceInStepsAsync(string path, string newPath, CancellationToken cancellationToken)
    {
        string? directory = SftpPath.GetDirectoryName(newPath);
        string name = SftpPartialName.Random(SftpPath.GetFileName(newPath), "old");
        string aside = directory is null ? name : SftpPath.Combine(directory, name);

        // From the first step on the token no longer counts: nobody could tell a cancelled caller where the old file is.
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await RenameOnceAsync(newPath, aside, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not (SftpException or ArgumentException))
        {
            // A refusal has moved nothing. Neither has a request that the longer name made too long for the server: it was not
            // sent.
            throw Unfinished(path, newPath, aside, $"{Quote(newPath)} or {Quote(aside)}", Quote(path), e);
        }

        try
        {
            await RenameOnceAsync(path, newPath, CancellationToken.None).ConfigureAwait(false);
        }
        catch (SftpException e)
        {
            if (await PutBackAsync(path, newPath, aside, e).ConfigureAwait(false))
            {
                return;
            }

            throw;
        }
        catch (Exception e)
        {
            throw Unfinished(path, newPath, aside, Quote(aside), $"{Quote(path)} or {Quote(newPath)}", e);
        }

        try
        {
            await DeleteFileAsync(aside, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            // To do it all again would find no source, so this is never transient.
            throw new SftpReplaceException(
                $"{Quote(newPath)} was replaced, but the old file could not be deleted. It may still be there as {Quote(aside)}.",
                newPath,
                aside,
                newContentPath: null,
                isTransient: false,
                Session.Settings.Endpoint,
                e
            );
        }
    }

    // Undoes the first step after the second one was refused. True when the call is done all the same, because both names are one
    // file, such as "a" and "./a", or "a" and "A" on a disk without case: then the source had gone aside with the target, was
    // missing, and is there again. For rename(2) there is nothing to do in that case.
    private async Task<bool> PutBackAsync(string path, string newPath, string aside, SftpException refusal)
    {
        string old = $"{Quote(aside)} or {Quote(newPath)}";
        try
        {
            await RenameOnceAsync(aside, newPath, CancellationToken.None).ConfigureAwait(false);
            old = Quote(newPath);
            return IsMissing(refusal)
                && await PeekAsync(path, followLinks: false, CancellationToken.None).ConfigureAwait(false) is not null;
        }
        catch (Exception e)
        {
            // The step back is the one request here whose refusal comes this far, and then the old file has not moved.
            throw Unfinished(path, newPath, aside, e is SftpException ? Quote(aside) : old, Quote(path), e);
        }
    }

    private Task RenameOnceAsync(string path, string newPath, CancellationToken cancellationToken) =>
        TellAsync(
            new SftpMessage(SftpMessageType.Rename).Path(path).Path(newPath),
            NamingOperation(newPath),
            path,
            cancellationToken
        );

    // A request that makes a name. The server says no more than "failure" when something has it already, so an LSTAT behind the
    // refusal tells that apart. It sees a link that leads nowhere, which is in the way as well.
    private async Task MakeNameAsync(
        SftpMessage request,
        string name,
        string operation,
        string path,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await TellAsync(request, operation, path, cancellationToken).ConfigureAwait(false);
        }
        catch (SftpException e) when (MayBeTaken(e))
        {
            if (await PeekAsync(name, followLinks: false, cancellationToken).ConfigureAwait(false) is null)
            {
                throw;
            }

            throw AlreadyExists(name, e.ServerMessage);
        }
    }

    // What has a name, for a question behind another request: null when nothing has it and when the server does not say, for then
    // the answer to that request is all there is.
    private async Task<SftpAttributes?> PeekAsync(string path, bool followLinks, CancellationToken cancellationToken)
    {
        try
        {
            return await GetAttributesAsync(path, followLinks, cancellationToken).ConfigureAwait(false);
        }
        catch (SftpException)
        {
            return null;
        }
    }

    // A request that is answered with a STATUS and nothing else.
    private async Task TellAsync(SftpMessage request, string operation, string? path, CancellationToken cancellationToken) =>
        await Session
            .AskAsync(request, SftpMessageType.Status, static _ => true, operation, path, cancellationToken)
            .ConfigureAwait(false);

    private static SftpMessage Extended(string name) => new SftpMessage(SftpMessageType.Extended).Text(name);

    private static bool IsMissing(SftpException refusal) => refusal.Reason == SftpError.NoSuchFile;

    private static bool MayBeTaken(SftpException refusal) => refusal.Reason is SftpError.Failure or SftpError.FileAlreadyExists;

    private static string NamingOperation(string newPath) => $"give the name {Quote(newPath)} to";

    private static string Quote(string path) => $"\"{RemoteText.Escape(path)}\"";

    private SftpException AlreadyExists(string path, string serverMessage = "") =>
        new(
            $"{Quote(path)} already exists on the server.",
            SftpError.FileAlreadyExists,
            path,
            Session.Settings.Endpoint,
            serverMessage
        );

    // `old` and `replacement` say where the two contents can be, as far as is known at this step.
    private SftpReplaceException Unfinished(
        string path,
        string newPath,
        string aside,
        string old,
        string replacement,
        Exception cause
    ) =>
        new(
            $"{Quote(newPath)} was being replaced when this failed. The old file is {old}, the new one {replacement}.",
            newPath,
            aside,
            path,
            cause is RemoteException { IsTransient: true },
            Session.Settings.Endpoint,
            cause
        );
}
