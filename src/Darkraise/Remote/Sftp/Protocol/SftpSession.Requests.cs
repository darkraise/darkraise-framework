using System.Globalization;

namespace Darkraise.Remote.Sftp.Protocol;

// What callers ask of a session. A request has a place from when it is sent until its answer has come, whether somebody waits
// for that or not, so the open ones stay below MaxSftpRequests against a silent server as well.
internal sealed partial class SftpSession
{
    // Guarded by the lock. Who waits for a place, in the order in which they came. While somebody does, none is free.
    private readonly LinkedList<Turn> _turns = new();
    private int _placesTaken;
    private uint _nextId = 1;

    // For the ids at the end of their range, which no test could count up to.
    internal uint NextIdForTests
    {
        set
        {
            lock (_gate)
            {
                _nextId = value;
            }
        }
    }

    // Takes a place for the Start that follows. False when none is free. A session that has ended always has one, and there Start
    // tells why it ended.
    public bool TryTakePlace()
    {
        lock (_gate)
        {
            return TryTakePlaceLocked();
        }
    }

    // The same, but it waits, and those who wait are served in their order. A cancelled wait has taken nothing.
    public ValueTask TakePlaceAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        Turn turn;
        lock (_gate)
        {
            if (TryTakePlaceLocked())
            {
                return ValueTask.CompletedTask;
            }

            turn = new Turn(this);
            _turns.AddLast(turn.Node);
        }

        return new ValueTask(WaitForPlaceAsync(turn, cancellationToken));
    }

    // Sends a request. Its place, and its share of the window, were taken by the caller. They come back with the answer, or here
    // when this throws. `answer` is the type that is due, and a STATUS may come instead: a refusal, or the end of a file or a
    // directory. `maxData` is what a READ asks for. On a session that has ended the call has failed already.
    public SftpCall Start(SftpMessage request, SftpMessageType answer, int maxData = 0, SftpWindow? window = null, int share = 0)
    {
        var call = new SftpCall(this, answer, maxData, window, share);
        try
        {
            ExpectSendable(request);
        }
        catch
        {
            request.Release();
            call.GiveShare();
            GivePlace();
            throw;
        }

        Launch(call, request, needsPlace: false);
        return call;
    }

    // Sends a request once it has a place, and waits for the answer. Requests leave in the order of these calls, also when places
    // are short, so a caller may send several that build on each other and wait for them afterwards.
    public Task<SftpReply> CallAsync(SftpMessage request, SftpMessageType answer, CancellationToken cancellationToken) =>
        CallAsync(request, answer, mustLeave: false, cancellationToken);

    // CallAsync, and `read` for the answer, which may not keep the span. A refusal is thrown as an SftpException, in which
    // `operation` ends the words "The server refused to". What `read` throws is a breach of the protocol and ends the session.
    public Task<T> AskAsync<T>(
        SftpMessage request,
        SftpMessageType answer,
        Func<ReadOnlySpan<byte>, T> read,
        string operation,
        string? path,
        CancellationToken cancellationToken
    ) => ReadAsync(CallAsync(request, answer, cancellationToken), read, operation, path);

    // Closes a handle and waits for the answer, for a server may say only here that a write has failed. The CLOSE leaves in its
    // turn in any case, also when the caller stops waiting before that.
    public Task CloseHandleAsync(ReadOnlyMemory<byte> handle, string path, CancellationToken cancellationToken) =>
        ReadAsync(
            CallAsync(CloseRequest(handle.Span), SftpMessageType.Status, mustLeave: true, cancellationToken),
            static _ => true,
            "close",
            path
        );

    // Sends a request that nobody waits for. It leaves at once, with a place of its own when none is free, and so in front of the
    // calls that wait for one, but never in front of what has left. The log hears when it is refused.
    public void Post(SftpMessage request)
    {
        try
        {
            ExpectSendable(request);
        }
        catch
        {
            request.Release();
            throw;
        }

        PostLater(request);
        _sender.Flush();
    }

    // Opens a file. Without `permissions` the server chooses those of a new one. When a new file finds its name taken, a server
    // says no more than "failure", so an LSTAT tells that apart. It sees a link that leads nowhere, too.
    public async Task<SftpHandle> OpenHandleAsync(
        string path,
        SftpOpenFlags flags,
        UnixFileMode? permissions,
        CancellationToken cancellationToken
    )
    {
        SftpAttributes? attributes = permissions is null ? null : new SftpAttributes { Permissions = permissions };
        SftpMessage request = new SftpMessage(SftpMessageType.Open).Path(path).UInt32((uint)flags).Attributes(attributes);
        try
        {
            byte[] handle = await AskAsync(
                    request,
                    SftpMessageType.Handle,
                    body => SftpAnswers.Handle(body, Settings.Endpoint),
                    "open",
                    path,
                    cancellationToken
                )
                .ConfigureAwait(false);
            return new SftpHandle(this, path, handle);
        }
        catch (SftpException e)
            when (flags.HasFlag(SftpOpenFlags.Exclusive) && e.Reason is SftpError.Failure or SftpError.FileAlreadyExists)
        {
            if (!await ExistsAsync(path, cancellationToken).ConfigureAwait(false))
            {
                throw;
            }

            throw new SftpException(
                $"\"{RemoteText.Escape(path, path.Length)}\" already exists on the server.",
                SftpError.FileAlreadyExists,
                path,
                Settings.Endpoint,
                e.ServerMessage
            );
        }
    }

    // `mustLeave`: the request is sent in its turn even when the wait for it was cancelled before.
    private async Task<SftpReply> CallAsync(
        SftpMessage request,
        SftpMessageType answer,
        bool mustLeave,
        CancellationToken cancellationToken
    )
    {
        var call = new SftpCall(this, answer, maxData: 0, window: null, share: 0);
        try
        {
            if (!mustLeave)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            ExpectSendable(request);
        }
        catch
        {
            request.Release();
            throw;
        }

        Turn? turn = Launch(call, request, needsPlace: true);
        try
        {
            return await call.Answer.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Without a place it was not sent, and then it never is.
            if (mustLeave || turn is null || !TryWithdraw(turn))
            {
                call.Abandon();
            }

            throw;
        }
    }

    private async Task<T> ReadAsync<T>(Task<SftpReply> answer, Func<ReadOnlySpan<byte>, T> read, string operation, string? path)
    {
        using SftpReply reply = await answer.ConfigureAwait(false);
        ReadOnlyMemory<byte> body = reply.Body;
        if (reply.Type == SftpMessageType.Status && SftpAnswers.Code(body.Span, Settings.Endpoint) != SftpError.None)
        {
            throw SftpAnswers.Refusal(body.Span, operation, path, Settings.Endpoint);
        }

        try
        {
            return read(body.Span);
        }
        catch (Exception e)
        {
            RemoteProtocolException breach = BreachFrom(e);
            End(breach);
            if (ReferenceEquals(breach, e))
            {
                throw;
            }

            throw breach;
        }
    }

    // Whether something has the name. A server that refuses to say so leaves its first answer as all there is.
    private async Task<bool> ExistsAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            await AskAsync(
                    new SftpMessage(SftpMessageType.LStat).Path(path),
                    SftpMessageType.Attributes,
                    static _ => true,
                    "read the attributes of",
                    path,
                    cancellationToken
                )
                .ConfigureAwait(false);
            return true;
        }
        catch (SftpException)
        {
            return false;
        }
    }

    // What is wrong with a request shows here, before it has taken anything. Sealing it again later cannot fail.
    private void ExpectSendable(SftpMessage request)
    {
        int length = request.Seal(0).Length;
        int limit = Hello.MaxRequestLength;
        if (length > limit)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The request would have {length} bytes, and the server takes {limit} at the most. The path is too long."
                )
            );
        }
    }

    // Sends the request, or has it wait for its place, and then the result is what waits there. On a session that has ended the
    // call fails.
    private Turn? Launch(SftpCall call, SftpMessage request, bool needsPlace)
    {
        Task<SftpReply>? end;
        lock (_gate)
        {
            end = _end;
            if (end is null)
            {
                if (needsPlace && !TryTakePlaceLocked())
                {
                    var turn = new Turn(this, call, request);
                    _turns.AddLast(turn.Node);
                    return turn;
                }

                SendLocked(call, request);
            }
        }

        if (end is null)
        {
            _sender.Flush();
        }
        else
        {
            request.Release();
            call.Fail(end);
        }

        return null;
    }

    // Post for the receive loop, which has the message leave later.
    private void PostLater(SftpMessage request)
    {
        var call = new SftpCall(this, SftpMessageType.Status, maxData: 0, window: null, share: 0) { IsPosted = true };
        lock (_gate)
        {
            if (_end is null)
            {
                _placesTaken++;
                SendLocked(call, request);
                return;
            }
        }

        request.Release();
    }

    // Queues a request that has its place. The ids start again when they are used up, and one may still be open then.
    private void SendLocked(SftpCall call, SftpMessage request)
    {
        while (_calls.ContainsKey(_nextId))
        {
            _nextId++;
        }

        ReadOnlyMemory<byte> bytes = request.Seal(_nextId);
        call.Id = _nextId++;
        call.RequestType = (SftpMessageType)bytes.Span[SftpSessionReceiver.TypeOffset];
        call.StartedAt = Settings.Time.GetTimestamp();
        _calls.Add(call.Id, call);
        _sender.Enqueue(request, bytes);
    }

    private bool TryTakePlaceLocked()
    {
        if (_end is not null)
        {
            return true;
        }

        if (_placesTaken >= Settings.Limits.MaxSftpRequests)
        {
            return false;
        }

        _placesTaken++;
        return true;
    }

    private void GivePlace()
    {
        lock (_gate)
        {
            GivePlaceLocked();
        }

        _sender.Flush();
    }

    // A place goes to whoever has waited longest. A request that waited is queued right here: when its caller did that, on a
    // thread of his own, a later one could come before it.
    private void GivePlaceLocked()
    {
        _placesTaken--;
        while (_placesTaken < Settings.Limits.MaxSftpRequests && _turns.First is { Value: { } turn })
        {
            _turns.RemoveFirst();
            _placesTaken++;
            if (turn.Call is not null && turn.Request is not null)
            {
                SendLocked(turn.Call, turn.Request);
            }

            turn.TrySetResult();
        }
    }

    private static async Task WaitForPlaceAsync(Turn turn, CancellationToken cancellationToken)
    {
        using (cancellationToken.UnsafeRegister(static (state, token) => ((Turn)state!).Cancel(token), turn))
        {
            await turn.Task.ConfigureAwait(false);
        }
    }

    // False when the turn has come already, or the session has ended.
    private bool TryWithdraw(Turn turn)
    {
        lock (_gate)
        {
            if (turn.Node.List is null)
            {
                return false;
            }

            _turns.Remove(turn.Node);
        }

        turn.Request?.Release();
        return true;
    }

    private static SftpMessage CloseRequest(ReadOnlySpan<byte> handle) => new SftpMessage(SftpMessageType.Close).Bytes(handle);

    // Somebody who waits for a place: a request, which leaves as soon as it has one, or a caller who is told and then starts one.
    private sealed class Turn : TaskCompletionSource
    {
        private readonly SftpSession _session;

        public Turn(SftpSession session, SftpCall? call = null, SftpMessage? request = null)
            : base(TaskCreationOptions.RunContinuationsAsynchronously)
        {
            _session = session;
            Call = call;
            Request = request;
            Node = new LinkedListNode<Turn>(this);
        }

        public SftpCall? Call { get; }

        public SftpMessage? Request { get; }

        public LinkedListNode<Turn> Node { get; }

        public void Cancel(CancellationToken cancellationToken)
        {
            if (_session.TryWithdraw(this))
            {
                TrySetCanceled(cancellationToken);
            }
        }
    }
}
