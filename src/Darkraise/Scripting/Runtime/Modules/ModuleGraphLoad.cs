namespace Darkraise.Scripting.Runtime;

/// <summary>
/// Gets a module and all it needs, however far (LoadRequestedModules): each text once, those a text names as soon as it is
/// read. The first failure ends it.
/// </summary>
internal sealed class ModuleGraphLoad(ModuleLoader loader, ModuleEntry root, Action<ModuleGraphLoad> finished)
{
    private readonly Queue<SourceModule> _toRead = new();
    private readonly HashSet<SourceModule> _visited = [];
    private int _pending;
    private bool _advancing;
    private bool _isFinished;

    public ModuleEntry Root { get; } = root;

    // Of the import() that asked, or null.
    public JsPromise? Promise { get; init; }

    // Null once all is there. What an import() is rejected with follows it.
    public ModuleFailure? Failure { get; private set; }

    public JsValue Thrown { get; private set; }

    public void Start()
    {
        Need(Root);
        Advance();
    }

    // An entry this load waits for has its module or its failure.
    public void Settled(ModuleEntry entry)
    {
        _pending--;
        if (_isFinished)
            return;
        Need(entry);
        Advance();
    }

    private void Need(ModuleEntry entry)
    {
        if (_isFinished)
            return;
        if (entry.Failure is { } failure)
            Fail(failure, entry.Thrown);
        else if (entry.Record is SourceModule { IsLoaded: false } module)
            _toRead.Enqueue(module);
        else if (entry.Record is null)
        {
            _pending++;
            (entry.Waiting ??= []).Add(this);
        }
    }

    private void Fail(ModuleFailure failure, JsValue thrown)
    {
        Failure = failure;
        Thrown = thrown;
        Finish();
    }

    // A host that has the text at hand answers while it is asked, which lands here again: one loop does it all.
    private void Advance()
    {
        if (_advancing)
            return;
        _advancing = true;
        while (!_isFinished && _toRead.TryDequeue(out SourceModule? module))
        {
            if (!_visited.Add(module))
                continue;
            for (int i = 0; i < module.Requested.Length && !_isFinished; i++)
            {
                if (module.Requested[i] is null && !loader.TryResolve(module, i, out ModuleFailure? failure, out JsValue thrown))
                    Fail(failure!, thrown);
                else
                    Need(module.Requested[i]!);
            }
        }
        _advancing = false;
        if (_isFinished || _pending > 0)
            return;
        foreach (SourceModule module in _visited)
            module.IsLoaded = true;
        Finish();
    }

    private void Finish()
    {
        _isFinished = true;
        finished(this);
    }

    public void Trace(HeapTracer tracer)
    {
        tracer.Visit(Root.Record);
        tracer.Visit(Promise);
        tracer.Visit(Thrown);
        foreach (SourceModule module in _visited)
            tracer.Visit(module);
    }
}
