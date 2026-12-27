using Darkraise.Remote.Sftp.Transfers;

namespace Darkraise.Remote.Sftp;

public sealed partial class SftpClient
{
    /// <summary>
    /// Downloads what a remote directory holds, with everything below it, into a local folder, several files at the same time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What <paramref name="remotePath"/> holds goes into <paramref name="localPath"/> itself, and not into a folder of the same
    /// name in it. Folders that are missing are made, those that are there are gone into, and nothing is ever deleted that has
    /// no counterpart on the server. What goes wrong with one file or directory is a problem in the result, and the others go on.
    /// When the call throws, the problems met until then are lost with the result.
    /// </para>
    /// <para>
    /// A file that is there already is replaced, also when it is the newer one, unless
    /// <see cref="SftpTransferOptions.Overwrite"/> is false.
    /// </para>
    /// <para>
    /// The server chooses the names, so each is checked before it becomes a local path, and nothing is written outside
    /// <paramref name="localPath"/>. A name that this system cannot hold as it is, or reads in another way, is left out and
    /// reported and never changed: on every system one with control characters or with bytes that are no text, on Windows also
    /// one such as <c>a:b</c>, <c>x.</c> or <c>NUL</c>. So is a name that is the same here as an earlier one in its directory,
    /// such as <c>A</c> after <c>a</c> on Windows and macOS. A link that stands in the local folder where a directory is needed
    /// is not gone through, but <paramref name="localPath"/> itself may be one.
    /// </para>
    /// <para>
    /// The disk decides in the end what is one name. When it takes the name of an entry for that of another file, as one that
    /// ignores the case does on Linux too, and Windows with the short name of a longer one, nothing is replaced and the entry is
    /// reported as <see cref="SftpProblemKind.NameCollision"/>. The same goes for whatever stands already in a folder that takes
    /// files but does not let itself be listed: nobody can say beforehand under which name it stands there.
    /// </para>
    /// <para>
    /// On Unix a folder that is made gets the permissions of the remote directory, less the umask. Those that were there keep
    /// what they have, unless <see cref="SftpTransferOptions.PreservePermissions"/> is set.
    /// </para>
    /// </remarks>
    /// <param name="remotePath">The remote directory. A link to one is followed.</param>
    /// <param name="localPath">The local folder. It is made when it is missing, with those it lies in.</param>
    /// <param name="options">How the files are transferred, or null for the defaults. They are copied.</param>
    /// <param name="progress">Hears how far the transfer is, or null.</param>
    /// <param name="cancellationToken">
    /// Cancels the transfer. The call ends when the files under way have ended, and what is complete stays.
    /// </param>
    /// <returns>
    /// What was done, and what was left out or went wrong. The paths in it are the remote ones, which are untrusted text.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="remotePath"/> or <paramref name="localPath"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="remotePath"/> is none that can be sent, <paramref name="localPath"/> is empty or holds U+0000, or a value
    /// in the options is not allowed. The message starts with its name then.
    /// </exception>
    /// <exception cref="SftpException">
    /// The server refused to list <paramref name="remotePath"/>, or it is no directory.
    /// </exception>
    /// <exception cref="IOException">
    /// <paramref name="localPath"/> could not be made, or it is a file.
    /// A <see cref="RemoteException"/> is an <see cref="IOException"/> as well: catch it first to tell the server from the local
    /// disk.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException"><paramref name="localPath"/> could not be made.</exception>
    /// <exception cref="RemoteProtocolException">
    /// The directories hold more than <see cref="RemoteLimits.MaxDirectoryEntries"/> or
    /// <see cref="RemoteLimits.MaxDirectoryBytes"/> allow. That ends this call and not the client.
    /// </exception>
    /// <exception cref="RemoteException">The session has ended.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task<SftpTreeResult> DownloadTreeAsync(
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
        string folder = Path.GetFullPath(localPath);
        return Task.Run(DownloadAsync, cancellationToken);

        async Task<SftpTreeResult> DownloadAsync()
        {
            using var tree = new SftpTreeDownload(context, cancellationToken);
            return await tree.RunAsync(remotePath, folder).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Uploads what a local folder holds, with everything below it, into a remote directory, several files at the same time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What <paramref name="localPath"/> holds goes into <paramref name="remotePath"/> itself, and not into a directory of the
    /// same name in it. Directories that are missing are made, those that are there are gone into, links to directories
    /// included, and nothing is ever deleted that has no counterpart here. Hidden and system files are uploaded too. What goes
    /// wrong with one file or directory is a problem in the result, and the others go on. When the call throws, the problems met
    /// until then are lost with the result.
    /// </para>
    /// <para>
    /// A server without <see cref="SftpExtensions.PosixRename"/> may have no way to replace a file in one step. When such a
    /// replacement stops between two steps, a warning in the log names the files that it has left, besides the problem.
    /// </para>
    /// <para>
    /// A file that is there already is replaced, also when it is the newer one, unless
    /// <see cref="SftpTransferOptions.Overwrite"/> is false. A link that has the name of a file is followed too, and the file that
    /// it leads to is replaced, also when that lies outside <paramref name="remotePath"/>.
    /// </para>
    /// <para>
    /// A directory that is made gets the permissions of the local folder, less what the server's umask takes away. Those that
    /// were there keep what they have, unless <see cref="SftpTransferOptions.PreservePermissions"/> is set. Windows has no such
    /// permissions, so from there the server decides.
    /// </para>
    /// <para>
    /// Names go to the server as they are. One that keeps <c>a</c> and <c>A</c> in a single file, because its disk ignores the
    /// case, ends up with the one of the two that arrived last, and says nothing about it.
    /// </para>
    /// <para>
    /// On Unix a file that says it has no length arrives empty, because a pipe says so too and reading one could wait for good.
    /// The files of <c>/proc</c> and <c>/sys</c> are such files: read them as a stream and upload that.
    /// </para>
    /// </remarks>
    /// <param name="localPath">The local folder. A link to one is followed.</param>
    /// <param name="remotePath">
    /// The remote directory. It is made when it is missing, but not the one it lies in.
    /// </param>
    /// <param name="options">How the files are transferred, or null for the defaults. They are copied.</param>
    /// <param name="progress">Hears how far the transfer is, or null.</param>
    /// <param name="cancellationToken">
    /// Cancels the transfer. The call ends when the files under way have ended, and what is complete stays.
    /// </param>
    /// <returns>What was done, and what was left out or went wrong. The paths in it are the local ones.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="localPath"/> or <paramref name="remotePath"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="remotePath"/> is none that can be sent, <paramref name="localPath"/> is empty or holds U+0000, or a value
    /// in the options is not allowed. The message starts with its name then.
    /// </exception>
    /// <exception cref="IOException">
    /// <paramref name="localPath"/> could not be read. It is a <see cref="DirectoryNotFoundException"/> when there is no such
    /// folder.
    /// A <see cref="RemoteException"/> is an <see cref="IOException"/> as well: catch it first to tell the server from the local
    /// disk.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException"><paramref name="localPath"/> could not be read.</exception>
    /// <exception cref="SftpException">
    /// The server refused to make <paramref name="remotePath"/>, or something that is no directory is there.
    /// </exception>
    /// <exception cref="RemoteException">
    /// The session has ended. When that cut off the replacement of a file in several steps, the message names the files that are
    /// left.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The client is disposed.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task<SftpTreeResult> UploadTreeAsync(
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
        string folder = Path.GetFullPath(localPath);
        return Task.Run(UploadAsync, cancellationToken);

        async Task<SftpTreeResult> UploadAsync()
        {
            using var tree = new SftpTreeUpload(context, cancellationToken);
            return await tree.RunAsync(folder, remotePath).ConfigureAwait(false);
        }
    }
}
