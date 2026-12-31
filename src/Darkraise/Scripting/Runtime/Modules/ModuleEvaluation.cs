namespace Darkraise.Scripting.Runtime;

/// <summary>
/// Runs linked modules, each once and those it needs before it (ECMA-262, Cyclic Module Record Evaluate). A module that
/// waits at an <c>await</c> holds those that need it and no other.
/// </summary>
internal sealed class ModuleEvaluation(Realm realm)
{
    private long _asyncOrder;

    // The promise of the module's evaluation, the same for each call.
    public JsPromise Evaluate(ModuleRecord record)
    {
        if (record is not SourceModule module)
        {
            JsPromise done = realm.NewAsyncPromise();
            realm.ResolvePromise(done, JsValue.Undefined);
            return done;
        }
        if (module.Status is ModuleStatus.EvaluatingAsync or ModuleStatus.Evaluated)
            module = module.CycleRoot ?? module;
        if (module.Evaluation is { } running)
            return running;
        JsPromise promise = module.Evaluation = realm.NewAsyncPromise();
        var stack = new List<SourceModule>();
        JsException? thrown = null;
        try
        {
            Visit(module, stack, 0);
        }
        catch (JsException e)
        {
            thrown = e;
        }
        catch (ScriptStoppedException)
        {
            foreach (SourceModule member in stack)
                End(member);
            throw;
        }
        if (thrown is not null)
        {
            JsValue reason = realm.Materialize(thrown);
            foreach (SourceModule member in stack)
                Fail(member, reason);
            realm.RejectPromise(promise, reason);
        }
        else if (module.AsyncOrder <= 0)
            realm.ResolvePromise(promise, JsValue.Undefined);
        return promise;
    }

    private static void Fail(SourceModule module, JsValue reason)
    {
        module.Status = ModuleStatus.Evaluated;
        module.Error = reason;
        module.HasError = true;
        module.AsyncOrder = module.AsyncOrder == 0 ? 0 : -1;
        module.Frame = null;
    }

    // A limit ended the task in which the module ran, so that no error object can be made of it now.
    private static void End(SourceModule module)
    {
        Fail(module, JsValue.Undefined);
        module.WasEnded = true;
        // The next that asks gets the error.
        module.Evaluation = null;
    }

    private JsException ErrorOf(SourceModule module)
    {
        if (module.WasEnded)
        {
            module.Error = realm
                .CreateError(ErrorType.RangeError, "The module was ended while it ran", new SourcePosition(module.Source, 0))
                .AsValue();
            module.WasEnded = false;
        }
        return new JsException(module.Error);
    }

    // InnerModuleEvaluation: the modules of a cycle stay on the stack until the first of them is done.
    private int Visit(SourceModule module, List<SourceModule> stack, int index)
    {
        if (module.Status is ModuleStatus.EvaluatingAsync or ModuleStatus.Evaluated)
            return module.HasError ? throw ErrorOf(module) : index;
        if (module.Status == ModuleStatus.Evaluating)
            return index;
        Heap.Step();
        Interpreter.EnsureStack();
        module.Status = ModuleStatus.Evaluating;
        module.Index = module.Ancestor = index++;
        module.PendingDependencies = 0;
        stack.Add(module);
        for (int i = 0; i < module.Requested.Length; i++)
        {
            if (module.Request(i) is not SourceModule required)
                continue;
            index = Visit(required, stack, index);
            if (required.Status == ModuleStatus.Evaluating)
                module.Ancestor = Math.Min(module.Ancestor, required.Ancestor);
            else
            {
                required = required.CycleRoot!;
                if (required.HasError)
                    throw ErrorOf(required);
            }
            if (required.AsyncOrder > 0)
            {
                module.PendingDependencies++;
                required.AsyncParents.Add(module);
            }
        }
        if (module.PendingDependencies > 0 || module.Syntax.HasAwait)
        {
            module.AsyncOrder = ++_asyncOrder;
            if (module.PendingDependencies == 0)
                RunAsync(module);
        }
        else
            Run(module);
        if (module.Ancestor != module.Index)
            return index;
        SourceModule member;
        do
        {
            member = stack[^1];
            stack.RemoveAt(stack.Count - 1);
            member.Status = member.AsyncOrder == 0 ? ModuleStatus.Evaluated : ModuleStatus.EvaluatingAsync;
            member.CycleRoot = module;
        } while (member != module);
        return index;
    }

    private void Run(SourceModule module)
    {
        Frame frame = module.Frame!;
        module.Frame = null;
        realm.Interpreter.RunModule(frame);
    }

    // ExecuteAsyncModule.
    private void RunAsync(SourceModule module)
    {
        JsPromise body = module.Frame!.AsyncPromise!;
        realm.PerformThen(
            body,
            new ModuleReaction(realm, ModuleReactionKind.Done) { Module = module }.AsValue(),
            new ModuleReaction(realm, ModuleReactionKind.Failed) { Module = module }.AsValue(),
            null
        );
        Run(module);
    }

    // AsyncModuleExecutionFulfilled: runs the modules that waited for this one alone, in the order they began to wait.
    public void Fulfilled(SourceModule module)
    {
        if (module.Status == ModuleStatus.Evaluated)
            return;
        Complete(module);
        var ready = new List<SourceModule>();
        Gather(module, ready);
        ready.Sort(static (a, b) => a.AsyncOrder.CompareTo(b.AsyncOrder));
        foreach (SourceModule next in ready)
        {
            if (next.Status == ModuleStatus.Evaluated)
                continue;
            if (next.Syntax.HasAwait)
            {
                RunAsync(next);
                continue;
            }
            JsException? thrown = null;
            try
            {
                Run(next);
            }
            catch (JsException e)
            {
                thrown = e;
            }
            catch (ScriptStoppedException)
            {
                End(next);
                throw;
            }
            if (thrown is null)
                Complete(next);
            else
                Rejected(next, realm.Materialize(thrown));
        }
    }

    private void Complete(SourceModule module)
    {
        module.AsyncOrder = -1;
        module.Status = ModuleStatus.Evaluated;
        if (module.Evaluation is { } evaluation)
            realm.ResolvePromise(evaluation, JsValue.Undefined);
    }

    private static void Gather(SourceModule module, List<SourceModule> ready)
    {
        Interpreter.EnsureStack();
        foreach (SourceModule parent in module.AsyncParents)
        {
            Heap.Step();
            if (
                parent.Status == ModuleStatus.Evaluated
                || parent.CycleRoot is { HasError: true }
                || parent.PendingDependencies == 0
            )
                continue;
            if (--parent.PendingDependencies > 0)
                continue;
            ready.Add(parent);
            if (!parent.Syntax.HasAwait)
                Gather(parent, ready);
        }
    }

    // AsyncModuleExecutionRejected: the error is that of every module that waited.
    public void Rejected(SourceModule module, JsValue reason)
    {
        var failed = new Stack<SourceModule>();
        failed.Push(module);
        while (failed.TryPop(out SourceModule? next))
        {
            Heap.Step();
            if (next.Status == ModuleStatus.Evaluated)
                continue;
            Fail(next, reason);
            if (next.Evaluation is { } evaluation)
                realm.RejectPromise(evaluation, reason);
            for (int i = next.AsyncParents.Count - 1; i >= 0; i--)
                failed.Push(next.AsyncParents[i]);
        }
    }
}

internal enum ModuleReactionKind
{
    Done,
    Failed,

    // Of an import(): its promise gets the module's namespace, or the error.
    Namespace,
    Refused,
}

/// <summary>What goes on once a module's code, or what an <c>import()</c> asked for, has run.</summary>
internal sealed class ModuleReaction(Realm realm, ModuleReactionKind kind) : JsFunction(realm, realm.FunctionPrototype)
{
    public required ModuleRecord Module { get; init; }

    public JsPromise? Promise { get; init; }

    public override bool IsConstructor => false;

    public override JsValue Call(JsValue thisValue, ReadOnlySpan<JsValue> arguments)
    {
        JsValue value = arguments.Length > 0 ? arguments[0] : JsValue.Undefined;
        switch (kind)
        {
            case ModuleReactionKind.Done:
                Realm.ModuleEvaluation.Fulfilled((SourceModule)Module);
                break;
            case ModuleReactionKind.Failed:
                Realm.ModuleEvaluation.Rejected((SourceModule)Module, value);
                break;
            case ModuleReactionKind.Namespace:
                Realm.ResolvePromise(Promise!, Module.GetNamespace(Realm));
                break;
            default:
                Realm.RejectPromise(Promise!, value);
                break;
        }
        return JsValue.Undefined;
    }

    public override JsValue Construct(ReadOnlySpan<JsValue> arguments, JsObject newTarget) =>
        throw JsException.Type("is not a constructor");

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Module);
        tracer.Visit(Promise);
    }
}
