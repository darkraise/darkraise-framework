using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp.Protocol;

// One SFTP session: the requests of any number of callers, the answers in whatever order the server gives them, and one end for
// all.
//
// Callers come on any thread. OnData and OnEnd come from the receive loop, on which everything else of the connection waits: they
// wait for nothing, run no code of a caller and let no exception out. One of them may still come after the session has closed its
// link, so both look for the end first. One lock guards who waits for what. Nobody holds it while he calls the link or the
// logger, for a link may bring an answer on the same stack.
[Experimental("DRREMOTE001")]
internal sealed partial class SftpSession : IRemoteByteSink, IAsyncDisposable
{
    // How long a link that has failed or ended gets to say why.
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(1);

    private readonly SftpSessionReceiver _receiver;
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private SftpHello? _hello;
    private Task _closing = Task.CompletedTask;

    // In ticks. Only the receive loop writes it.
    private long _roundTrip = TimeSpan.MaxValue.Ticks;

    // What follows is guarded by the lock. Whoever waits goes on elsewhere, so he may be told under it.
    private readonly Lock _gate = new();
    private readonly SftpSessionSender _sender;
    private readonly Dictionary<uint, SftpCall> _calls = [];
    private ISftpLink? _link;

    // What every call gets once the session has ended, and null until then: a task that has failed with the cause. It is set once
    // and is the same for all, because each task that got the exception anew would add to the trace of that one instance.
    private volatile Task<SftpReply>? _end;

    // A session that is past its opening.
    public SftpSession(ISftpLink link, SftpSessionSettings settings, SftpHello hello)
        : this(settings, hello)
    {
        _link = link;
        _sender.Attach(link);
    }

    private SftpSession(SftpSessionSettings settings, SftpHello? hello)
    {
        Settings = settings;
        _hello = hello;
        _isOpening = hello is null;
        _receiver = new SftpSessionReceiver(this, isGreeted: hello is not null);
        _sender = new SftpSessionSender(_gate, settings, OnWriteFailed);
    }

    public SftpSessionSettings Settings { get; }

    public SftpHello Hello => _hello ?? throw new InvalidOperationException("The server has not answered INIT yet.");

    // The shortest time from the start of a request to the header of its answer, and TimeSpan.MaxValue before the first one.
    public TimeSpan RoundTrip => new(Volatile.Read(ref _roundTrip));

    // Completes when this side disposes the session, and faults with any other end of it. Nobody has to await it.
    public Task Completion => _completion.Task;

    internal bool HasEnded => _end is not null;

    public void OnData(ReadOnlySpan<byte> data)
    {
        if (HasEnded)
        {
            return;
        }

        try
        {
            _receiver.Take(data);

            // What the answers have set free: requests that waited for a place, and the CLOSE of a handle that came too late. It
            // leaves only here, because a link that answers on this stack would bring its bytes in front of the rest of these.
            _sender.Flush();
        }
        catch (Exception e)
        {
            End(BreachFrom(e));
        }
    }

    public void OnEnd(RemoteException? cause)
    {
        if (HasEnded)
        {
            return;
        }

        if (cause is null)
        {
            if (!_version.Task.IsCompleted)
            {
                // Never back to false, for a write that has failed may lead here as well, on another thread.
                _hasEndedUnanswered = true;
            }

            cause = new RemoteConnectionException("The server ended the SFTP session.", isTransient: true, Settings.Endpoint);
        }

        End(cause);
    }

    // Ends the session over an answer that its caller could not accept. The first end is the one that counts.
    public void Fail(RemoteException cause) => End(cause);

    // Closes the session, for the server too, and waits for nobody.
    public ValueTask DisposeAsync()
    {
        End(null);
        return new ValueTask(Volatile.Read(ref _closing));
    }

    // The call that an answer is for, as soon as its header is there. Null when no open request has the id. On the receive loop.
    internal SftpCall? FindCall(uint id)
    {
        SftpCall? call;
        lock (_gate)
        {
            _calls.TryGetValue(id, out call);
        }

        if (call is not null)
        {
            long time = Settings.Time.GetElapsedTime(call.StartedAt).Ticks;
            if (time < _roundTrip)
            {
                Volatile.Write(ref _roundTrip, time);
            }
        }

        return call;
    }

    // An answer that is there whole, on the receive loop. `body` is its own now, and null when nobody wants it.
    internal void OnAnswer(SftpCall call, SftpMessageType type, byte[]? body, int length)
    {
        lock (_gate)
        {
            if (!_calls.Remove(call.Id))
            {
                // The session has ended meanwhile, and the call with it.
                return;
            }

            GivePlaceLocked();
        }

        if (body is null)
        {
            call.GiveShare();
            return;
        }

        int share = call.Share;
        if (call.AnswerType == SftpMessageType.Status && share > length)
        {
            // A WRITE has arrived, so whoever waits for its room gets it, however late the answer is read. The answer itself counts
            // for as long as it is kept: a server may put a long text into it. A READ that gets a STATUS keeps its room until its
            // reader comes to it: behind the end of a file that is shorter than expected he would ask without end otherwise.
            call.Window?.Give(share - length);
            share = length;
        }

        var reply = new SftpReply(type, body, length, call.Window, share);
        if (call.IsPosted)
        {
            SftpLog.PostAnswered(Settings, call.RequestType, reply.Body.Span);
            reply.Dispose();
        }
        else if (!call.TrySetResult(reply))
        {
            DiscardLate(reply);
        }
    }

    // An answer that had come when its caller abandoned it.
    internal void Discard(SftpReply reply)
    {
        DiscardLate(reply);
        _sender.Flush();
    }

    // Nobody takes the answer. A handle in it would stay open for as long as the session does, so it is closed.
    private void DiscardLate(SftpReply reply)
    {
        using (reply)
        {
            if (reply.Type != SftpMessageType.Handle)
            {
                return;
            }

            try
            {
                PostLater(CloseRequest(SftpAnswers.Handle(reply.Body.Span, Settings.Endpoint)));
            }
            catch (RemoteProtocolException e)
            {
                End(e);
            }
        }
    }

    // `failure` is null when this side closes the session. The first end is the one that counts.
    private void End(RemoteException? failure)
    {
        Exception cause = failure ?? (Exception)new ObjectDisposedException(nameof(SftpClient));
        Task<SftpReply> end = Task.FromException<SftpReply>(cause);

        // Nobody may ask anything after the end.
        _ = end.Exception;
        SftpCall[] calls;
        Turn[] turns;
        ISftpLink? link;
        lock (_gate)
        {
            if (_end is not null)
            {
                return;
            }

            _end = end;
            calls = [.. _calls.Values];
            turns = [.. _turns];
            _calls.Clear();
            _turns.Clear();
            _sender.Stop();

            // OpenAsync closes the link of an opening that has failed, for it may have to ask it why first.
            link = _isOpening ? null : _link;
        }

        foreach (SftpCall call in calls)
        {
            call.Fail(end);
        }

        foreach (Turn turn in turns)
        {
            turn.Call?.Fail(end);
            turn.Request?.Release();
            turn.TrySetResult();
        }

        if (link is not null)
        {
            Volatile.Write(ref _closing, CloseAsync(link));
        }

        SftpLog.Ended(Settings, failure);
        _version.TrySetException(cause);
        if (failure is null)
        {
            _completion.TrySetResult();
        }
        else
        {
            _completion.TrySetException(failure);
        }

        // Neither need be awaited by anybody.
        _ = _version.Task.Exception;
        _ = _completion.Task.Exception;
    }

    // The session has its own reason to end by now, and a link that cannot be closed properly is as good as closed.
    private static async Task CloseAsync(ISftpLink link)
    {
        try
        {
            await link.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception) { }
    }

    private void OnWriteFailed(Exception error) => _ = EndAfterWriteAsync(error);

    // When the server closes the channel or the connection is lost, the writes that wait there fail first. How the link has ended
    // says more than they do, so it gets a moment.
    private async Task EndAfterWriteAsync(Exception error)
    {
        Task<TerminalExit> completion = _link!.Completion;
        Task ended = completion.WaitAsync(Grace, Settings.Time);
        await ended.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _ = ended.Exception;
        if (completion.IsCompletedSuccessfully)
        {
            OnEnd(null);
            return;
        }

        End(
            completion.Exception?.InnerException as RemoteException
                ?? error as RemoteException
                ?? new RemoteConnectionException(
                    "Nothing more can be sent to the SFTP server.",
                    isTransient: true,
                    Settings.Endpoint,
                    error
                )
        );
    }

    private RemoteProtocolException BreachFrom(Exception error) =>
        error as RemoteProtocolException
        ?? new RemoteProtocolException("The SFTP server's answer could not be read.", Settings.Endpoint, error);
}
