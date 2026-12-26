using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Ssh.Channels;

namespace Darkraise.Remote.Testing;

// One session of a scripted SFTP server over SftpPeerFiles: OpenSSH's sftp-server, unless its habits or its script say
// otherwise.
//
// One thread at a time does the work: it hands the sink what is on its way and serves the next request when nothing is. Without
// a loop of the server's own that is the thread that brought the work, inside its call. A call that finds somebody at it, on
// another thread or further up its own stack, leaves its work to him. Nobody holds the lock while the sink or the script runs.
[Experimental("DRREMOTE001")]
internal sealed class SftpServerPeer : ISftpLink
{
    // An answer of the server's own reaches the sink in pieces, as a channel's packets would cut it.
    private const int PieceLength = 32_768;

    // How a loop tells that the client has no more to ask for the moment: so many turns of the thread pool brought nothing.
    private const int QuietTurns = 16;
    private const int MostTurns = 1_000;

    private readonly IRemoteByteSink _sink;
    private readonly Func<SftpPeerRequest, SftpPeerAnswer?>? _script;
    private readonly SftpServerPeerProgram _program;
    private readonly TaskCompletionSource<TerminalExit> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Wakes the loop. Null: there is none.
    private readonly AsyncSignal? _wake;

    // What follows is guarded by the lock.
    private readonly Lock _gate = new();
    private readonly SftpServerPeerInbox _inbox;
    private readonly SftpServerPeerSchedule _schedule;
    private readonly List<SftpPeerRequest> _requests = [];

    // Calls of the sink that are due, in their order.
    private readonly Queue<Action> _outgoing = new();
    private long _inFlight;
    private long _mostInFlight;
    private bool _isWorking;

    // End was called, with this cause.
    private bool _isEnding;
    private RemoteException? _cause;

    // The sink hears of the end, or has.
    private bool _isOver;
    private bool _isDisposed;

    private SftpServerPeer(IRemoteByteSink sink, SftpPeerFiles files, SftpServerPeerOptions options)
    {
        _sink = sink;
        _script = options.Script;
        _program = new SftpServerPeerProgram(files, options);
        _inbox = new SftpServerPeerInbox(_program);
        _schedule = new SftpServerPeerSchedule(options.Habits);
        if (options.OwnLoop || _schedule.Reorders)
        {
            _wake = new AsyncSignal();
            _ = LoopAsync(_wake);
        }
    }

    // Completes when the session has ended: with the exit that End was given, or an empty one after DisposeAsync. Faults with the
    // cause of End.
    public Task<TerminalExit> Completion => _completion.Task;

    // Every message that has arrived so far, INIT first, in the order of the wire. A copy.
    public IReadOnlyList<SftpPeerRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    // Handles that the client was given and has not closed. The end of the session does not change the number.
    public int OpenHandles => _program.Handles.Count;

    // The most bytes that READs had asked for and WRITEs had brought at one time without their answer.
    public long MostInFlight
    {
        get
        {
            lock (_gate)
            {
                return _mostInFlight;
            }
        }
    }

    // What SftpSession.OpenAsync takes. Each call starts a session, and `opened` has it before the link is handed out.
    public static Func<IRemoteByteSink, CancellationToken, Task<ISftpLink>> Open(
        SftpPeerFiles files,
        SftpServerPeerOptions? options = null,
        Action<SftpServerPeer>? opened = null
    )
    {
        ArgumentNullException.ThrowIfNull(files);
        return (sink, cancellationToken) =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled<ISftpLink>(cancellationToken);
            }

            var peer = new SftpServerPeer(sink, files, options ?? new SftpServerPeerOptions());
            opened?.Invoke(peer);
            return Task.FromResult<ISftpLink>(peer);
        };
    }

    // Without settings: peer.test:22, SSH-2.0-OpenSSH_10.6, the limits' defaults, no logger and the time of the options. With the
    // habit DraftSymlinkOrder the server is AsyncSSH by its name, for by that a client knows the order.
    public static async Task<(SftpClient Client, SftpServerPeer Peer)> ConnectAsync(
        SftpPeerFiles files,
        SftpServerPeerOptions? options = null,
        SftpSessionSettings? settings = null
    )
    {
        options ??= new SftpServerPeerOptions();
        settings ??= new SftpSessionSettings(
            new RemoteEndpoint("peer.test", 22),
            options.Habits.HasFlag(SftpServerHabits.DraftSymlinkOrder) ? "SSH-2.0-AsyncSSH_2.21.0" : "SSH-2.0-OpenSSH_10.6",
            RemoteLimits.Default,
            Logger: null,
            options.Time
        );
        SftpServerPeer? peer = null;
        SftpClient client = await SftpClient
            .OpenAsync(Open(files, options, opened => peer = opened), settings, CancellationToken.None)
            .ConfigureAwait(false);
        return (client, peer!);
    }

    // A program of an SshServerPeer: serves its `sftp` subsystem until the client's end of input. The cause of End ends the whole
    // connection, and so does a client that breaks the protocol.
    public static async Task ServeAsync(PeerSession session, SftpPeerFiles files, SftpServerPeerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(files);
        var outbox = new SftpServerPeerOutbox(session.Output);
        await using var peer = new SftpServerPeer(outbox, files, options ?? new SftpServerPeerOptions());
        _ = peer.ReadAsync(session.Input, outbox);
        await outbox.WriteAllAsync().ConfigureAwait(false);
        TerminalExit exit = await peer.Completion.ConfigureAwait(false);
        if (exit.Signal is { } signal)
        {
            await session.ExitBySignalAsync(signal).ConfigureAwait(false);
        }
        else if (exit.ExitCode is { } code)
        {
            await session.ExitAsync((uint)code).ConfigureAwait(false);
        }
    }

    // Any number of calls beside one another. A message may be cut anywhere, and the bytes are copied. After the session's end
    // it throws the cause of End, after DisposeAsync an ObjectDisposedException.
    public ValueTask WriteAsync(ReadOnlyMemory<byte> data)
    {
        lock (_gate)
        {
            if (_isDisposed)
            {
                return ValueTask.FromException(new ObjectDisposedException(GetType().FullName));
            }

            if (_isEnding)
            {
                return ValueTask.FromException(
                    _cause
                        ?? new SshChannelException("The server has closed the channel.", SshChannelError.Closed, endpoint: null)
                );
            }

            ReadOnlySpan<byte> rest = data.Span;
            while (_inbox.Take(ref rest) is { } request)
            {
                if (_requests.Count == 0 && request.Type != SftpMessageType.Init)
                {
                    request.Breach = $"{request.Type} came before INIT.";
                }

                _requests.Add(request);
                _schedule.Add(request);
                _inFlight += request.Share;
                _mostInFlight = Math.Max(_mostInFlight, _inFlight);
            }
        }

        Run();
        return ValueTask.CompletedTask;
    }

    // Bytes for the sink, in one call of its OnData, behind what is on its way already.
    public void Send(ReadOnlySpan<byte> bytes)
    {
        byte[] copy = bytes.ToArray();
        Post(() => Say(copy));
    }

    // The channel's end behind what is on its way: OnEnd(cause), then Completion. Null: the server's program ended by itself,
    // with this exit. What the server has not begun to do by then it never does.
    public void End(RemoteException? cause, TerminalExit exit = default)
    {
        lock (_gate)
        {
            if (_isEnding || _isDisposed)
            {
                return;
            }

            _isEnding = true;
            _cause = cause;
            _schedule.Stop();
            while (_schedule.TakeAnswer() is { } answer)
            {
                _outgoing.Enqueue(answer);
            }

            _outgoing.Enqueue(() => Finish(cause, exit));
        }

        Run();
    }

    // As a channel's: nothing reaches the sink any more, but for a call that is running.
    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            _isDisposed = true;
            _outgoing.Clear();
            if (!_isOver)
            {
                _completion.TrySetResult(default);
            }
        }

        _wake?.Set();
        return ValueTask.CompletedTask;
    }

    private void Run()
    {
        if (_wake is null)
        {
            Work();
        }
        else
        {
            _wake.Set();
        }
    }

    private async Task LoopAsync(AsyncSignal wake)
    {
        bool goesOn = true;
        while (goesOn)
        {
            await wake.WaitAsync().ConfigureAwait(false);
            if (_schedule.Reorders)
            {
                await GatherAsync().ConfigureAwait(false);
            }

            Work();
            lock (_gate)
            {
                goesOn = !_isOver && !_isDisposed;
            }
        }
    }

    // Only requests that wait together can change places, so the client gets the chance to send all it has. A pool that is slow
    // to come round costs some of the disorder and nothing else.
    private async Task GatherAsync()
    {
        int seen = -1;
        int quiet = 0;
        for (int turn = 0; turn < MostTurns && quiet < QuietTurns; turn++)
        {
            await Task.Yield();
            int count;
            lock (_gate)
            {
                count = _schedule.WaitingCount;
            }

            quiet = count == seen ? quiet + 1 : 0;
            seen = count;
        }
    }

    private void Work()
    {
        lock (_gate)
        {
            if (_isWorking)
            {
                return;
            }

            _isWorking = true;
        }

        while (TakeWork() is { } work)
        {
            try
            {
                work();
            }
            catch (Exception e)
            {
                End(CauseOf(e));
            }
        }
    }

    // What is due first is on its way to the sink. Null: there is nothing, and whoever brings something from now on works
    // himself.
    private Action? TakeWork()
    {
        lock (_gate)
        {
            if (!_isDisposed)
            {
                if ((_outgoing.TryDequeue(out Action? send) ? send : _schedule.TakeAnswer()) is { } due)
                {
                    return due;
                }

                if (_schedule.TakeRequest() is { } request)
                {
                    return () => Serve(request);
                }

                if (_inbox.Breach is { } breach && !_isEnding)
                {
                    return () => throw BreachOf(breach);
                }
            }

            _isWorking = false;
            return null;
        }
    }

    private void Serve(SftpPeerRequest request)
    {
        if (request.Breach is { } breach)
        {
            throw BreachOf(breach);
        }

        SftpPeerAnswer? scripted = _script?.Invoke(request);
        lock (_gate)
        {
            // By the script. Had it called End, this one was not begun with.
            if (_isEnding || _isDisposed)
            {
                return;
            }
        }

        if (scripted is null)
        {
            SftpPeerReply reply = request.Carry();
            Answer(request, () => Say(request, reply));
        }
        else if (scripted.After is { IsCompleted: false } after)
        {
            // It has given up its turn, so that later answers need not wait for it.
            Answer(request, static () => { });
            _ = SayLaterAsync(request, scripted, after);
        }
        else
        {
            Answer(request, () => Say(request, scripted));
        }
    }

    private void Answer(SftpPeerRequest request, Action send)
    {
        lock (_gate)
        {
            if (!_isEnding)
            {
                _schedule.Answer(request, send);
            }
        }
    }

    private async Task SayLaterAsync(SftpPeerRequest request, SftpPeerAnswer answer, Task after)
    {
        await after.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Post(() => Say(request, answer));
    }

    private void Post(Action send)
    {
        lock (_gate)
        {
            if (_isEnding || _isDisposed)
            {
                return;
            }

            _outgoing.Enqueue(send);
        }

        Run();
    }

    private void Say(SftpPeerRequest request, SftpPeerReply reply)
    {
        ReadOnlyMemory<byte> rest = reply.Message;
        while (rest.Length > PieceLength)
        {
            Say(rest[..PieceLength]);
            rest = rest[PieceLength..];
        }

        Settle(request);
        Say(rest);
        reply.Release();
    }

    private void Say(SftpPeerRequest request, SftpPeerAnswer answer)
    {
        for (int i = 0; i < answer.Bytes.Count; i++)
        {
            if (i == answer.Bytes.Count - 1)
            {
                Settle(request);
            }

            Say(answer.Bytes[i]);
        }
    }

    // Its bytes are no longer in flight. That is so before the last piece is handed over, for the client may ask for the next
    // ones from inside that call.
    private void Settle(SftpPeerRequest request)
    {
        lock (_gate)
        {
            _inFlight -= request.Share;
        }
    }

    private void Say(ReadOnlyMemory<byte> bytes)
    {
        lock (_gate)
        {
            if (_isDisposed)
            {
                return;
            }
        }

        _sink.OnData(bytes.Span);
    }

    private void Finish(RemoteException? cause, TerminalExit exit)
    {
        lock (_gate)
        {
            if (_isDisposed)
            {
                return;
            }

            _isOver = true;
        }

        try
        {
            _sink.OnEnd(cause);
        }
        catch (Exception e)
        {
            cause = CauseOf(e);
        }

        if (cause is null)
        {
            _completion.TrySetResult(exit);
            return;
        }

        _completion.TrySetException(cause);
        // Nobody has to look at it.
        _ = _completion.Task.Exception;
    }

    private static RemoteProtocolException BreachOf(string what) => new($"The client broke the protocol: {what}");

    // Of what the script or the sink has thrown.
    private static RemoteException CauseOf(Exception error) =>
        error as RemoteException
        ?? new RemoteException($"The scripted server failed: {error.Message}", isTransient: false, innerException: error);

    // Reads what a client sends until it ends or the session does.
    private async Task ReadAsync(Stream input, SftpServerPeerOutbox outbox)
    {
        byte[] buffer = new byte[16_384];
        try
        {
            int count;
            while ((count = await input.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                await WriteAsync(buffer.AsMemory(0, count)).ConfigureAwait(false);
                await outbox.WaitForRoomAsync().ConfigureAwait(false);
            }

            End(cause: null, new TerminalExit(0));
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // The session has ended by something else.
        }
    }
}
