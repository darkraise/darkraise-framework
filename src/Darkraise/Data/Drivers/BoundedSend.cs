using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers;

// Sends a connection's pipelines. One that fits a part is one write; a longer one is written in parts. While a write is
// pending, whatever its size, the driver's read-ahead takes what the server already answers (up to the read buffer's
// drain bound, and no further than the pipeline's last answer), so a server that fills its send buffer while the driver
// is still writing cannot deadlock it. A write the socket takes at once reads nothing ahead. The timeout and the token
// bound the whole send; an abandoned send breaks the connection, because the server may have taken part of the
// pipeline. The read-ahead is a struct per driver, passed to a generic method, so a send makes no interface call and
// allocates nothing for it.
[Experimental("DRDATA001")]
internal sealed class BoundedSend(Stream stream, Action<ReadOnlyMemory<byte>>? writeObserver, Action abandon)
{
    internal const int PartSize = 64 * 1024;

    // Whether the current pipeline was written whole; a timeout after that leaves its outcome unknown.
    private bool _sent;

    // A timeout of Timeout.InfiniteTimeSpan is none.
    public ValueTask SendAsync<TReadAhead>(
        ReadOnlyMemory<byte> bytes,
        TReadAhead readAhead,
        TimeSpan timeout,
        CancellationToken cancellationToken
    )
        where TReadAhead : struct, IPipelineReadAhead
    {
        cancellationToken.ThrowIfCancellationRequested();
        _sent = false;
        if (bytes.Length <= PartSize)
        {
            writeObserver?.Invoke(bytes);
            ValueTask write = stream.WriteAsync(bytes, CancellationToken.None);
            if (write.IsCompletedSuccessfully)
            {
                return new ValueTask(stream.FlushAsync(CancellationToken.None));
            }

            return readAhead.ReadsAhead
                ? BoundAsync(PumpAsync(write.AsTask(), readAhead), timeout, cancellationToken)
                : BoundAsync(write.AsTask(), timeout, cancellationToken);
        }

        return BoundAsync(PumpAsync(WritePartsAsync(bytes), readAhead), timeout, cancellationToken);
    }

    private static async Task SettleAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The send was abandoned; its own failure follows from the closed stream.
        }
    }

    private async ValueTask BoundAsync(Task send, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            await send.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException e)
        {
            if (!send.IsCompletedSuccessfully)
            {
                abandon();
                await SettleAsync(send).ConfigureAwait(false);
                throw _sent
                    ? new DatabaseTimeoutException(
                        "The server did not answer within the command timeout; the connection is closed.",
                        isTransient: false,
                        outcomeUnknown: true,
                        e
                    )
                    : new DatabaseTimeoutException(
                        "The server did not take the command within the command timeout; the connection is closed.",
                        isTransient: true,
                        outcomeUnknown: false,
                        e
                    );
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (!send.IsCompletedSuccessfully)
            {
                abandon();
                await SettleAsync(send).ConfigureAwait(false);
                throw;
            }
        }

        await stream.FlushAsync(CancellationToken.None).ConfigureAwait(false);
    }

    // Reads ahead while the started write is pending.
    private async Task PumpAsync<TReadAhead>(Task write, TReadAhead readAhead)
        where TReadAhead : struct, IPipelineReadAhead
    {
        readAhead.Begin();
        Task<int>? read = null;
        bool reading = true;
        while (!write.IsCompleted)
        {
            if (read is null && reading)
            {
                if (readAhead.Done)
                {
                    reading = false;
                }
                else
                {
                    read = readAhead.ReadAheadAsync().AsTask();
                }
            }

            if (read is null)
            {
                break;
            }

            await Task.WhenAny(write, read).ConfigureAwait(false);
            if (read.IsCompleted)
            {
                // An end of stream or a read failure stops the read-ahead; the reader meets it again when it reads.
                reading = read.IsCompletedSuccessfully && read.Result > 0;
                _ = read.Exception;
                read = null;
            }
        }

        try
        {
            await write.ConfigureAwait(false);
        }
        catch
        {
            if (read is not null)
            {
                abandon();
                await SettleAsync(read).ConfigureAwait(false);
            }

            throw;
        }

        _sent = true;

        // The pipeline is sent; the server's execution is not the send's to bound, so the reader takes this read over
        // and waits for it under the command timeout.
        if (read is not null)
        {
            readAhead.Adopt(read);
        }
    }

    private async Task WritePartsAsync(ReadOnlyMemory<byte> bytes)
    {
        for (int offset = 0; offset < bytes.Length; offset += PartSize)
        {
            ReadOnlyMemory<byte> part = bytes.Slice(offset, Math.Min(PartSize, bytes.Length - offset));
            writeObserver?.Invoke(part);
            await stream.WriteAsync(part, CancellationToken.None).ConfigureAwait(false);
        }
    }
}

// What BoundedSend reads while a pipeline's write is pending, implemented by a struct per driver. Each driver decides
// where its pipeline's answers end: PostgreSQL counts ReadyForQuery messages, MySQL counts one final answer per command.
[Experimental("DRDATA001")]
internal interface IPipelineReadAhead
{
    // Whether the pipeline's answers are worth reading while it is written; false only waits for the write.
    bool ReadsAhead { get; }

    // True once every answer the pipeline ends with is read ahead, or the read buffer takes no more until the caller
    // reads; no read then waits on a server that has nothing more to send.
    bool Done { get; }

    // Starts reading ahead from the unread bytes already buffered.
    void Begin();

    // Reads what the server has sent into the read buffer; 0 at the end of the stream.
    ValueTask<int> ReadAheadAsync();

    // Hands a read still running when the write ended to the reader, whose next read waits for it first.
    void Adopt(Task<int> read);
}
