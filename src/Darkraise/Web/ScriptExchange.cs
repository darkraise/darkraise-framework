using System.Diagnostics.CodeAnalysis;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>Who is told of a request of a script, each call on the owner thread and in a task of its own.</summary>
internal interface IScriptExchangeClient
{
    /// <summary>So many bytes of the request's body are sent.</summary>
    void Sent(long bytes);

    /// <summary>The answer has begun. Its body is read through the exchange, and never through the answer.</summary>
    void Answered(NetworkResponse response);

    /// <summary>So many bytes of a body that is read whole are there.</summary>
    void Arrived(long bytes);

    /// <summary>The part that was asked for, which has a byte at least.</summary>
    void Read(byte[] part);

    /// <summary>The body is there: all of one that is read whole, what was not read yet of any other.</summary>
    void Ended(byte[] rest);

    /// <summary>It failed, before its answer or in the middle of the body.</summary>
    void Failed();

    /// <summary>The time the script gave it is over.</summary>
    void TimedOut();
}

/// <summary>
/// One request of a script: the network works for it on any thread, what comes waits here until the page's next turn, and
/// only then a script hears of it. A body that nobody asks for is read a little ahead and then waits, for as long as its
/// client is there: it is held weakly then, and ends the request when it is collected.
/// </summary>
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "A source without a timer or a wait handle holds nothing, and it may be canceled at any time."
)]
internal sealed class ScriptExchange
{
    // What is read ahead of a script that takes a body in parts.
    internal const int AheadBytes = 1024 * 1024;

    private const int PieceBytes = 64 * 1024;

    private readonly Lock _lock = new();
    private readonly ScriptRequests _requests;
    private readonly WeakReference<IScriptExchangeClient> _client;
    private readonly CancellationTokenSource _end = new();
    private readonly CancellationTokenRegistration _page;

    // Under the lock: what came, and what of it the client was told.
    private byte[] _bytes = [];
    private int _count;
    private long _total;
    private long _sent;
    private NetworkResponse? _response;
    private NetworkFailure _failure;
    private string? _reason;
    private bool _hasEnded;
    private bool _isPosted;
    private Reading _reading;
    private TaskCompletionSource? _room;

    // The owner thread's.
    private IScriptExchangeClient? _waiting;
    private long _sentTold;
    private long _arrivedTold;
    private bool _isAnswerTold;
    private bool _isDone;
    private bool _isForgotten;
    private TimeSpan _limitAt;
    private bool _wasRead;

    private enum Reading
    {
        /// <summary>Nobody asked for more.</summary>
        None,
        Part,
        Whole,
    }

    internal ScriptExchange(
        ScriptRequests requests,
        IScriptExchangeClient client,
        TimeSpan now,
        bool outlivesPage,
        CancellationToken page
    )
    {
        (_requests, _client, _waiting) = (requests, new WeakReference<IScriptExchangeClient>(client), client);
        _limitAt = now + requests.TimeLimit;
        OutlivesPage = outlivesPage;
        _page = page.UnsafeRegister(
            outlivesPage
                ? static exchange => ((ScriptExchange)exchange!).EndSoon()
                : static exchange => ((ScriptExchange)exchange!)._end.Cancel(),
            this
        );
    }

    public NetworkRequest Request { get; set; } = null!;

    public bool OutlivesPage { get; }

    /// <summary>Gets the client while it is held, which is for as long as it waits for something.</summary>
    public IScriptExchangeClient? Waiting => _waiting;

    /// <summary>Whether its client is told how much is sent and has arrived.</summary>
    public bool TellsProgress { get; init; }

    /// <summary>When the script's own time is over, on the page's clock.</summary>
    public TimeSpan? TimesOutAt { get; set; }

    /// <summary>When the page has to look at it at the latest.</summary>
    public TimeSpan? Due =>
        _isForgotten ? null
        : TimesOutAt < _limitAt ? TimesOutAt
        : _limitAt;

    public string? Reason => _reason;

    public NetworkFailure Failure => _failure;

    /// <summary>The bytes that wait here.</summary>
    public long HeldBytes => Volatile.Read(ref _bytes).Length;

    /// <summary>Asks for what comes next of the body, however little.</summary>
    public void ReadPart()
    {
        if (_isDone)
            return;
        Awaited();
        lock (_lock)
        {
            if (_reading == Reading.None)
                _reading = Reading.Part;
            _wasRead = true;
            Tell();
        }
    }

    /// <summary>Asks for all of the body at its end.</summary>
    public void ReadWhole()
    {
        if (_isDone)
            return;
        Awaited();
        lock (_lock)
        {
            _reading = Reading.Whole;
            if (_total > _requests.MaxBodyBytes)
                Fail(NetworkFailure.TooLarge, TooLarge);
            MakeRoom();
            Tell();
        }
    }

    /// <summary>Gets the bytes that have come after the first ones, of a body that is read whole.</summary>
    public byte[] Peek(int from)
    {
        lock (_lock)
            return from < _count ? _bytes[from.._count] : [];
    }

    /// <summary>Ends it; its client hears no more.</summary>
    public void Cancel()
    {
        if (_isDone)
            return;
        Finish();
        // The task that runs ends with it, and disposes what there is to dispose.
        _end.Cancel();
    }

    /// <summary>Its page has nothing to do with it any more: it has a little time left. Any thread.</summary>
    public void EndSoon() => _end.CancelAfter(_requests.LastTime);

    /// <summary>The user or a script stopped the loading: the client hears that it failed.</summary>
    public void Stop()
    {
        if (_isDone)
            return;
        lock (_lock)
            Fail(NetworkFailure.ConnectionLost, "the loading was stopped.");
        _end.Cancel();
    }

    /// <summary>The client was collected: nobody can ask for the rest. Any thread.</summary>
    public void Abandon()
    {
        // A page that is gone has ended it, and its host may take no more work.
        if (!_isDone && !_end.IsCancellationRequested)
            _requests.Post(this);
    }

    /// <summary>Looks at the time, which may be over.</summary>
    internal void CheckTime(TimeSpan now)
    {
        if (_isDone)
            return;
        if (TimesOutAt <= now)
        {
            IScriptExchangeClient? client = Client;
            Cancel();
            client?.TimedOut();
        }
        else if (_limitAt <= now)
        {
            // A stream that a script goes on reading has no end of its own.
            if (_wasRead)
            {
                (_wasRead, _limitAt) = (false, now + _requests.TimeLimit);
                return;
            }
            lock (_lock)
                Fail(NetworkFailure.TimedOut, $"it took more than {_requests.TimeLimit.TotalMinutes:0} minutes.");
            _end.Cancel();
        }
    }

    /// <summary>Tells the client what came since the last time; run in a turn of the page.</summary>
    internal void Deliver()
    {
        lock (_lock)
            _isPosted = false;
        while (!_isDone && Next() is { } step)
            step();
    }

    // What the client hears next, in the order in which it happened; null when it knows all.
    private Action? Next()
    {
        if (Client is not { } client)
        {
            Cancel();
            return null;
        }
        lock (_lock)
        {
            if (_hasEnded)
                Forget();
            if (TellsProgress && _sent != _sentTold)
            {
                long sent = _sentTold = _sent;
                return () => client.Sent(sent);
            }
            if (_response is { } response && !_isAnswerTold)
            {
                _isAnswerTold = true;
                _waiting = null;
                return () => client.Answered(response);
            }
            if (_failure != NetworkFailure.None)
            {
                Finish();
                return () =>
                {
                    _requests.Failed(this);
                    client.Failed();
                };
            }
            if (_reading == Reading.Whole && TellsProgress && _total != _arrivedTold)
            {
                long arrived = _arrivedTold = _total;
                return () => client.Arrived(arrived);
            }
            if (_hasEnded)
            {
                byte[] rest = _count == _bytes.Length ? _bytes : _bytes.AsSpan(0, _count).ToArray();
                Finish();
                return () => client.Ended(rest);
            }
            if (_reading == Reading.Part && _count > 0)
            {
                byte[] part = _bytes.AsSpan(0, _count).ToArray();
                Hold([], 0);
                (_reading, _waiting) = (Reading.None, null);
                MakeRoom();
                return () => client.Read(part);
            }
            return null;
        }
    }

    private IScriptExchangeClient? Client =>
        _waiting ?? (_client.TryGetTarget(out IScriptExchangeClient? client) ? client : null);

    private void Awaited() => _waiting = Client;

    private void Finish()
    {
        _isDone = true;
        _waiting = null;
        _page.Unregister();
        lock (_lock)
        {
            Hold([], 0);
            MakeRoom();
        }
        Forget();
    }

    private void Forget()
    {
        if (_isForgotten)
            return;
        _isForgotten = true;
        _requests.Forget(this);
    }

    internal async Task RunAsync(IPageNetwork network)
    {
        CancellationToken end = _end.Token;
        try
        {
            using NetworkResponse response = await network.SendHeldAsync(Request, end).ConfigureAwait(false);
            if (response.Failure != NetworkFailure.None)
            {
                Came(() => Fail(response.Failure, response.Reason!));
                return;
            }
            Came(() => _response = response);
            await ReadAsync(response, end).ConfigureAwait(false);
        }
        catch (NetworkBodyException e)
        {
            Came(() => Fail(e.Failure, e.Message));
        }
        catch (OperationCanceledException) when (end.IsCancellationRequested) { }
        // Whatever else a network throws: nobody waits for this task, and the script waits for its answer.
        catch (Exception e)
        {
            Came(() => Fail(NetworkFailure.ConnectionLost, e.Message));
        }
        finally
        {
            _page.Unregister();
            _requests.HasEnded(this);
        }
    }

    private async Task ReadAsync(NetworkResponse response, CancellationToken end)
    {
        byte[] piece = new byte[PieceBytes];
        while (true)
        {
            Task? room = null;
            lock (_lock)
                if (_reading != Reading.Whole && _count >= AheadBytes)
                    room = (_room = new TaskCompletionSource()).Task;
            if (room is not null)
                await room.WaitAsync(end).ConfigureAwait(false);
            int read = await response.Body.ReadAsync(piece, end).ConfigureAwait(false);
            bool goesOn = true;
            Came(() =>
            {
                if (read == 0)
                    _hasEnded = true;
                else
                    Add(piece.AsSpan(0, read));
                goesOn = !_hasEnded && _failure == NetworkFailure.None;
            });
            if (!goesOn)
                return;
        }
    }

    private string TooLarge => $"the answer is larger than {_requests.MaxBodyBytes} bytes.";

    // Under the lock, as all below.

    // The reading goes on where it stopped, and not on this thread.
    private void MakeRoom()
    {
        if (_room is { } room)
            _requests.RunBackground(() => room.TrySetResult());
        _room = null;
    }

    private void Add(ReadOnlySpan<byte> piece)
    {
        _total += piece.Length;
        if (_reading == Reading.Whole && _total > _requests.MaxBodyBytes)
        {
            Fail(NetworkFailure.TooLarge, TooLarge);
            return;
        }
        byte[] bytes = _bytes;
        if (_count + piece.Length > bytes.Length)
        {
            int length = (int)Math.Min(Math.Max(2L * bytes.Length, _count + piece.Length), Array.MaxLength);
            bytes = new byte[length];
            _bytes.AsSpan(0, _count).CopyTo(bytes);
        }
        piece.CopyTo(bytes.AsSpan(_count));
        if (!Hold(bytes, _count + piece.Length))
            Fail(NetworkFailure.TooLarge, "the answers that wait for the page's scripts take too much memory.");
    }

    // False when the answers of the page hold more than they may.
    private bool Hold(byte[] bytes, int count)
    {
        bool fits = _requests.Hold(bytes.Length - _bytes.Length);
        Volatile.Write(ref _bytes, bytes);
        _count = count;
        return fits;
    }

    private void Fail(NetworkFailure failure, string reason)
    {
        if (_hasEnded)
            return;
        (_hasEnded, _failure, _reason) = (true, failure, reason);
        Hold([], 0);
        Tell();
    }

    internal void BodySent(long bytes) => Came(() => _sent = bytes);

    private void Came(Action change)
    {
        lock (_lock)
        {
            change();
            Tell();
        }
    }

    private void Tell()
    {
        if (_isPosted)
            return;
        _isPosted = true;
        _requests.Post(this);
    }
}
