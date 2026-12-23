using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Remote.Sftp.Transfers;

// Reads an open file in order and asks ahead of its reader, so that a distant server is not waited for piece by piece: pieces
// at consecutive offsets up to the end that the caller expects, the last one exact, and one more behind it, which shows the
// end. The answers may come in any order.
//
// One call at a time. Whoever gets an answer disposes it when its bytes are used, and always before the next call or any other
// wait for room in the same window. The room comes back with the answer alone, so files that held one each while they waited
// for more would wait for each other for good. For the same reason nothing here but a first piece waits for room.
[Experimental("DRREMOTE001")]
internal sealed class SftpReadPipeline : IAsyncDisposable
{
    // Pieces do not shrink below that: so few bytes come from the end of a file and say nothing of what the server can do.
    private const int SmallestPiece = 512;

    private readonly SftpWindow _window;
    private readonly SftpHandle _handle;
    private readonly SftpSession _session;
    private readonly long _start;
    private readonly bool _rampUp;

    // What was asked for, in file order. A piece stays until its answer is handed on, so a call after a cancelled one finds it.
    private readonly Queue<Piece> _ahead = new();

    // The piece before those: what a short answer has left out.
    private Piece? _first;

    // Null when it is not known. From there on one request at a time shows whether the file goes on.
    private long? _end;

    // Everything below _read was handed on, and everything below _next was asked for.
    private long _read;
    private long _next;
    private int _pieceLength;

    // The answer before the present one brought no byte.
    private bool _wasEmpty;

    // An `end` of 0 counts as none, because a file that is made while it is read, as those of /proc, has the length 0. Without
    // an end, and with `rampUp`, no more is asked ahead than was read in sequence so far.
    public SftpReadPipeline(SftpWindow window, SftpHandle handle, long offset, long? end, int pieceLength, bool rampUp)
    {
        _window = window;
        _handle = handle;
        _session = handle.Session;
        _start = offset;
        _read = offset;
        _next = offset;
        _end = end is 0 ? null : end;
        _pieceLength = Math.Min(pieceLength, _session.Hello.MaxReadLength);
        _rampUp = rampUp;
    }

    private bool IsWaiting => _first is not null || _ahead.Count > 0;

    // The file's next bytes, or null at its end. Neither the end nor a refusal is final: a later call asks there again, for one
    // piece. A call that was cancelled loses nothing.
    public async ValueTask<SftpReply?> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        while (true)
        {
            AskAhead();
            if (!IsWaiting && !await TryAskAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            Piece piece = _first ?? _ahead.Peek();
            SftpReply reply = await piece.Call.Answer.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (reply.Type == SftpMessageType.Status)
            {
                Stop(reply);
                return null;
            }

            int count = reply.Body.Length;
            if (count < piece.Length)
            {
                await AskForRestAsync(piece, reply, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                RemoveHead();
            }

            _wasEmpty = count == 0;
            if (count > 0)
            {
                _read += count;
                return reply;
            }

            reply.Dispose();
        }
    }

    // Gives up what was asked for. Its room comes back as the answers arrive, or at once for those that are here. A later
    // ReadAsync goes on where the last one stopped.
    public void Abandon()
    {
        _first?.Call.Abandon();
        _first = null;
        while (_ahead.TryDequeue(out Piece piece))
        {
            piece.Call.Abandon();
        }

        _next = _read;
        _wasEmpty = false;
    }

    public ValueTask DisposeAsync()
    {
        Abandon();
        return ValueTask.CompletedTask;
    }

    // Asks for what can be had without waiting.
    private void AskAhead()
    {
        int length = NextLength();
        while (MayAsk(length) && _window.TryTake(length))
        {
            if (!_session.TryTakePlace())
            {
                _window.Give(length);
                return;
            }

            if (AskNext(length).Answer.IsFaulted)
            {
                // The session has ended. Every request fails at once there and gives its room back, so the window stops nothing.
                return;
            }

            length = NextLength();
        }
    }

    // The one wait for room, when nothing is asked for and so nothing is held. False where no file can go on.
    private async ValueTask<bool> TryAskAsync(CancellationToken cancellationToken)
    {
        int length = NextLength();
        if (length == 0)
        {
            return false;
        }

        await _window.TakeAsync(length, cancellationToken).ConfigureAwait(false);
        try
        {
            await _session.TakePlaceAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _window.Give(length);
            throw;
        }

        AskNext(length);
        return true;
    }

    // An answer has fewer bytes than were asked for where the file ends, where the server never gives more, or where it had no
    // more at hand. The rest goes out under the room that it has already. It waits for a place alone, and a place comes back
    // with every answer that arrives, used or not.
    private async ValueTask AskForRestAsync(Piece piece, SftpReply reply, CancellationToken cancellationToken)
    {
        int count = reply.Body.Length;
        if (count == 0 && _wasEmpty)
        {
            Abandon();
            var cause = new RemoteProtocolException(
                "The SFTP server has answered a READ twice without a byte and without saying that the file ends.",
                _session.Settings.Endpoint
            );
            _session.Fail(cause);
            throw cause;
        }

        await _session.TakePlaceAsync(cancellationToken).ConfigureAwait(false);
        RemoveHead();
        int rest = piece.Length - count;
        reply.KeepShare(rest);
        _first = Ask(piece.Offset + count, rest);
        if (count > 0)
        {
            _pieceLength = Math.Min(_pieceLength, Math.Max(count, SmallestPiece));
        }
    }

    // A STATUS in place of bytes is the end of the file or a refusal. What was asked for behind it is of no use then.
    private void Stop(SftpReply status)
    {
        RemoveHead();
        Abandon();
        _end = _read;
        using (status)
        {
            ReadOnlySpan<byte> body = status.Body.Span;
            RemoteEndpoint? endpoint = _session.Settings.Endpoint;
            if (SftpAnswers.Code(body, endpoint) != SftpError.EndOfFile)
            {
                throw SftpAnswers.Refusal(body, "read", _handle.Path, endpoint);
            }
        }
    }

    private bool MayAsk(int length)
    {
        if (length == 0 || !IsWaiting)
        {
            return length > 0;
        }

        if (_next > _end)
        {
            return false;
        }

        return (_end is not null && !_rampUp) || _next + length - _read <= _read - _start;
    }

    // Exact before the end. Never past the last offset there is, where it is 0.
    private int NextLength()
    {
        long end = _end is { } known && known > _next ? known : long.MaxValue;
        return (int)Math.Min(_pieceLength, end - _next);
    }

    private SftpCall AskNext(int length)
    {
        Piece piece = Ask(_next, length);
        _ahead.Enqueue(piece);
        _next += length;
        return piece.Call;
    }

    // The place and the room are taken.
    private Piece Ask(long offset, int length)
    {
        ReadOnlySpan<byte> handle = _handle.Value.Span;
        SftpMessage request = new SftpMessage(SftpMessageType.Read, handle.Length + (2 * sizeof(uint)) + sizeof(ulong))
            .Bytes(handle)
            .UInt64((ulong)offset)
            .UInt32((uint)length);
        return new Piece(_session.Start(request, SftpMessageType.Data, length, _window, length), offset, length);
    }

    private void RemoveHead()
    {
        if (_first is null)
        {
            _ahead.Dequeue();
        }

        _first = null;
    }

    private readonly record struct Piece(SftpCall Call, long Offset, int Length);
}
