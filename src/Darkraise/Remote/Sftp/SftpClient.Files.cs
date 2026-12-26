using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Sftp.Transfers;

namespace Darkraise.Remote.Sftp;

public sealed partial class SftpClient
{
    /// <summary>Copies a file to another path on the server.</summary>
    /// <remarks>
    /// <para>
    /// A server with <see cref="SftpExtensions.CopyData"/> copies by itself. Without it the bytes come to this side and go back,
    /// and nothing of them is stored here.
    /// </para>
    /// <para>
    /// The copy is made as <c>&lt;name&gt;.&lt;16 hex digits&gt;.part</c> beside its target and takes the target's name once it is
    /// whole, so whoever reads the target sees the old content or the new one. A copy that fails or is cancelled deletes that file.
    /// When the session has ended nobody can, and it stays. A file that is replaced leaves the new one its permissions, but not its
    /// owner, its access lists or its other names. A new file gets the permissions of the source, less what the server's umask
    /// takes away.
    /// </para>
    /// <para>
    /// A link at the target is followed, and the file that it leads to is replaced. A server that sends no permissions does not
    /// say that it is a link: there the copy takes its place, and what it led to stays as it was.
    /// </para>
    /// </remarks>
    /// <param name="path">The file. A link to one is followed.</param>
    /// <param name="newPath">The path of the copy. The directory that it is in has to be there.</param>
    /// <param name="overwrite">Whether a file that is there already is replaced.</param>
    /// <param name="progress">Hears how far the copy is, or null. Its path is <paramref name="path"/>.</param>
    /// <param name="cancellationToken">Cancels the copy.</param>
    /// <returns>What was done.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="path"/> or <paramref name="newPath"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="path"/> or <paramref name="newPath"/> is none that can be sent.
    /// </exception>
    /// <exception cref="SftpException">
    /// The server refused, or <paramref name="path"/> or <paramref name="newPath"/> is a directory or anything else that is no
    /// regular file. The reason is <see cref="SftpError.FileAlreadyExists"/> when something is at <paramref name="newPath"/> and
    /// <paramref name="overwrite"/> is false. When only the last step was refused the copy is whole, and the message says under
    /// which name it was kept.
    /// </exception>
    /// <exception cref="SftpReplaceException">
    /// The server has no way to replace a file in one step, and the replacement stopped half way. It names the files that are
    /// left.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task<SftpTransferResult> CopyFileAsync(
        string path,
        string newPath,
        bool overwrite = false,
        IProgress<SftpProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        Require(path);
        Require(newPath);
        var options = new SftpTransferOptions { Overwrite = overwrite };
        SftpTransferContext context = StartTransfer(options, isUpload: true, isStream: false, progress);
        return CopyAsync();

        async Task<SftpTransferResult> CopyAsync() =>
            await SftpCopy.RunAsync(context, path, newPath, cancellationToken).ConfigureAwait(false)
            ?? throw AlreadyExists(newPath);
    }

    /// <summary>Opens a file as a stream.</summary>
    /// <remarks>
    /// <para>
    /// The stream works on the file itself. <see cref="FileMode.Create"/> and <see cref="FileMode.Truncate"/> empty it at once, and
    /// when the connection ends half way it stays half written.
    /// <see cref="UploadFileAsync(Stream, string, SftpTransferOptions?, IProgress{SftpProgress}?, CancellationToken)"/> replaces a
    /// file only once the new one is whole.
    /// </para>
    /// <para>
    /// Nobody looks at what the path leads to before it is opened. A named pipe (FIFO) holds up everything that this client does
    /// until another program opens the other end of the pipe.
    /// </para>
    /// </remarks>
    /// <param name="path">The file. A link to one is followed.</param>
    /// <param name="mode">
    /// Whether the file has to be there, may be there or must not be there, and what becomes of its content.
    /// <see cref="FileMode.Append"/> needs <see cref="FileAccess.Write"/>: see <see cref="SftpFileStream"/> for what two programs
    /// that append to one file have to expect.
    /// </param>
    /// <param name="access">Whether the stream reads, writes or does both.</param>
    /// <param name="cancellationToken">
    /// Cancels the call. The server may have made or emptied the file all the same. It has no effect on a stream that was
    /// returned.
    /// </param>
    /// <returns>The stream. The caller disposes it, before the client.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="path"/> is none that can be sent, <paramref name="mode"/> or <paramref name="access"/> is none of the
    /// values, or the two do not go together: every mode that changes the file needs the right to write.
    /// </exception>
    /// <exception cref="SftpException">
    /// The server refused, or the path leads to a directory. The reason is <see cref="SftpError.NoSuchFile"/> when nothing is
    /// there, <see cref="SftpError.FileAlreadyExists"/> when something is and <paramref name="mode"/> is
    /// <see cref="FileMode.CreateNew"/>, and <see cref="SftpError.OperationUnsupported"/> when the server does not say where the
    /// file ends that is to be appended to.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task<SftpFileStream> OpenFileAsync(
        string path,
        FileMode mode,
        FileAccess access,
        CancellationToken cancellationToken = default
    )
    {
        Require(path);
        return SftpFileStream.OpenAsync(Session, path, mode, access, cancellationToken);
    }

    /// <summary>Opens a file as a stream, when there is one.</summary>
    /// <remarks>
    /// It is the way to open a file that may be missing: to ask first whether it is there costs a round trip, and it can go in
    /// between. A named pipe (FIFO) holds up everything that this client does until another program opens the other end of the
    /// pipe.
    /// </remarks>
    /// <param name="path">The file. A link to one is followed.</param>
    /// <param name="access">Whether the stream reads, writes or does both.</param>
    /// <param name="cancellationToken">Cancels the call. It has no effect on a stream that was returned.</param>
    /// <returns>
    /// The stream, which the caller disposes before the client, or null when nothing is there. That includes a link that leads
    /// nowhere.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="path"/> is none that can be sent, or <paramref name="access"/> is none of the values.
    /// </exception>
    /// <exception cref="SftpException">
    /// The server refused for another reason, such as <see cref="SftpError.PermissionDenied"/>, or the path leads to a directory.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task<SftpFileStream?> TryOpenFileAsync(
        string path,
        FileAccess access = FileAccess.Read,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await OpenFileAsync(path, FileMode.Open, access, cancellationToken).ConfigureAwait(false);
        }
        catch (SftpException e) when (IsMissing(e))
        {
            return null;
        }
    }

    /// <summary>Downloads a file into a local one.</summary>
    /// <remarks>
    /// <para>
    /// The bytes go into <c>&lt;name&gt;.&lt;16 hex digits&gt;.part</c> beside the target, which takes the target's name once it
    /// is whole. So whoever reads the target sees the old content or the new one. A download that fails or is cancelled deletes
    /// that file, or keeps it with <see cref="SftpTransferOptions.Resume"/>. A link at the target is replaced, and not what it
    /// leads to.
    /// </para>
    /// <para>
    /// A file that is there already is replaced, also when it is the newer one, unless
    /// <see cref="SftpTransferOptions.Overwrite"/> is false.
    /// </para>
    /// <para>
    /// The file goes where <paramref name="localPath"/> says and nowhere else, whatever the server calls it. When you make that
    /// path of a name that the server has sent, check the name first: it is untrusted text and may hold <c>..</c>, a drive or the
    /// name of a device. <see cref="DownloadTreeAsync"/> does that by itself.
    /// </para>
    /// <para>
    /// On Unix the new file has the permissions of the one that it replaces. Without one it gets those of the remote file, less
    /// the umask, and is never open to more people while it is written. On Windows it has the access list that its folder gives
    /// it, also when it replaces a file with a list of its own.
    /// </para>
    /// <para>
    /// A file that grows meanwhile, such as a log, arrives up to the end that it has by then, and
    /// <see cref="SftpTransferResult.SourceChanged"/> says so.
    /// </para>
    /// </remarks>
    /// <param name="remotePath">The file on the server. A link to one is followed.</param>
    /// <param name="localPath">The path that the file is to have here. The folder that it is in has to be there.</param>
    /// <param name="options">How the file is transferred, or null for the defaults. They are copied.</param>
    /// <param name="progress">Hears how far the transfer is, or null. Its path is <paramref name="remotePath"/>.</param>
    /// <param name="cancellationToken">Cancels the transfer.</param>
    /// <returns>What was done.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="remotePath"/> or <paramref name="localPath"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="remotePath"/> is none that can be sent, <paramref name="localPath"/> is empty or holds U+0000, or a value
    /// in the options is not allowed. The message starts with its name then.
    /// </exception>
    /// <exception cref="SftpException">
    /// The server refused, or <paramref name="remotePath"/> is a directory or anything else that is no regular file. The reason is
    /// <see cref="SftpError.EndOfFile"/> when the file ended before the length that the server gives it. It is
    /// <see cref="SftpError.FileAlreadyExists"/> when something is at <paramref name="localPath"/> and
    /// <see cref="SftpTransferOptions.Overwrite"/> is false; <see cref="SftpException.Path"/> is then the local path.
    /// </exception>
    /// <exception cref="IOException">
    /// The local file could not be written, or <paramref name="localPath"/> is a directory or a device. When only the last step
    /// failed, as it does on Windows when a program has the target open, the download is whole and the message says under which
    /// name it was kept.
    /// A <see cref="RemoteException"/> is an <see cref="IOException"/> as well: catch it first to tell the server from the local
    /// disk.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// The local file could not be written, or on Windows the one that is there is read-only.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task<SftpTransferResult> DownloadFileAsync(
        string remotePath,
        string localPath,
        SftpTransferOptions? options = null,
        IProgress<SftpProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        Require(remotePath);
        ArgumentException.ThrowIfNullOrEmpty(localPath);
        SftpTransferContext context = StartTransfer(options, isUpload: false, isStream: false, progress);
        string target = Path.GetFullPath(localPath);
        return DownloadAsync();

        async Task<SftpTransferResult> DownloadAsync() =>
            await SftpDownload
                .RunAsync(context, remotePath, listed: null, target, isFree: false, cancellationToken)
                .ConfigureAwait(false)
            ?? throw new SftpException(
                $"{Quote(target)} already exists.",
                SftpError.FileAlreadyExists,
                target,
                Session.Settings.Endpoint
            );
    }

    /// <summary>Downloads a file into a stream.</summary>
    /// <remarks>
    /// The stream is written from its position on, on threads of the thread pool and by one call at a time. It is neither flushed
    /// nor disposed. When the call fails, it holds what had arrived until then.
    /// </remarks>
    /// <param name="remotePath">The file on the server. A link to one is followed.</param>
    /// <param name="destination">The stream, which stays the caller's. What it throws comes out of this call as it is.</param>
    /// <param name="progress">Hears how far the transfer is, or null. Its path is <paramref name="remotePath"/>.</param>
    /// <param name="cancellationToken">Cancels the transfer.</param>
    /// <returns>What was done.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="remotePath"/> or <paramref name="destination"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="remotePath"/> is none that can be sent, or <paramref name="destination"/> cannot be written.
    /// </exception>
    /// <exception cref="SftpException">
    /// The server refused, or <paramref name="remotePath"/> is a directory or anything else that is no regular file. The reason is
    /// <see cref="SftpError.EndOfFile"/> when the file ended before the length that the server gives it.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task<SftpTransferResult> DownloadFileAsync(
        string remotePath,
        Stream destination,
        IProgress<SftpProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        Require(remotePath);
        ArgumentNullException.ThrowIfNull(destination);
        if (!destination.CanWrite)
        {
            throw new ArgumentException("The stream cannot be written.", nameof(destination));
        }

        SftpTransferContext context = StartTransfer(options: null, isUpload: false, isStream: true, progress);
        return SftpDownload.RunAsync(context, remotePath, destination, cancellationToken);
    }

    /// <summary>Uploads a local file.</summary>
    /// <remarks>
    /// <para>
    /// The bytes go into <c>&lt;name&gt;.&lt;16 hex digits&gt;.part</c> beside the target, which takes the target's name once the
    /// server has all of it. So whoever reads the target sees the old content or the new one. An upload that fails or is cancelled
    /// deletes that file, or keeps it with <see cref="SftpTransferOptions.Resume"/>. When the session has ended nobody can delete
    /// it, and it stays.
    /// </para>
    /// <para>
    /// A link at the target is followed, and the file that it leads to is replaced. A server that sends no permissions does not
    /// say that it is a link: there the new file takes its place, and what it led to stays as it was.
    /// </para>
    /// <para>
    /// A file that is there already is replaced, also when it is the newer one, unless
    /// <see cref="SftpTransferOptions.Overwrite"/> is false.
    /// </para>
    /// <para>
    /// The new file has the permissions of the one that it replaces, but not its owner, its access lists or its other names, which
    /// <see cref="SftpTransferOptions.InPlace"/> keeps. Without one it gets those of the local file, less what the server's umask
    /// takes away, and is never open to more people while it is written. Windows has no such permissions, so from there the server
    /// decides about a new file.
    /// </para>
    /// <para>
    /// A server without <see cref="SftpExtensions.PosixRename"/> may have no way to replace a file in one step. Then the old one is
    /// moved aside for a moment, in which nothing is at the target.
    /// </para>
    /// <para>
    /// The local file may be open in another program that writes it, such as a log. It arrives up to the end that it has by then,
    /// and <see cref="SftpTransferResult.SourceChanged"/> says so. On Unix a file that says it has no length arrives empty, because
    /// a pipe says so too and reading one could wait for good. Files of <c>/proc</c> and <c>/sys</c> can be such files: read them
    /// as a stream and upload that.
    /// </para>
    /// </remarks>
    /// <param name="localPath">The local file. A link to one is followed.</param>
    /// <param name="remotePath">
    /// The path that the file is to have on the server. The directory that it is in has to be there.
    /// </param>
    /// <param name="options">How the file is transferred, or null for the defaults. They are copied.</param>
    /// <param name="progress">
    /// Hears how far the transfer is, or null. Its path is <paramref name="localPath"/> as an absolute one.
    /// </param>
    /// <param name="cancellationToken">Cancels the transfer.</param>
    /// <returns>What was done.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="localPath"/> or <paramref name="remotePath"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="remotePath"/> is none that can be sent, <paramref name="localPath"/> is empty or holds U+0000, or a value
    /// in the options is not allowed. The message starts with its name then.
    /// </exception>
    /// <exception cref="IOException">
    /// The local file could not be read. It is a <see cref="FileNotFoundException"/> when there is none.
    /// A <see cref="RemoteException"/> is an <see cref="IOException"/> as well: catch it first to tell the server from the local
    /// disk.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">The local file could not be read.</exception>
    /// <exception cref="SftpException">
    /// The server refused, or <paramref name="remotePath"/> is a directory or anything else that a file would replace and that is
    /// none. The reason is <see cref="SftpError.FileAlreadyExists"/> when something is there and
    /// <see cref="SftpTransferOptions.Overwrite"/> is false. When only the last step was refused the upload is whole, and the
    /// message says under which name it was kept.
    /// </exception>
    /// <exception cref="SftpReplaceException">
    /// The server has no way to replace a file in one step, and the replacement stopped half way. It names the files that are
    /// left.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task<SftpTransferResult> UploadFileAsync(
        string localPath,
        string remotePath,
        SftpTransferOptions? options = null,
        IProgress<SftpProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(localPath);
        Require(remotePath);
        SftpTransferContext context = StartTransfer(options, isUpload: true, isStream: false, progress);
        string source = Path.GetFullPath(localPath);
        return UploadAsync();

        async Task<SftpTransferResult> UploadAsync() =>
            await SftpUpload.RunAsync(context, source, remotePath, isNew: false, cancellationToken).ConfigureAwait(false)
            ?? throw AlreadyExists(remotePath);
    }

    /// <summary>Uploads what a stream holds from its position on.</summary>
    /// <remarks>
    /// The stream is read to its end, on threads of the thread pool and by one call at a time, and is not disposed. On the server
    /// it goes as with a local file: beside the target first, and under its name once all of it is there. A file that is there
    /// already is replaced, unless <see cref="SftpTransferOptions.Overwrite"/> is false. A new file has the permissions that the
    /// server gives it.
    /// </remarks>
    /// <param name="source">
    /// The stream, which stays the caller's. It is read from where it stands: one that was just written stands at its end and
    /// makes an empty file, so set its <see cref="Stream.Position"/> to 0 first. What it throws comes out of this call as it is.
    /// </param>
    /// <param name="remotePath">
    /// The path that the file is to have on the server. The directory that it is in has to be there.
    /// </param>
    /// <param name="options">
    /// How the file is transferred, or null for the defaults. They are copied. A stream has none of a file's properties, so
    /// <see cref="SftpTransferOptions.Resume"/>, <see cref="SftpTransferOptions.PreserveTimes"/> and
    /// <see cref="SftpTransferOptions.PreservePermissions"/> are not allowed.
    /// </param>
    /// <param name="progress">
    /// Hears how far the transfer is, or null. Its path is <paramref name="remotePath"/>, and the length is null when the stream
    /// cannot seek.
    /// </param>
    /// <param name="cancellationToken">Cancels the transfer.</param>
    /// <returns>What was done.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="source"/> or <paramref name="remotePath"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="source"/> cannot be read, <paramref name="remotePath"/> is none that can be sent, or a value in the options
    /// is not allowed. The message starts with its name then.
    /// </exception>
    /// <exception cref="SftpException">
    /// The server refused, or <paramref name="remotePath"/> is a directory or anything else that a file would replace and that is
    /// none. The reason is <see cref="SftpError.FileAlreadyExists"/> when something is there and
    /// <see cref="SftpTransferOptions.Overwrite"/> is false. When only the last step was refused the upload is whole, and the
    /// message says under which name it was kept.
    /// </exception>
    /// <exception cref="SftpReplaceException">
    /// The server has no way to replace a file in one step, and the replacement stopped half way. It names the files that are
    /// left.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task<SftpTransferResult> UploadFileAsync(
        Stream source,
        string remotePath,
        SftpTransferOptions? options = null,
        IProgress<SftpProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        Require(remotePath);
        if (!source.CanRead)
        {
            throw new ArgumentException("The stream cannot be read.", nameof(source));
        }

        SftpTransferContext context = StartTransfer(options, isUpload: true, isStream: true, progress);
        return UploadAsync();

        async Task<SftpTransferResult> UploadAsync() =>
            await SftpUpload.RunAsync(context, source, remotePath, cancellationToken).ConfigureAwait(false)
            ?? throw AlreadyExists(remotePath);
    }

    // What the files of one call share, be it a single one or a whole tree: one window and one report of progress. The options are
    // checked here, before anything is asked of anybody.
    private SftpTransferContext StartTransfer(
        SftpTransferOptions? options,
        bool isUpload,
        bool isStream,
        IProgress<SftpProgress>? progress
    ) =>
        new(
            this,
            SftpTransferOptions.Checked(options, isUpload, isStream),
            new SftpWindow(Session),
            new SftpProgressMeter(progress, Session.Settings.Time)
        );
}
