using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Remote.Sftp.Transfers;

// Uploads one file, from a file of this machine or from a stream of the caller's.
[Experimental("DRREMOTE001")]
internal static class SftpUpload
{
    // `isNew`: the directory was made by this call, so nothing can be there and nobody asks. Null: the target is there and is not
    // to be replaced.
    public static async Task<SftpTransferResult?> RunAsync(
        SftpTransferContext context,
        string localPath,
        string remotePath,
        bool isNew,
        CancellationToken cancellationToken
    )
    {
        // What follows works on local files, which hold up their thread, and that must not be one of the application.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        using SftpUploadFileSource source = SftpUploadFileSource.Open(localPath);
        SftpUploadTarget? found = await SftpUploadTarget
            .FindAsync(context, remotePath, isNew, isCopy: false, cancellationToken)
            .ConfigureAwait(false);
        if (found is null)
        {
            return null;
        }

        using SftpUploadTarget target = found;
        long offset = await target.OpenAsync(source.Attributes, source, cancellationToken).ConfigureAwait(false);
        SftpFileMeter meter = context.Meter.Begin(source.Path, source.Attributes.Length, offset);
        return await context.WatchAsync(meter, source.Path, target.Path, MoveAsync).ConfigureAwait(false);

        async Task<SftpTransferResult> MoveAsync()
        {
            SftpWritePipeline writer = target.StartWriting(context.Window, offset);
            long end = await SendAsync(writer, offset, source.ReadAsync, meter, cancellationToken).ConfigureAwait(false);
            return await target.CompleteAsync(end, source.HasChanged(), cancellationToken).ConfigureAwait(false);
        }
    }

    // The stream stays the caller's, is read from where it stands to its end, and what it throws leaves the call as it is.
    public static async Task<SftpTransferResult?> RunAsync(
        SftpTransferContext context,
        Stream source,
        string remotePath,
        CancellationToken cancellationToken
    )
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        long? length = source.CanSeek ? Math.Max(0, source.Length - source.Position) : null;
        SftpUploadTarget? found = await SftpUploadTarget
            .FindAsync(context, remotePath, isNew: false, isCopy: false, cancellationToken)
            .ConfigureAwait(false);
        if (found is null)
        {
            return null;
        }

        using SftpUploadTarget target = found;
        await target.OpenAsync(new SftpAttributes(), resumable: null, cancellationToken).ConfigureAwait(false);
        SftpFileMeter meter = context.Meter.Begin(remotePath, length, resumedFrom: 0);
        return await context.WatchAsync(meter, "a stream", target.Path, MoveAsync).ConfigureAwait(false);

        async Task<SftpTransferResult> MoveAsync()
        {
            SftpWritePipeline writer = target.StartWriting(context.Window, 0);
            long end = await SendAsync(writer, 0, ReadAsync, meter, cancellationToken).ConfigureAwait(false);
            return await target.CompleteAsync(end, sourceChanged: false, cancellationToken).ConfigureAwait(false);
        }

        // It is read in sequence alone, so nobody needs the offset.
        ValueTask<int> ReadAsync(long offset, Memory<byte> data, CancellationToken token) =>
            source.ReadAtLeastAsync(data, data.Length, throwOnEndOfStream: false, token);
    }

    // Sends the source on from the offset to the end that it finds, and gives the offset of that end once the server has
    // acknowledged every byte. One WRITE is filled while the one before it is on its way. `read` fills the memory with what the
    // source has from an offset on, and gives less at its end alone.
    private static async Task<long> SendAsync(
        SftpWritePipeline writer,
        long offset,
        Func<long, Memory<byte>, CancellationToken, ValueTask<int>> read,
        SftpFileMeter meter,
        CancellationToken cancellationToken
    )
    {
        SftpMessage? filling = null;
        SftpMessage? handed = null;
        Task handing = Task.CompletedTask;
        try
        {
            while (true)
            {
                filling = writer.Rent(out Memory<byte> data);
                int count = await read(offset, data, cancellationToken).ConfigureAwait(false);
                await handing.ConfigureAwait(false);
                meter.MoveTo(writer.Acknowledged);
                if (count == 0)
                {
                    break;
                }

                offset += count;
                handed = filling;
                filling = null;
                handing = writer.WriteAsync(handed, count, cancellationToken).AsTask();
            }

            await writer.CompleteAsync(cancellationToken).ConfigureAwait(false);
            meter.MoveTo(writer.Acknowledged);
            return offset;
        }
        finally
        {
            // A WRITE that is still being handed over would otherwise leave behind the CLOSE of its file. Once that has worked, the
            // session has the message.
            await handing.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (!handing.IsCompletedSuccessfully)
            {
                handed?.Release();
            }

            filling?.Release();
        }
    }
}
