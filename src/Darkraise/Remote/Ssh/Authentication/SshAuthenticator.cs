using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh.Authentication;

// Logs a user in over a packet link (RFC 4252, RFC 4256) and hands the link to the layer behind the login.
//
// Two flows meet here. The walk, on the flow of the connect, writes the messages, reads the answers and asks the application.
// The link's loops call OnPacket and TakePacket. Between them lie one message with its answer and the banners, guarded by
// _gate, and one signal that wakes the walk: for an answer, a banner, the end of the link, a cancellation, a limit that ran
// out, the end of a callback. After each wake the walk looks at all of these, so it does not matter which one it was.
//
// An answer belongs to the message that waits for it. One that nothing waits for, or that this message does not have, ends the
// connection: a server that says "success" out of turn must not find a client that believes it.
//
// No code of the application runs under the lock or on a loop, and none holds up the end of the login: see RunBesideAsync.
[Experimental("DRREMOTE001")]
internal sealed class SshAuthenticator : ISshPacketHandler, IDisposable
{
    // RFC 4253 section 6.1: the payload that every implementation takes. Only the data of a channel may be longer. Who offers a
    // certificate looks at it before he sends, because one that is too long is no reason to end the login.
    public const int MaxMessageLength = 32_768;

    // How long the application has to take the last banners of a link that has closed: a callback that never returns must not
    // keep the login.
    private static readonly TimeSpan LastBannersTime = TimeSpan.FromSeconds(5);

    // The way of one message. The walk takes the steps from Idle to Queued and from Answered to Idle, the sending loop the one
    // to Sent and the receiving loop the one to Answered. _request is the walk's alone while the stage is Idle, and _answer
    // from the time it is there until the next message is sent.
    private enum Stage
    {
        Idle,
        Queued,
        Sent,
        Answered,
        Over,
    }

    private enum Awaited
    {
        ServiceAccept,

        // USERAUTH_FAILURE or USERAUTH_SUCCESS.
        Verdict,

        // One of those, or number 60, with which the server asks for something more.
        VerdictOrReply60,
    }

    private static readonly Action<object?> Wake = static state => ((SshAuthenticator)state!)._signal.Set();

    private readonly Lock _gate = new();
    private readonly AsyncSignal _signal = new();
    private readonly ISshPacketLink _link;
    private readonly SshAuthenticationOptions _options;
    private readonly ISshPacketHandler _next;
    private readonly CancellationToken _caller;

    // A request may hold a password: the buffer is cleared as soon as the link has taken it, and at the end.
    private readonly WireBuffer _request = new();
    private readonly WireBuffer _answer = new();
    private readonly List<string> _banners = [];
    private Stage _stage;
    private Awaited _awaited;

    // Of all banners of the login. The receiving loop's own.
    private long _bannerLength;

    // Set once the link has closed.
    private volatile RemoteException? _cause;

    private SshAuthenticator(
        ISshPacketLink link,
        SshAuthenticationOptions options,
        ISshPacketHandler next,
        CancellationToken caller
    )
    {
        _link = link;
        _options = options;
        _next = next;
        _caller = caller;
    }

    // What ended the link, or null while it is open.
    public RemoteException? Cause => _cause;

    // The limit of a round trip that ran out, or null.
    public Exception? Expired { get; private set; }

    // `next` is attached inside the OnPacket of USERAUTH_SUCCESS, so no packet falls between the two layers. The link stays its
    // owner's, who closes it after a failure; the login itself ends it only for a server that breaks the protocol.
    public static async Task<SshAuthenticationResult> AuthenticateAsync(
        ISshPacketLink link,
        SshAuthenticationOptions options,
        ISshPacketHandler next,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(next);
        using var authenticator = new SshAuthenticator(link, options, next, cancellationToken);
        using CancellationTokenRegistration cancelled = cancellationToken.UnsafeRegister(Wake, authenticator);
        link.Attach(authenticator);
        return await new SshAuthenticatorWalk(authenticator, link, options).RunAsync().ConfigureAwait(false);
    }

    public bool OnPacket(ReadOnlySpan<byte> payload)
    {
        byte number = payload[0];
        switch (number)
        {
            case SshMessage.ServiceAccept:
            case SshMessage.UserAuthFailure:
            case SshMessage.UserAuthReply60:
                if (IsAwaited(number))
                {
                    TakeAnswer(payload);
                }

                return true;
            case SshMessage.UserAuthSuccess:
                if (IsAwaited(number))
                {
                    SshAuthenticatorMessages.ReadSuccess(payload, _link.Endpoint);

                    // Before the walk hears of it, because whoever it returns to uses the next layer at once.
                    _link.Attach(_next);
                    TakeAnswer(payload);
                }

                return true;
            case SshMessage.UserAuthBanner:
                TakeBanner(payload);
                return true;
            case >= SshMessage.GlobalRequest:
                // RFC 4252 section 6.
                throw new RemoteProtocolException(
                    $"The server sent message {number}, which belongs behind the login, before the login was over.",
                    _link.Endpoint
                );
            default:
                return false;
        }
    }

    public int TakePacket(Span<byte> destination)
    {
        lock (_gate)
        {
            if (_stage != Stage.Queued)
            {
                return 0;
            }

            int length = _request.Length;
            _request.Span.CopyTo(destination);
            _request.Reset();
            _stage = Stage.Sent;
            return length;
        }
    }

    public void OnClosed(RemoteException? cause)
    {
        _cause =
            cause
            ?? new RemoteConnectionException(
                $"This side closed the connection to {_link.Endpoint} during the login.",
                isTransient: false,
                _link.Endpoint
            );
        _signal.Set();
    }

    // The walk has ended. The link may go on calling until its owner closes it, and a callback that nobody waits for any more
    // may still run.
    public void Dispose()
    {
        lock (_gate)
        {
            _stage = Stage.Over;
            _banners.Clear();
            _request.Dispose();
            _answer.Dispose();
        }
    }

    // The next message, empty, for the walk to write.
    public WireBuffer NewMessage()
    {
        _request.Reset();
        return _request;
    }

    // Asks for the login service, which comes once and before everything else.
    public async Task RequestServiceAsync()
    {
        SshAuthenticatorMessages.WriteServiceRequest(NewMessage());
        await ExchangeAsync(Awaited.ServiceAccept).ConfigureAwait(false);
        string? service = Read(static (answer, _, endpoint) => SshAuthenticatorMessages.ReadServiceAccept(answer.Span, endpoint));
        if (service is not (null or SshAuthenticatorMessages.LoginService))
        {
            throw Breach(
                new RemoteProtocolException(
                    $"The server was asked for the login and accepted the service {RemoteText.Escape(service, 64)}.",
                    _link.Endpoint
                )
            );
        }
    }

    // Sends the message and returns the number of its answer, whose content Read gives. The number 60 is an answer only where
    // `mayReply60` says so.
    public Task<byte> ExchangeAsync(bool mayReply60) => ExchangeAsync(mayReply60 ? Awaited.VerdictOrReply60 : Awaited.Verdict);

    // Reads the answer to the last message. One that breaks the protocol ends the connection.
    public T Read<T>(Func<ReadOnlyMemory<byte>, RemoteLimits, RemoteEndpoint, T> reader)
    {
        try
        {
            return reader(_answer.Memory, _link.Limits, _link.Endpoint);
        }
        catch (RemoteProtocolException e)
        {
            _link.Abort(e);
            throw;
        }
    }

    // Ends the connection because of what the server sent, and returns what the walk throws for it.
    public RemoteProtocolException Breach(RemoteProtocolException cause)
    {
        _link.Abort(cause);
        return cause;
    }

    // Runs a callback of the application, behind the banners that came before it. `discard` disposes of what the callback
    // returns when nobody waits for it any more.
    public Task<T> AskAsync<T>(Func<CancellationToken, ValueTask<T>> callback, Action<T>? discard = null) =>
        RunBehindBannersAsync(callback, discard, isCallback: true);

    // Runs work of the module's own that takes its time, with an agent or a file. Banners are shown meanwhile. Work that is
    // not done when the limit has run out is left alone too, and what comes out then is the limit's RemoteTimeoutException.
    public Task<T> RunAsync<T>(
        Func<CancellationToken, ValueTask<T>> work,
        Action<T>? discard = null,
        RemoteDeadline? limit = null
    ) => RunBehindBannersAsync(work, discard, isCallback: false, limit);

    // Shows the banners that wait. It calls the application, so it is for the flow of a callback and never for a loop.
    public void ShowBanners() => Show(TakeBanners());

    private async Task<byte> ExchangeAsync(Awaited awaited)
    {
        _caller.ThrowIfCancellationRequested();
        if (_request.Length > MaxMessageLength)
        {
            throw new ArgumentException(
                "The user name, a password or an answer is too long: a message of the login holds 32,768 bytes at most."
            );
        }

        using var deadline = new RemoteDeadline(
            _options.RoundTripTimeout,
            RemotePhase.Authentication,
            _link.Endpoint,
            _link.Time,
            _caller
        );
        using CancellationTokenRegistration expired = deadline.Token.UnsafeRegister(Wake, this);
        lock (_gate)
        {
            _awaited = awaited;
            _stage = Stage.Queued;
        }

        _link.RequestSend();
        while (true)
        {
            if (await ShowBannersAsync(deadline).ConfigureAwait(false))
            {
                continue;
            }

            lock (_gate)
            {
                if (_stage == Stage.Answered)
                {
                    _stage = Stage.Idle;
                    return _answer.Span[0];
                }
            }

            ThrowIfEnded();
            if (deadline.IsExpired)
            {
                Expired = deadline.Translate(new OperationCanceledException(deadline.Token));
                throw Expired;
            }

            await _signal.WaitAsync().ConfigureAwait(false);
        }
    }

    // Shows the banners that wait, and returns false when there are none. The clock of the round trip stands meanwhile and goes
    // on where it stood. A server may say in a banner why it hangs up right behind it: once taken, a banner reaches the
    // application whatever becomes of the link, and when the link has closed already the login waits a while until it was shown.
    private async ValueTask<bool> ShowBannersAsync(RemoteDeadline? deadline = null)
    {
        _caller.ThrowIfCancellationRequested();
        string[] banners = TakeBanners();
        if (banners.Length == 0)
        {
            return false;
        }

        bool isOpen = _cause is null;
        using RemoteDeadline? limit = isOpen
            ? null
            : new RemoteDeadline(LastBannersTime, RemotePhase.Authentication, _link.Endpoint, _link.Time, _caller);
        deadline?.Pause();
        try
        {
            return await RunBesideAsync(
                    _ =>
                    {
                        Show(banners);
                        return ValueTask.FromResult(true);
                    },
                    discard: null,
                    isCallback: true,
                    endsWithLink: isOpen,
                    limit
                )
                .ConfigureAwait(false);
        }
        finally
        {
            deadline?.Resume();
        }
    }

    private string[] TakeBanners()
    {
        lock (_gate)
        {
            string[] banners = [.. _banners];
            _banners.Clear();
            return banners;
        }
    }

    private void Show(string[] banners)
    {
        foreach (string banner in banners)
        {
            _options.Banner?.Invoke(banner);
        }
    }

    private async Task<T> RunBehindBannersAsync<T>(
        Func<CancellationToken, ValueTask<T>> work,
        Action<T>? discard,
        bool isCallback,
        RemoteDeadline? limit = null
    )
    {
        while (await ShowBannersAsync(limit).ConfigureAwait(false))
        {
            // Others may have come meanwhile.
        }

        ThrowIfEnded();
        return await RunBesideAsync(
                token =>
                {
                    // The thread pool may take its time, and once the connect has thrown nothing of the options is touched.
                    token.ThrowIfCancellationRequested();
                    return work(token);
                },
                discard,
                isCallback,
                endsWithLink: true,
                limit
            )
            .ConfigureAwait(false);
    }

    // Runs work beside the walk, on the thread pool, so that work which blocks its thread blocks no more than itself. When the
    // caller cancels, the link closes or the limit runs out, the work is left alone: its token says so, what it returns later is
    // discarded and what it throws later is observed. What it throws in time comes out unchanged.
    private async Task<T> RunBesideAsync<T>(
        Func<CancellationToken, ValueTask<T>> work,
        Action<T>? discard,
        bool isCallback,
        bool endsWithLink,
        RemoteDeadline? limit
    )
    {
        // Never disposed: work that was left alone may look at its token for as long as it runs.
        var ended = new CancellationTokenSource();
        Task<T> running = Task
            .Factory.StartNew(
                () => work(ended.Token).AsTask(),
                CancellationToken.None,
                TaskCreationOptions.DenyChildAttach,
                _options.Scheduler
            )
            .Unwrap();
        if (!running.IsCompleted)
        {
            running.ConfigureAwait(false).GetAwaiter().UnsafeOnCompleted(_signal.Set);
        }

        using CancellationTokenRegistration expired = limit?.Token.UnsafeRegister(Wake, this) ?? default;
        try
        {
            while (!running.IsCompleted)
            {
                // One callback at a time: while one runs, banners wait.
                if (!isCallback && await ShowBannersAsync(limit).ConfigureAwait(false))
                {
                    continue;
                }

                _caller.ThrowIfCancellationRequested();
                if (endsWithLink)
                {
                    ThrowIfEnded();
                }

                if (limit is { IsExpired: true })
                {
                    // The end of the link says more, where that is what gave the work its limit.
                    ThrowIfEnded();
                    throw limit.Translate(new OperationCanceledException(limit.Token));
                }

                await _signal.WaitAsync().ConfigureAwait(false);
            }
        }
        catch
        {
            _ = LeaveAloneAsync(running, ended, discard);
            throw;
        }

        return await running.ConfigureAwait(false);
    }

    // CancelAsync, because Cancel would run the application's registrations here, on the way out of the connect.
    private static async Task LeaveAloneAsync<T>(Task<T> running, CancellationTokenSource ended, Action<T>? discard)
    {
        Task cancelling = ended.CancelAsync();
        await ((Task)running).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (running.IsCompletedSuccessfully)
        {
            discard?.Invoke(running.Result);
        }

        await cancelling.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _ = running.Exception;
        _ = cancelling.Exception;
    }

    // The caller's wish comes first, for the link may have ended because of it.
    private void ThrowIfEnded()
    {
        _caller.ThrowIfCancellationRequested();
        if (_cause is { } cause)
        {
            throw cause;
        }
    }

    // An answer to nothing ends the connection. One that comes after the walk has given up may be right and is of no use.
    private bool IsAwaited(byte number)
    {
        lock (_gate)
        {
            if (_stage == Stage.Over)
            {
                return false;
            }

            bool isAwaited =
                _stage == Stage.Sent
                && _awaited switch
                {
                    Awaited.ServiceAccept => number == SshMessage.ServiceAccept,
                    Awaited.Verdict => number is SshMessage.UserAuthFailure or SshMessage.UserAuthSuccess,
                    _ => number is SshMessage.UserAuthFailure or SshMessage.UserAuthSuccess or SshMessage.UserAuthReply60,
                };
            if (isAwaited)
            {
                return true;
            }
        }

        throw new RemoteProtocolException(
            $"The server sent message {number} during the login, which answers nothing that it was asked.",
            _link.Endpoint
        );
    }

    // Copies the answer for the walk, unless the walk has given up since the answer was found to be awaited.
    private void TakeAnswer(ReadOnlySpan<byte> payload)
    {
        lock (_gate)
        {
            if (_stage != Stage.Sent)
            {
                return;
            }

            _answer.Reset();
            _answer.WriteBytes(payload);
            _stage = Stage.Answered;
        }

        _signal.Set();
    }

    // The whole payload counts, so that banners without a text come to an end too.
    private void TakeBanner(ReadOnlySpan<byte> payload)
    {
        _bannerLength += payload.Length;
        if (_bannerLength > _link.Limits.MaxBannerLength)
        {
            throw RemoteProtocolException.Exceeds(
                nameof(RemoteLimits.MaxBannerLength),
                _link.Limits.MaxBannerLength,
                _link.Endpoint
            );
        }

        string text = SshAuthenticatorMessages.ReadBanner(payload, _link.Endpoint);
        if (_options.Banner is null)
        {
            return;
        }

        lock (_gate)
        {
            if (_stage != Stage.Over)
            {
                _banners.Add(text);
            }
        }

        _signal.Set();
    }
}
