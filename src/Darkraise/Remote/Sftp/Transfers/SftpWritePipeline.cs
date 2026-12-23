using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Remote.Sftp.Transfers;

// Writes an open file in order, behind its caller: a WRITE is on its way while the next one is filled, and its answer is read
// when there is time for it. Rent gives a WRITE whose data is put straight behind its header, WriteAsync sends it.
//
// One call at a time, but a WRITE may be rented and filled while the last one waits in WriteAsync. The server may run them in any
// order, so only the bytes below Acknowledged are known to be in the file. The first refusal ends the pipeline: it is thrown
// by the call that meets it and by every later one, once the open answers have come, because a WRITE that is still under way
// could spoil what the caller does next with the file.
[Experimental("DRREMOTE001")]
internal sealed class SftpWritePipeline
{
    private readonly SftpWindow _window;
    private readonly SftpHandle _handle;
    private readonly SftpSession _session;
    private readonly long _maxUnacknowledged;

    // The WRITEs without an answer, or whose answer was not read yet, in file order.
    private readonly Queue<Write> _open = new();

    // Behind the last WRITE that was handed to WriteAsync.
    private long _next;
    private SftpException? _refusal;

    // With `maxUnacknowledged`, a second WRITE goes out only while both fit into it.
    public SftpWritePipeline(SftpWindow window, SftpHandle handle, long offset, long maxUnacknowledged = long.MaxValue)
    {
        _window = window;
        _handle = handle;
        _session = handle.Session;

        // A server may answer the first open WRITE last. The answers to the others are kept until then and hold next to no room in
        // the window, so this is what bounds their number.
        _maxUnacknowledged = Math.Min(maxUnacknowledged, _session.Settings.Limits.MaxTransferWindow);
        _next = offset;
        Acknowledged = offset;
    }

    // The server has every byte below it, as far as answers were read.
    public long Acknowledged { get; private set; }

    // A WRITE for as many bytes as the server takes in one.
    public SftpMessage Rent(out Memory<byte> data) => Rent(_session.Hello.MaxWriteLength, out data);

    // A WRITE for up to `length` bytes behind those of the last WriteAsync. It is the caller's until WriteAsync has succeeded,
    // so the caller releases one that is not written, or whose WriteAsync threw.
    public SftpMessage Rent(int length, out Memory<byte> data)
    {
        ReadOnlySpan<byte> handle = _handle.Value.Span;
        SftpMessage message = new SftpMessage(SftpMessageType.Write, handle.Length + (2 * sizeof(uint)) + sizeof(ulong) + length)
            .Bytes(handle)
            .UInt64((ulong)_next);
        data = message.Reserve(length);
        return message;
    }

    // Sends the first `length` bytes of the message's data, one at least. Done when the session has the message. When it throws,
    // nothing was sent, and after a cancellation the same message may be written again.
    public async ValueTask WriteAsync(SftpMessage message, int length, CancellationToken cancellationToken)
    {
        // At once, so that the WRITE that is rented meanwhile goes behind this one.
        _next += length;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await CheckAsync(cancellationToken).ConfigureAwait(false);
            while (_open.Count > 0 && _next - Acknowledged > _maxUnacknowledged)
            {
                await WaitForAnswerAsync(cancellationToken).ConfigureAwait(false);
            }

            await TakeRoomAsync(length, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _next -= length;
            throw;
        }

        message.Commit(length);
        _open.Enqueue(new Write(_session.Start(message, SftpMessageType.Status, 0, _window, length), _next));
    }

    // Reads the answers that have come, and throws the refusal when there was one.
    public async ValueTask CheckAsync(CancellationToken cancellationToken)
    {
        while (_open.TryPeek(out Write write) && (_refusal is not null || write.Call.Answer.IsCompleted))
        {
            await ReadAnswerAsync(cancellationToken).ConfigureAwait(false);
        }

        if (_refusal is not null)
        {
            throw _refusal;
        }
    }

    // Done when every WRITE was acknowledged.
    public async ValueTask CompleteAsync(CancellationToken cancellationToken)
    {
        while (_open.Count > 0)
        {
            await ReadAnswerAsync(cancellationToken).ConfigureAwait(false);
        }

        await CheckAsync(cancellationToken).ConfigureAwait(false);
    }

    // For a transfer that ends before CompleteAsync has. Answers that nobody reads would keep their room, and the other files in
    // the same window would wait for it.
    public void Abandon()
    {
        while (_open.TryDequeue(out Write write))
        {
            write.Call.Abandon();
        }
    }

    // Room in the window, and a place among the requests. The WRITEs without an answer hold room, so the window itself is waited
    // for only when none is left.
    private async ValueTask TakeRoomAsync(int length, CancellationToken cancellationToken)
    {
        while (!_window.TryTake(length))
        {
            if (_open.Count == 0)
            {
                await _window.TakeAsync(length, cancellationToken).ConfigureAwait(false);
                break;
            }

            await WaitForAnswerAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await _session.TakePlaceAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _window.Give(length);
            throw;
        }
    }

    private async ValueTask WaitForAnswerAsync(CancellationToken cancellationToken)
    {
        await ReadAnswerAsync(cancellationToken).ConfigureAwait(false);
        await CheckAsync(cancellationToken).ConfigureAwait(false);
    }

    // The answer to the first open WRITE.
    private async ValueTask ReadAnswerAsync(CancellationToken cancellationToken)
    {
        Write write = _open.Peek();
        using SftpReply reply = await write.Call.Answer.WaitAsync(cancellationToken).ConfigureAwait(false);
        _open.Dequeue();
        _refusal ??= RefusalIn(reply);
        if (_refusal is null)
        {
            Acknowledged = write.End;
        }
    }

    // Null: the bytes are in the file.
    private SftpException? RefusalIn(SftpReply reply)
    {
        ReadOnlySpan<byte> status = reply.Body.Span;
        RemoteEndpoint? endpoint = _session.Settings.Endpoint;
        return SftpAnswers.Code(status, endpoint) == SftpError.None
            ? null
            : SftpAnswers.Refusal(status, "write to", _handle.Path, endpoint);
    }

    // End: the offset behind its data.
    private readonly record struct Write(SftpCall Call, long End);
}
