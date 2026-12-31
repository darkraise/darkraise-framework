namespace Darkraise.Scripting.Runtime;

/// <summary>
/// Gets a module and all it needs, however far (LoadRequestedModules): each text once, those a text names as soon as it is
/// read. The first failure ends it. All that ask for the module meanwhile wait for the one load.
/// </summary>
internal sealed class ModuleGraphLoad(ModuleLoader loader, ModuleEntry root)
{
    // What a module it has met takes of the memory, or a text it waits for.
    public const int VisitBytes = 48;

    private const int WaiterBytes = 80;

    private readonly Queue<SourceModule> _toRead = new();
    private readonly HashSet<SourceModule> _visited = [];
    private readonly HashSet<ModuleEntry> _awaited = [];
    private readonly List<(JsPromise? Promise, Action<ModuleGraphLoad, JsPromise?> Finished)> _waiters = [];
    private bool _advancing;
    private bool _isFinished;

    public ModuleEntry Root { get; } = root;

    // Of all loads that wait together, held by the loader.
    public int Visits => _visited.Count + _awaited.Count;

    // Null once all is there. What an import() is rejected with follows it.
    public ModuleFailure? Failure { get; private set; }

    public JsValue Thrown { get; private set; }

    // `promise` is that of the import() that asks, or null.
    public void Join(JsPromise? promise, Action<ModuleGraphLoad, JsPromise?> finished)
    {
        Heap.Allocate(WaiterBytes);
        _waiters.Add((promise, finished));
    }

    // In the task of the script that asked, whose limits hold; whoever waits is told when they end it.
    public void Start()
    {
        try
        {
            Need(Root);
            Advance(isTask: true);
        }
        catch (ScriptStoppedException)
        {
            if (!_isFinished)
                Fail(ModuleLoader.FetchFailure(Root, "The modules it needs were not looked through to the end"), default);
            throw;
        }
    }

    // An entry this load waits for has its module or its failure.
    public void Settled(ModuleEntry entry)
    {
        if (_isFinished)
            return;
        _awaited.Remove(entry);
        loader.Forget(1);
        Need(entry);
        Advance(isTask: false);
    }

    private void Need(ModuleEntry entry)
    {
        if (_isFinished)
            return;
        if (entry.Failure is { } failure)
            Fail(failure, entry.Thrown);
        else if (entry.Record is SourceModule { IsLoaded: false } module)
        {
            if (_visited.Add(module) && Counts())
                _toRead.Enqueue(module);
        }
        else if (entry.Record is null && _awaited.Add(entry) && Counts())
            (entry.Waiting ??= []).Add(this);
    }

    private bool Counts()
    {
        if (loader.Meet())
            return true;
        Fail(ModuleLoader.FetchFailure(Root, "Too many modules wait for others"), default);
        return false;
    }

    private void Fail(ModuleFailure failure, JsValue thrown)
    {
        Failure = failure;
        Thrown = thrown;
        Finish();
    }

    // A host that has the text at hand answers while it is asked, which lands here again: one loop does it all.
    private void Advance(bool isTask)
    {
        if (_advancing)
            return;
        _advancing = true;
        while (!_isFinished && _toRead.TryDequeue(out SourceModule? module))
        {
            if (isTask)
                Heap.Step(1 + module.Requested.Length);
            for (int i = 0; i < module.Requested.Length && !_isFinished; i++)
            {
                if (module.Requested[i] is null && !loader.TryResolve(module, i, out ModuleFailure? failure, out JsValue thrown))
                    Fail(failure!, thrown);
                else
                    Need(module.Requested[i]!);
            }
        }
        _advancing = false;
        if (_isFinished || _awaited.Count > 0)
            return;
        foreach (SourceModule module in _visited)
            module.IsLoaded = true;
        Finish();
    }

    private void Finish()
    {
        _isFinished = true;
        loader.Finished(this);
        foreach (ModuleEntry entry in _awaited)
            entry.Waiting?.Remove(this);
        foreach ((JsPromise? promise, Action<ModuleGraphLoad, JsPromise?> finished) in _waiters)
            finished(this, promise);
    }

    public void Trace(HeapTracer tracer)
    {
        tracer.Add((long)Visits * VisitBytes + (long)_waiters.Count * WaiterBytes);
        tracer.Visit(Root.Record);
        tracer.Visit(Thrown);
        foreach ((JsPromise? promise, _) in _waiters)
            tracer.Visit(promise);
        foreach (SourceModule module in _visited)
            tracer.Visit(module);
    }
}
