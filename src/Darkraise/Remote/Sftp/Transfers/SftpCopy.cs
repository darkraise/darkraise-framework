using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Remote.Sftp.Transfers;

// Copies one file from a path on the server to another one: an upload of a file that the server has already.
[Experimental("DRREMOTE001")]
internal static class SftpCopy
{
    // What the server copies in one request. It serves nobody else meanwhile, and nobody hears how far it is.
    private const long SliceLength = 32 * 1024 * 1024;

    // Null: the target is there and is not to be replaced.
    public static async Task<SftpTransferResult?> RunAsync(
        SftpTransferContext context,
        string path,
        string newPath,
        CancellationToken cancellationToken
    )
    {
        // The application hears of the progress from here, and never on the thread that it called from.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        SftpUploadTarget? found = await SftpUploadTarget
            .FindAsync(context, newPath, isNew: false, isCopy: true, cancellationToken)
            .ConfigureAwait(false);
        if (found is null)
        {
            return null;
        }

        using SftpUploadTarget target = found;
        using SftpDownloadSource source = await SftpDownloadSource
            .OpenAsync(context, path, listed: null, cancellationToken)
            .ConfigureAwait(false);
        await target.OpenAsync(source.Attributes, resumable: null, cancellationToken).ConfigureAwait(false);
        SftpFileMeter meter = context.Meter.Begin(path, source.Attributes.Length, resumedFrom: 0);
        return await context.WatchAsync(meter, path, target.Path, MoveAsync).ConfigureAwait(false);

        async Task<SftpTransferResult> MoveAsync()
        {
            long end = await CopyAsync(context, source, target, meter, cancellationToken).ConfigureAwait(false);
            bool hasChanged = await source.HasChangedAsync(end, cancellationToken).ConfigureAwait(false);
            if (hasChanged)
            {
                // Of a source that has become shorter a server may say that it has copied all it was asked for, as OpenSSH does
                // when the end lies in the last 64 KiB of that.
                end = await MeasureAsync(context, target, meter, cancellationToken).ConfigureAwait(false);
            }

            // Before the target takes its name: that can be the name of this file, and not every system replaces one that is open.
            source.Dispose();
            return await target.CompleteAsync(end, hasChanged, cancellationToken).ConfigureAwait(false);
        }
    }

    // Copies from the beginning to the end and gives the offset of the end.
    private static async Task<long> CopyAsync(
        SftpTransferContext context,
        SftpDownloadSource source,
        SftpUploadTarget target,
        SftpFileMeter meter,
        CancellationToken cancellationToken
    )
    {
        long offset = 0;
        if (!context.Client.Extensions.HasFlag(SftpExtensions.CopyData))
        {
            return await CopyThroughClientAsync(context, source, target, offset, meter, cancellationToken).ConfigureAwait(false);
        }

        // Without a length one request goes to the end. With one, no request starts there: a server that has nothing left to copy
        // says so in one way or another, and some say that they have copied it, for as long as they are asked.
        long length = source.Attributes.Length ?? 0;
        try
        {
            do
            {
                long slice = Math.Min(SliceLength, length - offset);
                await CopySliceAsync(context, source.Handle, target.Handle, offset, slice, cancellationToken)
                    .ConfigureAwait(false);
                offset += slice;
                meter.MoveTo(offset);
            } while (offset < length);
        }
        catch (SftpException e) when (e.Reason == SftpError.OperationUnsupported)
        {
            // Announced and yet not there.
            return await CopyThroughClientAsync(context, source, target, offset, meter, cancellationToken).ConfigureAwait(false);
        }
        catch (SftpException e) when (e.Reason == SftpError.EndOfFile)
        {
            // The source has become shorter, and the last slice has fewer bytes than were asked for.
            length = 0;
        }

        return length > 0 ? offset : await MeasureAsync(context, target, meter, cancellationToken).ConfigureAwait(false);
    }

    // Where the copy ends so far, by what the server says of the file that it has written.
    private static async Task<long> MeasureAsync(
        SftpTransferContext context,
        SftpUploadTarget target,
        SftpFileMeter meter,
        CancellationToken cancellationToken
    )
    {
        SftpAttributes copied = await target.Handle.GetAttributesAsync(cancellationToken).ConfigureAwait(false);
        long end = copied.Length ?? throw context.Refusal(target.Path, "was copied, and the server does not say how long it is");
        meter.MoveTo(end);
        return end;
    }

    // A `length` of 0 is what is left of the source.
    private static Task<bool> CopySliceAsync(
        SftpTransferContext context,
        SftpHandle source,
        SftpHandle target,
        long offset,
        long length,
        CancellationToken cancellationToken
    )
    {
        SftpMessage request = new SftpMessage(SftpMessageType.Extended)
            .Text("copy-data")
            .Bytes(source.Value.Span)
            .UInt64((ulong)offset)
            .UInt64((ulong)length)
            .Bytes(target.Value.Span)
            .UInt64((ulong)offset);
        return context.Session.AskAsync(
            request,
            SftpMessageType.Status,
            static _ => true,
            "copy",
            source.Path,
            cancellationToken
        );
    }

    // What was read keeps its room until it has been sent on. So the WRITEs have a window of their own: in the same one they would
    // wait for good for the room that the bytes in them hold.
    private static async Task<long> CopyThroughClientAsync(
        SftpTransferContext context,
        SftpDownloadSource source,
        SftpUploadTarget target,
        long offset,
        SftpFileMeter meter,
        CancellationToken cancellationToken
    )
    {
        int pieceLength = context.Session.Hello.MaxWriteLength;
        SftpWritePipeline writer = target.StartWriting(new SftpWindow(context.Session), offset);
        long end = await source.ReadToEndAsync(offset, WriteAsync, cancellationToken).ConfigureAwait(false);
        await writer.CompleteAsync(cancellationToken).ConfigureAwait(false);
        meter.MoveTo(writer.Acknowledged);
        return end;

        async ValueTask WriteAsync(ReadOnlyMemory<byte> data)
        {
            while (!data.IsEmpty)
            {
                int count = Math.Min(data.Length, pieceLength);
                SftpMessage message = writer.Rent(count, out Memory<byte> room);
                data[..count].CopyTo(room);
                try
                {
                    await writer.WriteAsync(message, count, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    message.Release();
                    throw;
                }

                data = data[count..];
            }

            meter.MoveTo(writer.Acknowledged);
        }
    }
}
