using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Remote.Sftp.Transfers;

// What the files of one call share, a whole tree's included. Options is the call's own checked copy.
[Experimental("DRREMOTE001")]
internal sealed record SftpTransferContext(
    SftpClient Client,
    SftpTransferOptions Options,
    SftpWindow Window,
    SftpProgressMeter Meter
)
{
    // How much of an unfinished file is held against its source before a transfer goes on with it.
    private const int MostCompared = 256 * 1024;

    // Held by a file of a tree that takes a name which was free before.
    public Lock Naming { get; } = new();

    public SftpSession Session => Client.Session;

    public SftpSessionSettings Settings => Client.Session.Settings;

    public static string Quote(string path) => $"\"{RemoteText.Escape(path, path.Length)}\"";

    // A refusal of this side's own. `fault` goes on behind the path.
    public SftpException Refusal(string path, string fault, SftpError reason = SftpError.Failure) =>
        new($"{Quote(path)} {fault}.", reason, path, Settings.Endpoint);

    // The name that a file has beside its target until it is whole, and whether a later call will look for it there. That takes a
    // source whose length and time tell its versions apart, for only then does another version never meet the name.
    public (string Name, bool IsResumable) NamePartial(
        string targetName,
        string sourcePath,
        string targetPath,
        SftpAttributes source
    )
    {
        if (
            !Options.Resume
            || source is not { Length: { } length, LastWriteTime: { } time }
            || length == 0
            || time.ToUnixTimeSeconds() == 0
        )
        {
            return (SftpPartialName.Random(targetName), false);
        }

        string name = SftpPartialName.For(
            targetName,
            Settings.Endpoint?.ToString() ?? "",
            sourcePath,
            targetPath,
            length.ToString(CultureInfo.InvariantCulture),
            time.UtcTicks.ToString(CultureInfo.InvariantCulture)
        );
        return (name, true);
    }

    // Whether an unfinished file belongs to its source: its name says so already, and the last bytes that the two should have in
    // common have to agree. It compares the file on the server with the one on this side, up to `end`. `read` fills the memory
    // with what this side has from an offset on, and gives less at its end alone.
    public async Task<bool> IsSameAsync(
        SftpHandle handle,
        long end,
        Func<long, Memory<byte>, CancellationToken, ValueTask<int>> read,
        CancellationToken cancellationToken
    )
    {
        long offset = Math.Max(0, end - MostCompared);
        int pieceLength = Math.Min(MostCompared, Session.Hello.MaxReadLength);
        var pipeline = new SftpReadPipeline(Window, handle, offset, end, pieceLength, rampUp: false);
        byte[] buffer = RemoteBuffers.Rent(pieceLength);
        try
        {
            while (offset < end)
            {
                using SftpReply? reply = await pipeline.ReadAsync(cancellationToken).ConfigureAwait(false);
                if (reply is null)
                {
                    return false;
                }

                int count = (int)Math.Min(reply.Body.Length, end - offset);
                int here = await read(offset, buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                if (here < count || !buffer.AsSpan(0, count).SequenceEqual(reply.Body.Span[..count]))
                {
                    return false;
                }

                offset += count;
            }

            return true;
        }
        finally
        {
            // It has asked for a piece behind the end as well.
            pipeline.Abandon();
            RemoteBuffers.Return(buffer, clear: true);
        }
    }

    // For the log. `reason` ends the sentence, as in "it is longer than its source".
    public void LogUnused(string partialPath, string reason) => SftpLog.PartialNotUsed(Settings, partialPath, reason);

    // Runs the transfer of one file, and tells the application and the log how it has ended. The paths are in the order in which
    // the bytes go.
    public async Task<SftpTransferResult> WatchAsync(
        SftpFileMeter meter,
        string source,
        string target,
        Func<Task<SftpTransferResult>> transfer
    )
    {
        Exception? failure = null;
        try
        {
            return await transfer().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            failure = e;
            throw;
        }
        finally
        {
            meter.End(completed: failure is null);
            SftpLog.TransferEnded(Settings, source, target, meter.Moved, meter.ResumedFrom, meter.Elapsed, failure);
        }
    }
}
