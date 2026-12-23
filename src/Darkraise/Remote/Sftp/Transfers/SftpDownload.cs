using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp.Transfers;

// Downloads one file, into a file of this machine or into a stream of the caller's.
[Experimental("DRREMOTE001")]
internal static class SftpDownload
{
    // `listed` is what a tree's listing has said about the file, in place of a STAT. `isFree`: nothing had the name when the tree
    // came to the folder, so what has it by now is not the file that this one is to replace. Null: the target is there and is not
    // to be replaced.
    public static async Task<SftpTransferResult?> RunAsync(
        SftpTransferContext context,
        string remotePath,
        SftpAttributes? listed,
        string localPath,
        bool isFree,
        CancellationToken cancellationToken
    )
    {
        // What follows works on local files, which hold up their thread, and that must not be one of the application.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        SftpDownloadTarget? found = SftpDownloadTarget.Find(context, localPath, isFree);
        if (found is null)
        {
            return null;
        }

        using SftpDownloadTarget target = found;
        using SftpDownloadSource source = await SftpDownloadSource
            .OpenAsync(context, remotePath, listed, cancellationToken)
            .ConfigureAwait(false);
        long offset = target.Open(remotePath, source.Attributes);
        if (
            offset > 0
            && !await context.IsSameAsync(source.Handle, offset, target.ReadAsync, cancellationToken).ConfigureAwait(false)
        )
        {
            target.Restart("it does not end with what its source has there");
            offset = 0;
        }

        SftpFileMeter meter = context.Meter.Begin(remotePath, source.Attributes.Length, offset);
        return await context.WatchAsync(meter, remotePath, target.Path, MoveAsync).ConfigureAwait(false);

        async Task<SftpTransferResult> MoveAsync()
        {
            long end = await source.ReadToEndAsync(offset, WriteAsync, cancellationToken).ConfigureAwait(false);
            bool hasChanged = await source.HasChangedAsync(end, cancellationToken).ConfigureAwait(false);
            return target.Complete(hasChanged);
        }

        async ValueTask WriteAsync(ReadOnlyMemory<byte> data)
        {
            await target.WriteAsync(data).ConfigureAwait(false);
            meter.Add(data.Length);
        }
    }

    // The stream stays the caller's, is written from where it stands, and what it throws leaves the call as it is.
    public static async Task<SftpTransferResult> RunAsync(
        SftpTransferContext context,
        string remotePath,
        Stream destination,
        CancellationToken cancellationToken
    )
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        using SftpDownloadSource source = await SftpDownloadSource
            .OpenAsync(context, remotePath, listed: null, cancellationToken)
            .ConfigureAwait(false);
        SftpFileMeter meter = context.Meter.Begin(remotePath, source.Attributes.Length, resumedFrom: 0);
        return await context.WatchAsync(meter, remotePath, "a stream", MoveAsync).ConfigureAwait(false);

        async Task<SftpTransferResult> MoveAsync()
        {
            long length = await source.ReadToEndAsync(0, WriteAsync, cancellationToken).ConfigureAwait(false);
            bool hasChanged = await source.HasChangedAsync(length, cancellationToken).ConfigureAwait(false);
            return new SftpTransferResult { Length = length, SourceChanged = hasChanged };
        }

        async ValueTask WriteAsync(ReadOnlyMemory<byte> data)
        {
            await destination.WriteAsync(data, cancellationToken).ConfigureAwait(false);
            meter.Add(data.Length);
        }
    }
}
