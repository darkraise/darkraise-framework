using System.Diagnostics;
using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Elements;

/// <summary>
/// Runs every element call on one background MTA thread, in order. A call still running after its limit gets the whole
/// thread abandoned and replaced, because a call into a hung application cannot be interrupted; every handle from
/// before is then stale. An abandoned thread's wrappers cannot be released from another thread and are left to it.
/// </summary>
public sealed class ElementSession : IElementSession
{
    static readonly ElementLookupResult NoElement = new(ElementLookupStatus.None, null);
    static readonly ElementLookupResult TimedOutLookup = new(ElementLookupStatus.TimedOut, null);
    static readonly TimeSpan MaxLimit = TimeSpan.FromMilliseconds(uint.MaxValue - 1.0);
    static long s_lastId;

    readonly object _gate = new();
    readonly IElementBackend _backend;
    readonly TimeSpan _defaultLimit;
    Worker _worker;
    int _abandons;
    bool _disposed;

    public ElementSession(TimeSpan? defaultLimit = null)
        : this(new Win32ElementBackend(), defaultLimit ?? TimeSpan.FromSeconds(2)) { }

    internal ElementSession(IElementBackend backend, TimeSpan defaultLimit)
    {
        _backend = backend;
        _defaultLimit = CheckedLimit(defaultLimit);
        _worker = StartWorker(generation: 1);
    }

    public int Abandons => Volatile.Read(ref _abandons);

    public event Action? Replaced;

    public Task<ElementLookupResult> LookupAtAsync(AutoPoint point, TimeSpan? limit = null) =>
        Submit(
            worker =>
            {
                var element = _backend.At(point, new ElementHandle(NextId(), worker.Generation));
                worker.LookedUp = Replace(worker, worker.LookedUp, element is null ? [] : [element.Handle.Id]);
                return element is null
                    ? NoElement
                    : new ElementLookupResult(ElementLookupStatus.Found, Stamp(element, worker.Generation));
            },
            failed: NoElement,
            timedOut: TimedOutLookup,
            limit
        );

    public Task<IReadOnlyList<ElementInfo>?> ChildrenOfAsync(ElementHandle handle) =>
        Submit<IReadOnlyList<ElementInfo>?>(
            worker =>
            {
                if (handle.Generation != worker.Generation || worker.Released.Contains(handle.Id))
                    return null;
                ReleaseExpansion(worker, handle.Id);
                var children = Stamp(_backend.ChildrenOf(handle), worker.Generation);
                worker.Expansions[handle.Id] = [.. children.Select(child => child.Handle.Id)];
                return children;
            },
            failed: null,
            timedOut: null,
            limit: null
        );

    public Task<IReadOnlyList<ElementInfo>?> BranchToAsync(ElementHandle handle) =>
        Submit<IReadOnlyList<ElementInfo>?>(
            worker =>
            {
                if (
                    handle.Generation != worker.Generation
                    || worker.Released.Contains(handle.Id)
                    || _backend.BranchTo(handle) is not { } branch
                )
                    return null;
                // The element asked for belongs to whatever produced it, unless that was the branch this one replaces.
                long[] ids = [.. branch.Select(element => element.Handle.Id).Where(id => id != handle.Id)];
                if (worker.Branched.Contains(handle.Id))
                    ids = [.. ids, handle.Id];
                worker.Branched = Replace(worker, worker.Branched, ids);
                return Stamp(branch, worker.Generation);
            },
            failed: null,
            timedOut: null,
            limit: null
        );

    public Task<ElementInfo?> DescribeAsync(ElementHandle handle) =>
        Submit(
            worker =>
                handle.Generation == worker.Generation
                && !worker.Released.Contains(handle.Id)
                && _backend.Describe(handle) is { } element
                    ? Stamp(element, worker.Generation)
                    : null,
            failed: null,
            timedOut: null,
            limit: null
        );

    public Task<IReadOnlyList<ElementInfo>?> FindAllAsync(nint window, ElementFindQuery query, int limit) =>
        Submit<IReadOnlyList<ElementInfo>?>(
            worker =>
            {
                var found = _backend.FindAll(window, query, limit);
                worker.Found = Replace(worker, worker.Found, [.. found.Select(element => element.Handle.Id)]);
                return Stamp(found, worker.Generation);
            },
            failed: null,
            timedOut: null,
            limit: null
        );

    /// <summary>Answers everything outstanding as timed out; never waits for the owning thread.</summary>
    public void Dispose()
    {
        List<Request> outstanding;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            outstanding = Drain(_worker);
            Monitor.PulseAll(_gate);
        }
        foreach (var request in outstanding)
            request.Expire();
    }

    // On the owning thread. A re-expanded node's rows are rebuilt, so the children from its last expansion, and what was
    // expanded under them, are released instead of held for the session's life.
    void ReleaseExpansion(Worker worker, long parent)
    {
        if (!worker.Expansions.Remove(parent, out var children))
            return;
        foreach (var child in children)
            Release(worker, child);
    }

    // On the owning thread. Each of LookupAt, BranchTo and FindAll holds only what it produced last: running it again
    // releases the previous answer, and what was expanded under it, except ids the new answer still holds.
    long[] Replace(Worker worker, long[] previous, long[] next)
    {
        foreach (var id in previous)
            if (Array.IndexOf(next, id) < 0)
                Release(worker, id);
        return next;
    }

    void Release(Worker worker, long id)
    {
        ReleaseExpansion(worker, id);
        _backend.Release(id);
        worker.Released.Add(id);
    }

    Task<T> Submit<T>(Func<Worker, T> work, T failed, T timedOut, TimeSpan? limit)
    {
        var request = new Request<T>(work, failed, timedOut, limit is { } given ? CheckedLimit(given) : _defaultLimit);
        lock (_gate)
        {
            if (_disposed)
                return Task.FromResult(timedOut);
            _worker.Queue.Enqueue(request);
            Monitor.PulseAll(_gate);
        }
        return request.Task;
    }

    // Refused here because the watchdog's Timer would throw it on the owning thread, where nothing can catch it.
    static TimeSpan CheckedLimit(TimeSpan limit, [CallerArgumentExpression(nameof(limit))] string? name = null) =>
        limit >= TimeSpan.Zero && limit <= MaxLimit ? limit : throw new ArgumentOutOfRangeException(name, limit, "Out of range.");

    static long NextId() => Interlocked.Increment(ref s_lastId);

    static ElementInfo Stamp(ElementInfo element, long generation) =>
        element with
        {
            Handle = element.Handle with { Generation = generation },
        };

    static IReadOnlyList<ElementInfo> Stamp(IReadOnlyList<ElementInfo> elements, long generation) =>
        [.. elements.Select(element => Stamp(element, generation))];

    Worker StartWorker(long generation)
    {
        var worker = new Worker(generation);
        var thread = new Thread(() => Loop(worker)) { IsBackground = true, Name = "Element session" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        return worker;
    }

    void Loop(Worker worker)
    {
        CaptureNative.UsePerMonitorV2();
        while (Next(worker) is { } request)
        {
            // The limit runs from the moment the worker takes the request, so a zero one has expired already: it is
            // answered without the call, and without racing a 0 ms watchdog that would abandon the thread.
            if (request.Limit == TimeSpan.Zero)
            {
                request.Expire();
                continue;
            }
            request.Run(worker);
            lock (_gate)
            {
                // The watchdog or Dispose got there first and has answered this request.
                if (!ReferenceEquals(worker.Running, request))
                    continue;
                worker.Running = null;
                worker.StopWatchdog();
            }
            request.Finish();
        }
        if (!worker.Abandoned)
            _backend.ReleaseAll();
    }

    Request? Next(Worker worker)
    {
        lock (_gate)
        {
            while (!_disposed && !worker.Abandoned && worker.Queue.Count == 0)
                Monitor.Wait(_gate);
            if (_disposed || worker.Abandoned)
                return null;
            var request = worker.Queue.Dequeue();
            if (request.Limit == TimeSpan.Zero)
                return request;
            worker.Running = request;
            worker.Watchdog = new System.Threading.Timer(
                _ => Trip(worker, request),
                null,
                request.Limit,
                Timeout.InfiniteTimeSpan
            );
            return request;
        }
    }

    void Trip(Worker worker, Request request)
    {
        List<Request> expired;
        lock (_gate)
        {
            if (!ReferenceEquals(worker.Running, request))
                return;
            expired = Drain(worker);
            worker.Abandoned = true;
            Volatile.Write(ref _abandons, _abandons + 1);
            _worker = StartWorker(worker.Generation + 1);
        }
        // Requests last: a caller resumed by its request must already see the new generation and count.
        RaiseReplaced();
        foreach (var outstanding in expired)
            outstanding.Expire();
    }

    // On a thread-pool thread, where an escaping exception would end the process.
    void RaiseReplaced()
    {
        if (Replaced is not { } replaced)
            return;
        foreach (var subscriber in replaced.GetInvocationList())
        {
            try
            {
                ((Action)subscriber)();
            }
            catch (Exception exception)
            {
                Trace.WriteLine($"ElementSession.Replaced: a subscriber threw: {exception}");
            }
        }
    }

    // Under _gate.
    static List<Request> Drain(Worker worker)
    {
        var outstanding = new List<Request>(worker.Queue.Count + 1);
        if (worker.Running is { } running)
            outstanding.Add(running);
        outstanding.AddRange(worker.Queue);
        worker.Queue.Clear();
        worker.Running = null;
        worker.StopWatchdog();
        return outstanding;
    }

    sealed class Worker(long generation)
    {
        public long Generation { get; } = generation;
        public Queue<Request> Queue { get; } = new();
        public Request? Running { get; set; }
        public System.Threading.Timer? Watchdog { get; set; }
        public bool Abandoned { get; set; }

        // Parent handle id to the child ids its last expansion holds; touched only on the owning thread.
        public Dictionary<long, long[]> Expansions { get; } = [];

        // What the last LookupAt, BranchTo and FindAll produced, and every id released since; owning thread only.
        public long[] LookedUp { get; set; } = [];
        public long[] Branched { get; set; } = [];
        public long[] Found { get; set; } = [];
        public HashSet<long> Released { get; } = [];

        public void StopWatchdog()
        {
            Watchdog?.Dispose();
            Watchdog = null;
        }
    }

    abstract class Request(TimeSpan limit)
    {
        public TimeSpan Limit { get; } = limit;

        public abstract void Run(Worker worker);

        public abstract void Finish();

        public abstract void Expire();
    }

    sealed class Request<T>(Func<Worker, T> work, T failed, T timedOut, TimeSpan limit) : Request(limit)
    {
        readonly TaskCompletionSource<T> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        T _result = failed;

        public Task<T> Task => _completion.Task;

        public override void Run(Worker worker)
        {
            try
            {
                _result = work(worker);
            }
            catch (Exception)
            {
                // An application can fail a read any number of ways; the answer stays the failed one and the thread lives.
            }
        }

        public override void Finish() => _completion.TrySetResult(_result);

        public override void Expire() => _completion.TrySetResult(timedOut);
    }

    sealed class Win32ElementBackend : IElementBackend
    {
        sealed record Held(UIElement Element, nint Window);

        // Per owning thread: wrappers do not marshal, and an abandoned thread that wakes must not touch its successor's.
        [ThreadStatic]
        static Dictionary<long, Held>? t_held;

        static Dictionary<long, Held> Elements => t_held ??= [];

        public ElementInfo? At(AutoPoint point, ElementHandle handle)
        {
            var window = new WindowHandle(NativeMethods.WindowFromPoint(new POINT(point.X, point.Y))).TopLevelWindow;
            if (window.IsNull || ElementDescent.Take(window, point, CancellationToken.None) is not { } found)
                return null;
            return Keep(found.Element, found.Role, found.Name, window, handle.Id);
        }

        public IReadOnlyList<ElementInfo> ChildrenOf(ElementHandle handle)
        {
            if (!Elements.TryGetValue(handle.Id, out var parent) || parent.Element.Path is not { } path)
                return [];
            var answer = new List<ElementInfo>();
            // Each per-child read is a call into the target, so a 2,000-child list skips the state and the rectangle.
            foreach (var child in ElementDescent.ReadChildren(parent.Element, path, CancellationToken.None, readState: false))
            {
                if (child.Path is null)
                    child.Element.Dispose();
                else
                    answer.Add(Keep(child.Element, child.Role, child.Name, parent.Window, NextId(), readRect: false));
            }
            return answer;
        }

        public IReadOnlyList<ElementInfo>? BranchTo(ElementHandle handle)
        {
            if (!Elements.TryGetValue(handle.Id, out var own))
                return [];
            if (!own.Element.TryReadIdentity(out var role, out var name, out _, CancellationToken.None))
                return null;
            var answer = new List<ElementInfo>();
            if (!string.IsNullOrEmpty(own.Element.Path) && ElementPath.Parse(own.Element.Path) is { } segments)
                AddAncestors(answer, segments, own.Window);
            answer.Add(Info(own.Element, role, name, own.Window, handle.Id));
            return answer;
        }

        public ElementInfo? Describe(ElementHandle handle) =>
            Elements.TryGetValue(handle.Id, out var held)
            && held.Element.TryReadIdentity(out var role, out var name, out _, CancellationToken.None)
                ? Info(held.Element, role, name, held.Window, handle.Id)
                : null;

        public IReadOnlyList<ElementInfo> FindAll(nint window, ElementFindQuery query, int limit)
        {
            var finder = new UIElementFinder(new WindowHandle(window));
            if (query.Role is { } role)
            {
                if (!ElementRoleNames.TryParse(role, out var parsed))
                    throw new ArgumentException($"'{role}' is not an element role.", nameof(query));
                finder.WithRole(parsed);
            }
            if (query.Name is { } name)
                finder.WithName(name).MatchFlags(query.NameIsPattern ? FindWindowOptions.None : FindWindowOptions.Exact);
            if (query.Path is { } path)
                finder.WithPath(path);
            return [.. finder.FindAll(limit).Select(element => Keep(element, element.Role, element.Name, window, NextId()))];
        }

        public void Release(long id)
        {
            if (Elements.Remove(id, out var held))
                held.Element.Dispose();
        }

        public void ReleaseAll()
        {
            foreach (var held in Elements.Values)
                held.Element.Dispose();
            Elements.Clear();
        }

        static void AddAncestors(List<ElementInfo> answer, List<ElementPath.Segment> segments, nint window)
        {
            if (UIElement.FromWindow(new WindowHandle(window)) is not { } root)
                return;
            if (!root.TryReadIdentity(out var rootRole, out var rootName, out _, CancellationToken.None))
            {
                root.Dispose();
                return;
            }
            root.Path = "";
            answer.Add(Keep(root, rootRole, rootName, window, NextId()));
            var current = root;
            foreach (var segment in segments.SkipLast(1))
            {
                if (ChildNamedBy(current, segment) is not { } next)
                    return;
                answer.Add(Keep(next.Element, next.Role, next.Name, window, NextId()));
                current = next.Element;
            }
        }

        static ElementDescent.Child? ChildNamedBy(UIElement parent, ElementPath.Segment segment)
        {
            var wanted = ElementPath.Append(parent.Path, segment.Role, segment.Name, segment.Occurrence);
            ElementDescent.Child? match = null;
            foreach (var child in ElementDescent.ReadChildren(parent, parent.Path!, CancellationToken.None))
            {
                if (match is null && child.Path == wanted)
                    match = child;
                else
                    child.Element.Dispose();
            }
            return match;
        }

        static ElementInfo Keep(UIElement element, ElementRole role, string? name, nint window, long id, bool readRect = true)
        {
            Elements[id] = new Held(element, window);
            return Info(element, role, name, window, id, readRect);
        }

        static ElementInfo Info(UIElement element, ElementRole role, string? name, nint window, long id, bool readRect = true) =>
            new(
                new ElementHandle(id, 0),
                ElementRoleNames.Name(role) ?? "",
                name ?? "",
                element.Path ?? "",
                readRect ? element.Rect : default,
                window
            )
            {
                // Free for a simple element, which has none; one call into the target for a full object.
                HasChildren = element.ChildCount > 0,
            };
    }
}
