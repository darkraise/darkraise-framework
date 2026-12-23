using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Remote.Sftp.Transfers;

// The file on the server that a download or a copy reads: open, known to be a regular file, and looked at again behind its last
// byte. Disposing closes it and waits for nothing.
[Experimental("DRREMOTE001")]
internal sealed class SftpDownloadSource : IDisposable
{
    private readonly SftpTransferContext _context;

    private SftpDownloadSource(SftpTransferContext context, SftpHandle handle, SftpAttributes attributes)
    {
        _context = context;
        Handle = handle;
        Attributes = attributes;
    }

    public SftpHandle Handle { get; }

    public string Path => Handle.Path;

    // As of when it was opened.
    public SftpAttributes Attributes { get; }

    // What is no regular file is refused before it is opened: OpenSSH opens a directory without a complaint, and a FIFO would hold
    // up the whole client until somebody writes to it. `listed` is what a listing has said about the file, in place of a STAT.
    public static async Task<SftpDownloadSource> OpenAsync(
        SftpTransferContext context,
        string path,
        SftpAttributes? listed,
        CancellationToken cancellationToken
    )
    {
        listed ??= await context.Client.GetAttributesAsync(path, followLinks: true, cancellationToken).ConfigureAwait(false);
        ExpectFile(context, path, listed);
        SftpHandle handle = await context
            .Session.OpenHandleAsync(path, SftpOpenFlags.Read, permissions: null, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            // Something else may have taken the name in between.
            SftpAttributes attributes = await handle.GetAttributesAsync(cancellationToken).ConfigureAwait(false);
            ExpectFile(context, path, attributes);
            return new SftpDownloadSource(context, handle, attributes);
        }
        catch
        {
            handle.Leave();
            throw;
        }
    }

    // Hands on every byte from the offset to the end, in order, and gives the offset of the end. The room of an answer comes back
    // once its bytes were written, so a slow writer slows the server down and nothing piles up here.
    public async Task<long> ReadToEndAsync(
        long offset,
        Func<ReadOnlyMemory<byte>, ValueTask> write,
        CancellationToken cancellationToken
    )
    {
        int pieceLength = _context.Session.Hello.MaxReadLength;
        var pipeline = new SftpReadPipeline(_context.Window, Handle, offset, Attributes.Length, pieceLength, rampUp: false);
        try
        {
            while (true)
            {
                using SftpReply? reply = await pipeline.ReadAsync(cancellationToken).ConfigureAwait(false);
                if (reply is null)
                {
                    return offset;
                }

                await write(reply.Body).ConfigureAwait(false);
                offset += reply.Body.Length;
            }
        }
        finally
        {
            pipeline.Abandon();
        }
    }

    // Behind the last byte: whether the length or the time is another by now, so that what was read is not of one moment. A file
    // that ended before its length and shows no change was cut off on the way.
    public async Task<bool> HasChangedAsync(long read, CancellationToken cancellationToken)
    {
        if (await HasChangedAsync(cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        if (read < Attributes.Length)
        {
            string fault = string.Create(
                CultureInfo.InvariantCulture,
                $"ended after {read} bytes, and the server says that it has {Attributes.Length}"
            );
            throw _context.Refusal(Path, fault, SftpError.EndOfFile);
        }

        return false;
    }

    public async Task<bool> HasChangedAsync(CancellationToken cancellationToken)
    {
        SftpAttributes now = await Handle.GetAttributesAsync(cancellationToken).ConfigureAwait(false);
        return now.Length != Attributes.Length || now.LastWriteTime != Attributes.LastWriteTime;
    }

    public void Dispose() => Handle.Leave();

    // A type that the server does not send counts as a file.
    private static void ExpectFile(SftpTransferContext context, string path, SftpAttributes attributes)
    {
        if (attributes.Type is not (SftpFileType.File or SftpFileType.Unknown))
        {
            string kind = attributes.Type == SftpFileType.Directory ? "a directory" : "no regular file";
            throw context.Refusal(path, $"is {kind}");
        }
    }
}
