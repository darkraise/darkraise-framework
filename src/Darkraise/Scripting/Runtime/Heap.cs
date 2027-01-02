namespace Darkraise.Scripting.Runtime;

/// <summary>
/// Something script values refer to: counted when it is made, and visited when the live heap is measured.
/// </summary>
internal abstract class HeapItem
{
    // The measurement that last reached this item.
    internal int Mark;

    protected HeapItem(long bytes) => Heap.Allocate(bytes);

    // Adds the item's size and visits what it refers to.
    internal abstract void Trace(HeapTracer tracer);
}

/// <summary>
/// The memory of one engine's scripts, held to <see cref="ScriptLimits.MaxTaskAllocation"/> and
/// <see cref="ScriptLimits.MaxLiveBytes"/>. What a task makes is counted before it is made, at its estimated size in a
/// 64-bit process; each time half of what the live cap leaves has been allocated, and an eighth of the cap at least, the
/// interpreter's next check walks what the scripts can still reach. The .NET collector frees the rest.
/// </summary>
internal sealed class Heap(Agent agent)
{
    public const int ObjectBytes = 72;
    public const int ValueBytes = 24;

    // An array's header, a list's or a dictionary's.
    public const int HeaderBytes = 24;

    // The heap of the task this thread runs, so an object needs no reference to its engine to be counted.
    [ThreadStatic]
    private static Heap? t_current;

    // What counts for a script that this thread reads apart from any engine; no task runs meanwhile.
    [ThreadStatic]
    private static ReadingMeter? t_reading;

    // Engines that share their memory are measured sooner, as many of them can be near their next measurement at once; one that
    // holds much is not walked for every little it adds. One alone holds no more than was found and what was allocated since.
    private readonly long _measureLeast = Math.Max(agent.Limits.MaxLiveBytes / (agent.Limits.Share is null ? 8 : 128), 1);

    private long MeasureAfter =>
        Math.Max(_measureLeast, agent.Limits.Share is null ? (agent.Limits.MaxLiveBytes - _live) / 2 : _live / 4);

    // How many times the cap a task may allocate in all: one without an end has an end, whatever its clock says.
    private const int MaxTaskRounds = 8;

    private readonly long _maxTaskBytes = agent.Limits.MaxTaskAllocation;
    private long _taskBytes;
    private long _forgotten;
    private long _unmeasuredBytes;
    private int _mark;

    // What the last measurement found, as the share counts it, and without what the host counts itself.
    private long _live;
    private long _told;

    public bool MeasureDue => _unmeasuredBytes >= MeasureAfter;

    // Whether a measurement here lets the task go on past what it may allocate.
    public bool ForgetDue => _taskBytes > _maxTaskBytes / 2 && CanForget;

    private bool CanForget => Interpreter.HidesNothing && _forgotten / MaxTaskRounds < _maxTaskBytes;

    // What the running task allocated so far.
    public long TaskBytes => _taskBytes;

    // What the running task may still allocate.
    public long TaskBytesLeft => Math.Max(0, agent.Limits.MaxTaskAllocation - _taskBytes);

    // Starts a task; Leave takes back what it returns.
    public Heap? Enter()
    {
        Heap? outer = t_current;
        t_current = this;
        _taskBytes = 0;
        _forgotten = 0;
        return outer;
    }

    public static void Leave(Heap? outer) => t_current = outer;

    // What this thread counts for, to go on on another that does a part of its work while it waits.
    public readonly record struct Running(Heap? Task, ReadingMeter? Reading);

    public static Running Take() => new(t_current, t_reading);

    public static void Give(Running running) => (t_current, t_reading) = (running.Task, running.Reading);

    // Starts the reading of a script on a thread that runs no task; LeaveReading takes back what it returns.
    public static ReadingMeter? EnterReading(ReadingMeter meter)
    {
        ReadingMeter? outer = t_reading;
        t_reading = meter;
        return outer;
    }

    public static void LeaveReading(ReadingMeter? outer) => t_reading = outer;

    // Counts bytes about to be allocated; a task past its cap ends here. Outside a task nothing is counted.
    public static void Allocate(long bytes)
    {
        if (t_current is { } heap)
            heap.Count(bytes);
        else
            t_reading?.Count(bytes);
    }

    // Counts steps of a loop over an object's own data against the running task's time.
    public static void Step(int count = 1)
    {
        if (t_current is { } heap)
            heap.Interpreter.Step(count);
        else
            t_reading?.Step(count);
    }

    // An operation that reads a whole string takes a step for every 256 characters.
    public static void StepText(int length)
    {
        if (length >= 256)
            Step(length >> 8);
    }

    // For a loop over a text's characters, which can last longer than a task: steps at each 1,024th of them, so the
    // clock is read every few milliseconds however long the text is.
    public static void Pace(int index)
    {
        if ((index & 1023) == 0)
            Step(256);
    }

    public static long StringBytes(long length) => HeaderBytes + 2 * length;

    private Interpreter Interpreter => agent.Running;

    private void Count(long bytes)
    {
        _taskBytes += bytes;
        if (_taskBytes > _maxTaskBytes)
        {
            throw new ScriptStoppedException(
                ScriptErrorKind.Limit,
                $"The script allocated more than {Megabytes(agent.Limits.MaxTaskAllocation)} in one task",
                Interpreter.CurrentPosition
            );
        }
        _unmeasuredBytes += bytes;
        if (MeasureDue || ForgetDue)
            Interpreter.RequestCheck();
    }

    // Counts bytes the host keeps for the scripts and that LiveBytes finds: they bring the next measurement nearer, in a
    // task or between two, but are not the task's own allocation.
    public void Grow(long bytes)
    {
        _unmeasuredBytes += bytes;
        if (MeasureDue)
            Interpreter.RequestCheck();
    }

    // The host's count, told by how much the scripts hold more or less than when they were last measured; false when that is more
    // than it has room for.
    public Func<long, bool>? HostCount { get; set; }

    // The engine was stopped for what it holds.
    public bool IsFull { get; private set; }

    // Walks what the scripts reach from their globals and running frames, and stops the engine past the live cap. It
    // ends as soon as the cap is passed, so it takes no longer than walking the cap, and it is not cut short by the
    // task's deadline: a script whose every task timed out in here would never be measured.
    public void Measure()
    {
        _unmeasuredBytes = 0;
        (long live, long ofHost) = Walk(agent.Limits.MaxLiveBytes);
        bool fits = agent.Limits.Share?.Change(_live, live) ?? true;
        _live = live;
        bool hasRoom = Tell(live - ofHost);
        if (live <= agent.Limits.MaxLiveBytes && fits && hasRoom)
        {
            // What the task made and let go of is gone, and what it holds was counted; only a built-in that runs, or what an
            // instruction does as it calls another function, can hold what the walk does not see.
            if (CanForget)
            {
                _forgotten += _taskBytes;
                _taskBytes = 0;
            }
            return;
        }
        // It holds all of it until its page is closed, which gives its part back (LeaveShare).
        IsFull = true;
        // Its page is closed with the next update when it is a frame's. The scripts that are measured until then are not stopped
        // for what goes with it.
        if (agent.Limits.Share is not null)
            Tell(0);
        throw new ScriptStoppedException(
            ScriptErrorKind.Limit,
            !fits ? $"The scripts of the frames hold more than {Megabytes(agent.Limits.Share!.Max)} together"
                : live > agent.Limits.MaxLiveBytes ? $"The scripts hold more than {Megabytes(agent.Limits.MaxLiveBytes)}"
                : "The scripts need more memory than the page has left",
            Interpreter.CurrentPosition
        )
        {
            StopsEngine = true,
        };
    }

    // The page of the engine is gone: others may have what it held.
    public void LeaveShare()
    {
        agent.Limits.Share?.Change(_live, 0);
        _live = 0;
        Tell(0);
        HostCount = null;
    }

    private bool Tell(long bytes)
    {
        long by = bytes - _told;
        _told = bytes;
        return HostCount?.Invoke(by) ?? true;
    }

    // The estimated size of everything reachable, or some size past the cap once it is passed.
    public long LiveBytes(long cap = long.MaxValue) => Walk(cap).Live;

    private (long Live, long OfHost) Walk(long cap)
    {
        var tracer = new HeapTracer(++_mark);
        agent.Trace(tracer);
        long live = tracer.Run(cap);
        return (live, tracer.HostBytes);
    }

    public static string Megabytes(long bytes) => bytes % (1024 * 1024) == 0 ? $"{bytes / (1024 * 1024)} MiB" : $"{bytes} bytes";
}

/// <summary>
/// One walk over the live heap: each item once, through a list of pending items rather than by recursion. A string of
/// up to 32 characters is counted at each place that holds it, a longer one once.
/// </summary>
internal sealed class HeapTracer(int mark)
{
    public const int SharedStringLength = 32;

    private readonly Stack<HeapItem> _pending = new();
    private readonly HashSet<string> _strings = new(ReferenceEqualityComparer.Instance);
    private long _bytes;
    private HashSet<object>? _seen;

    public void Add(long bytes) => _bytes += bytes;

    // Of what was added, what the host counts itself.
    public long HostBytes { get; private set; }

    public void AddOfHost(long bytes)
    {
        _bytes += bytes;
        HostBytes += bytes;
    }

    // For what a host's items refer to that is no HeapItem (a document's nodes): true the first time an object is seen.
    public bool FirstVisit(object item) => (_seen ??= new HashSet<object>(ReferenceEqualityComparer.Instance)).Add(item);

    public void Visit(HeapItem? item)
    {
        if (item is null || item.Mark == mark)
            return;
        item.Mark = mark;
        _pending.Push(item);
    }

    public void Visit(in JsValue value) => VisitReference(value.Ref);

    public void VisitReference(object? reference)
    {
        switch (reference)
        {
            case null:
                return;
            case string text:
                if (text.Length <= SharedStringLength || _strings.Add(text))
                    _bytes += Heap.StringBytes(text.Length);
                return;
            case JsSymbol symbol:
                VisitReference(symbol.Description);
                return;
            case JsBigInt big:
                if (FirstVisit(big))
                    _bytes += big.Bytes;
                return;
            case HeapItem item:
                Visit(item);
                return;
        }
    }

    public long Run(long cap)
    {
        while (_bytes <= cap && _pending.TryPop(out HeapItem? item))
            item.Trace(this);
        return _bytes;
    }
}
