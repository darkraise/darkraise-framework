using System.Globalization;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Capture;

/// <summary>
/// Reads the element under the cursor on worker threads, so an application that does not answer MSAA never blocks
/// the overlay. Every member is called on the overlay thread, and every callback reaches it through post.
/// </summary>
/// <remarks>
/// Only the newest position is looked up. A lookup still running after the budget makes the card say the window is
/// not responding, and its worker is abandoned for a new one, at most <see cref="MaxAbandonedWorkers"/> times; after
/// that the window whose lookup hung is not asked again while the cursor stays over it. An abandoned worker's COM
/// wrappers cannot be released from another thread, so they stay until the process exits.
/// </remarks>
internal sealed class ElementLookup : IDisposable
{
    internal static readonly TimeSpan HoverBudget = TimeSpan.FromMilliseconds(500);
    internal static readonly TimeSpan PickTimeout = TimeSpan.FromSeconds(2);
    internal const int MaxAbandonedWorkers = 3;

    readonly Func<nint, AutoPoint, CancellationToken, PickedElement?> _lookup;
    readonly TimeSpan _budget;
    readonly TimeSpan _pickTimeout;

    // Qualified: the enclosing namespace Darkraise.Win32UI.Automation has a Timer of its own.
    readonly System.Threading.Timer _budgetTimer;
    System.Threading.Timer? _pickTimer;

    // Cleared on Dispose: an abandoned worker still blocked in a lookup keeps this object alive, and these delegates
    // and the Found and NotResponding subscribers reach the overlay and its snapshot of the whole screen.
    Action<Action> _post;
    Func<nint, string> _describe;
    Worker _worker;
    long _lastId;
    long _hoverId;
    long _pickRequestId;
    bool _pickTimedOut;
    nint _hungWindow;
    PendingPick? _pick;
    bool _disposed;

    public ElementLookup(
        Func<nint, AutoPoint, CancellationToken, PickedElement?> lookup,
        Action<Action> post,
        Func<nint, string> describe,
        TimeSpan? budget = null,
        TimeSpan? pickTimeout = null
    )
    {
        _lookup = lookup;
        _post = post;
        _describe = describe;
        _budget = budget ?? HoverBudget;
        _pickTimeout = pickTimeout ?? PickTimeout;
        _worker = new Worker(this);
        var tick = TimeSpan.FromMilliseconds(Math.Max(10, _budget.TotalMilliseconds / 5));
        _budgetTimer = new System.Threading.Timer(_ => PostBudgetCheck(), null, tick, tick);
    }

    /// <summary>The element the newest hover found; null when there is none at that point or its lookup failed.</summary>
    public event Action<PickedElement?>? Found;

    /// <summary>A lookup has run past the budget, or the hung window was hovered again.</summary>
    public event Action? NotResponding;

    public int AbandonedWorkers { get; private set; }

    public void Hover(nint window, AutoPoint point)
    {
        // A timed-out pick's worker may never return, and a hover would queue behind it for good.
        if (_disposed || _pick is not null || _pickTimedOut)
            return;
        if (AbandonedWorkers >= MaxAbandonedWorkers && window == _hungWindow)
        {
            _hoverId = 0;
            NotResponding?.Invoke();
            return;
        }
        _hoverId = Submit(window, point);
    }

    public void Pick(nint window, AutoPoint point, Action<PickedElement?> picked, Action<Exception> failed)
    {
        if (_disposed || _pick is not null)
            return;
        var id = Submit(window, point);
        _pickRequestId = id;
        _pick = new PendingPick(id, window, point, picked, failed);
        _pickTimer?.Dispose();
        _pickTimer = new System.Threading.Timer(_ => _post(() => TimedOut(id)), null, _pickTimeout, Timeout.InfiniteTimeSpan);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _pick = null;
        _budgetTimer.Dispose();
        _pickTimer?.Dispose();
        _worker.Stop();
        _post = static _ => { };
        _describe = static _ => "";
        Found = null;
        NotResponding = null;
    }

    long Submit(nint window, AutoPoint point)
    {
        var request = new Request(++_lastId, window, point);
        _worker.Submit(request);
        return request.Id;
    }

    // The timer ticks on the thread pool; it wakes the overlay thread only while a lookup is running.
    void PostBudgetCheck()
    {
        if (Volatile.Read(ref _worker).IsBusy)
            _post(CheckBudget);
    }

    void CheckBudget()
    {
        if (_disposed || _worker.Running(out var since) is not { } running)
            return;
        // A pick has the pick timeout, not the hover budget; one that timed out has failed, and its gesture with it,
        // so there is nothing left to free its worker for.
        if (running.Id == _pickRequestId)
            return;
        if (Environment.TickCount64 - since < (long)_budget.TotalMilliseconds)
            return;
        NotResponding?.Invoke();
        if (AbandonedWorkers >= MaxAbandonedWorkers)
        {
            _hungWindow = running.Window;
            return;
        }
        var pending = _worker.Abandon();
        AbandonedWorkers++;
        if (AbandonedWorkers == MaxAbandonedWorkers)
            _hungWindow = running.Window;
        Volatile.Write(ref _worker, new Worker(this));
        if (pending is null)
            return;
        // The last worker is never abandoned, so a request for the window that just hung would block it for good.
        if (AbandonedWorkers >= MaxAbandonedWorkers && pending.Window == _hungWindow)
            pending.Dispose();
        else
            _worker.Submit(pending);
    }

    void TimedOut(long id)
    {
        if (_disposed || _pick is not { } pick || pick.Id != id)
            return;
        _pick = null;
        _pickTimedOut = true;
        _pickTimer?.Dispose();
        _pickTimer = null;
        var seconds = _pickTimeout.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
        pick.Failed(new TimeoutException($"{_describe(pick.Window)} did not respond within {seconds} s."));
    }

    void Completed(Worker worker, Request request, PickedElement? element, Exception? error, bool cancelled)
    {
        request.Dispose();
        if (_disposed || worker.IsAbandoned || cancelled)
            return;
        if (_pick is { } pick && pick.Id == request.Id)
        {
            _pick = null;
            _pickTimer?.Dispose();
            _pickTimer = null;
            if (error is not null)
                pick.Failed(error);
            else
                pick.Picked(element);
            return;
        }
        if (request.Id == _hoverId)
            Found?.Invoke(error is null ? element : null);
    }

    sealed record PendingPick(long Id, nint Window, AutoPoint Point, Action<PickedElement?> Picked, Action<Exception> Failed);

    sealed class Request(long id, nint window, AutoPoint point) : IDisposable
    {
        readonly CancellationTokenSource _cancellation = new();

        public long Id => id;

        public nint Window => window;

        public AutoPoint Point => point;

        public CancellationToken Token => _cancellation.Token;

        public void Cancel() => _cancellation.Cancel();

        public void Dispose() => _cancellation.Dispose();
    }

    // One lookup thread. Its pending slot holds only the newest request; a request is disposed by the owner once
    // its completion is posted, and the worker never touches it after posting.
    sealed class Worker
    {
        readonly ElementLookup _owner;
        readonly object _gate = new();
        Request? _pending;
        Request? _running;
        long _runningSince;
        bool _stopped;

        public Worker(ElementLookup owner)
        {
            _owner = owner;
            var thread = new Thread(Run) { IsBackground = true, Name = "Capture element lookup" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public bool IsAbandoned { get; private set; }

        public bool IsBusy
        {
            get
            {
                lock (_gate)
                    return _running is not null;
            }
        }

        public void Submit(Request request)
        {
            Request? running;
            lock (_gate)
            {
                _pending?.Dispose();
                _pending = request;
                running = _running;
                Monitor.Pulse(_gate);
            }
            // Outside the lock: a token callback runs inside Cancel and may wait for the lookup to end, which needs the
            // lock. The request stays undisposed meanwhile, since only its completion, run on this thread, disposes it.
            running?.Cancel();
        }

        public Request? Running(out long since)
        {
            lock (_gate)
            {
                since = _runningSince;
                return _running;
            }
        }

        /// <summary>Gives the worker up: it ends after the lookup in flight; returns the request it had not started.</summary>
        public Request? Abandon()
        {
            Request? running;
            Request? pending;
            lock (_gate)
            {
                IsAbandoned = true;
                _stopped = true;
                running = _running;
                pending = _pending;
                _pending = null;
                Monitor.Pulse(_gate);
            }
            // Outside the lock, as in Submit.
            running?.Cancel();
            return pending;
        }

        public void Stop()
        {
            Request? running;
            lock (_gate)
            {
                _stopped = true;
                _pending?.Dispose();
                _pending = null;
                running = _running;
                Monitor.Pulse(_gate);
            }
            // Outside the lock, as in Submit.
            running?.Cancel();
        }

        void Run()
        {
            CaptureNative.UsePerMonitorV2();
            while (true)
            {
                Request request;
                lock (_gate)
                {
                    while (_pending is null && !_stopped)
                        Monitor.Wait(_gate);
                    if (_stopped)
                        return;
                    request = _pending!;
                    _pending = null;
                    _running = request;
                    _runningSince = Environment.TickCount64;
                }
                PickedElement? element = null;
                Exception? error = null;
                var cancelled = false;
                try
                {
                    element = _owner._lookup(request.Window, request.Point, request.Token);
                }
                catch (OperationCanceledException) when (request.Token.IsCancellationRequested)
                {
                    cancelled = true;
                }
                catch (Exception exception)
                {
                    error = exception;
                }
                lock (_gate)
                    _running = null;
                _owner._post(() => _owner.Completed(this, request, element, error, cancelled));
            }
        }
    }
}
