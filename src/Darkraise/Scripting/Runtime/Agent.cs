namespace Darkraise.Scripting.Runtime;

/// <summary>
/// What the realms whose scripts share objects have together (ECMA-262 §9.7): one task at a time with one deadline, one heap,
/// one queue of promise jobs, and one depth of built-ins that call back. Most engines have a realm of their own; a page and the
/// blank frames it reaches into have one each and the agent of the page.
/// </summary>
internal sealed class Agent
{
    private readonly List<Realm> _realms = [];

    // The realms of the loops that loops of other realms are nested in, and of the innermost.
    private readonly List<Realm> _entered = [];

    public Agent(Realm main)
    {
        Main = main;
        Limits = main.Limits;
        TaskTime = Limits.TaskTimeout;
        Heap = new Heap(this);
    }

    public Realm Main { get; }

    public ScriptLimits Limits { get; }

    public Heap Heap { get; }

    public Queue<(Realm Realm, Microtask Job)> Microtasks { get; } = new();

    // The promises rejected while they had no reaction, with the realm whose window hears of each.
    public List<(Realm Realm, JsPromise Promise)> Rejected { get; } = [];

    public TimeSpan Deadline { get; set; } = TimeSpan.MaxValue;

    // What the running task was given.
    public TimeSpan TaskTime { get; set; }

    public int Tasks { get; set; }

    public TimeSpan TaskStart { get; set; }

    public ScriptError? StoppedBy { get; set; }

    // Of the script that left the promise job that runs: built-in functions a job calls act for that script.
    public object? JobOrigin { get; set; }

    // Loops and built-ins running inside each other.
    public int Reentry;
    public int NativeCalls;

    /// <summary>The interpreter whose loop is the innermost; the main one when none runs.</summary>
    public Interpreter Running { get; private set; } = null!;

    /// <summary>Whether more than one realm has been part of it: objects of one may then be in the hands of another.</summary>
    public bool IsShared { get; private set; }

    public void Join(Realm realm)
    {
        IsShared |= _realms.Count > 0;
        _realms.Add(realm);
        Running ??= realm.Interpreter;
    }

    /// <summary>A realm's page is gone: from now on it lasts only as long as the scripts of another one hold something of it.</summary>
    public void Leave(Realm realm) => _realms.Remove(realm);

    /// <summary>A loop of another realm than the innermost begins; <see cref="Exit"/> gets the interpreter that was running.</summary>
    public void Enter(Realm realm)
    {
        _entered.Add(realm);
        Running = realm.Interpreter;
    }

    public void Exit(Interpreter running)
    {
        _entered.RemoveAt(_entered.Count - 1);
        Running = running;
    }

    public void Trace(HeapTracer tracer)
    {
        foreach (Realm realm in _realms)
            tracer.Visit(realm.Root);
        foreach (Realm realm in _entered)
            tracer.Visit(realm.Root);
        tracer.Add((long)(Microtasks.Count + Rejected.Capacity) * IntPtr.Size * 2);
        foreach ((Realm realm, Microtask job) in Microtasks)
        {
            tracer.Visit(realm.Root);
            tracer.Visit(job);
        }
        foreach ((Realm realm, JsPromise promise) in Rejected)
        {
            tracer.Visit(realm.Root);
            tracer.Visit(promise);
        }
    }
}

/// <summary>A realm with all it holds, for the heap walk: whatever refers to one of its functions keeps all of it.</summary>
internal sealed class RealmRoot(Realm realm) : HeapItem(0)
{
    internal override void Trace(HeapTracer tracer) => realm.Trace(tracer);
}
