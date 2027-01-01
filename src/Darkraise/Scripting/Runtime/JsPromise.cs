namespace Darkraise.Scripting.Runtime;

internal enum PromiseState
{
    Pending,
    Fulfilled,
    Rejected,
}

/// <summary>A promise: its state, its result, and the reactions waiting for it to settle.</summary>
internal sealed class JsPromise : JsObject
{
    private const int ExtraBytes = 48;

    private List<PromiseReaction>? _reactions;

    public JsPromise(JsObject prototype)
        : base(prototype) => Heap.Allocate(ExtraBytes);

    public PromiseState State { get; private set; }

    public JsValue Result { get; private set; }

    // Whether a reaction was ever added: a promise rejected without one is reported at the end of the checkpoint.
    public bool IsHandled { get; set; }

    // The page's scripts were told that nobody handles it: they are told too when somebody does.
    public bool IsToldRejected { get; set; }

    // The origin of the script that rejected it while nobody handled it (ScriptSource.Origin), or null for none.
    public object? RejectedBy { get; set; }

    public void AddReaction(PromiseReaction reaction)
    {
        Heap.Allocate(IntPtr.Size);
        (_reactions ??= []).Add(reaction);
    }

    // Settles the promise and hands back the reactions to queue, in the order they were added.
    public List<PromiseReaction>? Settle(PromiseState state, JsValue result)
    {
        State = state;
        Result = result;
        List<PromiseReaction>? reactions = _reactions;
        _reactions = null;
        return reactions;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(ExtraBytes);
        tracer.Visit(Result);
        if (_reactions is null)
            return;
        tracer.Add(Heap.HeaderBytes + (long)_reactions.Capacity * IntPtr.Size);
        foreach (PromiseReaction reaction in _reactions)
            tracer.Visit(reaction);
    }
}

/// <summary>
/// What runs when a promise settles: a <c>then</c>'s two handlers and the capability of the promise it returned, or an
/// awaiting async function's frame.
/// </summary>
internal sealed class PromiseReaction : HeapItem
{
    private const int Bytes = 64 + Heap.HeaderBytes;

    public PromiseReaction(PromiseCapability? capability, JsValue onFulfilled, JsValue onRejected, object? madeBy)
        : base(Bytes)
    {
        Capability = capability;
        OnFulfilled = onFulfilled;
        OnRejected = onRejected;
        MadeBy = madeBy;
    }

    public PromiseReaction(Frame resume)
        : base(Bytes) => Resume = resume;

    public PromiseCapability? Capability { get; }

    public JsValue OnFulfilled { get; }

    public JsValue OnRejected { get; }

    // The origin of the script that made it, which rejects the promise it settles when no handler takes the reason.
    public object? MadeBy { get; }

    public Frame? Resume { get; }

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Bytes);
        tracer.Visit(Capability);
        tracer.Visit(OnFulfilled);
        tracer.Visit(OnRejected);
        if (Resume?.AsyncGenerator is { } generator)
            tracer.Visit(generator);
        else
            Resume?.Trace(tracer);
    }
}

/// <summary>
/// A promise with the functions that settle it. One made for %Promise% itself settles its promise directly, as the
/// functions <c>new Promise</c> would give it do.
/// </summary>
internal sealed class PromiseCapability : HeapItem
{
    private const int Bytes = 64 + Heap.HeaderBytes;

    public PromiseCapability(JsPromise own)
        : base(Bytes)
    {
        Promise = own;
        Own = own;
    }

    public PromiseCapability()
        : base(Bytes) { }

    public JsObject? Promise { get; set; }

    public JsPromise? Own { get; }

    public JsValue ResolveFunction { get; set; }

    public JsValue RejectFunction { get; set; }

    private bool _alreadyResolved;

    public void Resolve(Realm realm, JsValue value)
    {
        if (Own is not null)
        {
            if (!_alreadyResolved)
            {
                _alreadyResolved = true;
                realm.ResolvePromise(Own, value);
            }
            return;
        }
        ((JsFunction)ResolveFunction.AsObject).Call(JsValue.Undefined, [value]);
    }

    public void Reject(Realm realm, JsValue reason, object? by = null)
    {
        if (Own is not null)
        {
            if (!_alreadyResolved)
            {
                _alreadyResolved = true;
                realm.RejectPromise(Own, reason, by);
            }
            return;
        }
        ((JsFunction)RejectFunction.AsObject).Call(JsValue.Undefined, [reason]);
    }

    // The reject function as a value, for an `then` call on another promise: one is made for %Promise%'s own.
    public JsValue RejectValue(Realm realm)
    {
        if (Own is null)
            return RejectFunction;
        if (RejectFunction.IsUndefined)
            RejectFunction = new PromiseFunction(realm, PromiseFunctionKind.CapabilityReject, 1) { Capability = this }.AsValue();
        return RejectFunction;
    }

    public JsValue ResolveValue(Realm realm)
    {
        if (Own is null)
            return ResolveFunction;
        if (ResolveFunction.IsUndefined)
            ResolveFunction = new PromiseFunction(realm, PromiseFunctionKind.CapabilityResolve, 1)
            {
                Capability = this,
            }.AsValue();
        return ResolveFunction;
    }

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Bytes);
        tracer.Visit(Promise);
        tracer.Visit(ResolveFunction);
        tracer.Visit(RejectFunction);
    }
}

/// <summary>A promise job: a reaction to run, or a thenable to adopt.</summary>
internal abstract class Microtask(long bytes) : HeapItem(bytes)
{
    // Of the script that left it, or null for none.
    public virtual object? Origin => null;

    public abstract void Run(Realm realm);
}

/// <summary>NewPromiseReactionJob: runs one handler of a reaction with the settled promise's result.</summary>
internal sealed class PromiseReactionJob(PromiseReaction reaction, bool rejected, JsValue argument) : Microtask(Bytes)
{
    private const int Bytes = 48 + Heap.HeaderBytes;

    public override object? Origin => reaction.MadeBy;

    public override void Run(Realm realm)
    {
        if (reaction.Resume is { } frame)
        {
            (frame.Function?.Realm ?? realm).Interpreter.Resume(frame, argument, rejected);
            return;
        }
        JsValue handler = rejected ? reaction.OnRejected : reaction.OnFulfilled;
        JsValue result;
        bool threw;
        object? by = reaction.MadeBy;
        if (handler.ObjectOrNull is JsFunction function)
        {
            JsException? exception = null;
            result = JsValue.Undefined;
            try
            {
                result = function.Call(JsValue.Undefined, [argument]);
            }
            catch (JsException e)
            {
                exception = e;
            }
            threw = exception is not null;
            if (threw)
            {
                result = realm.Materialize(exception!);
                by = exception!.Position.Source?.Origin ?? by;
            }
        }
        else
        {
            result = argument;
            threw = rejected;
        }
        if (reaction.Capability is not { } capability)
            return;
        if (threw)
            capability.Reject(realm, result, by);
        else
            capability.Resolve(realm, result);
    }

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Bytes);
        tracer.Visit(reaction);
        tracer.Visit(argument);
    }
}

/// <summary>NewPromiseResolveThenableJob: calls a thenable's <c>then</c> with functions that settle the promise.</summary>
internal sealed class PromiseThenableJob(JsPromise promise, JsValue thenable, JsFunction then, object? origin) : Microtask(Bytes)
{
    private const int Bytes = 48 + Heap.HeaderBytes;

    public override object? Origin => origin;

    public override void Run(Realm realm)
    {
        (PromiseFunction resolve, PromiseFunction reject) = realm.CreateResolvingFunctions(promise);
        JsException? exception = null;
        try
        {
            then.Call(thenable, [resolve.AsValue(), reject.AsValue()]);
        }
        catch (JsException e)
        {
            exception = e;
        }
        if (exception is not null)
            reject.Call(JsValue.Undefined, [realm.Materialize(exception)]);
    }

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Bytes);
        tracer.Visit(promise);
        tracer.Visit(thenable);
        tracer.Visit(then);
    }
}

internal enum PromiseFunctionKind
{
    // The resolving functions of a promise.
    Resolve,
    Reject,

    // GetCapabilitiesExecutor.
    Executor,

    // A capability of %Promise% handed to script.
    CapabilityResolve,
    CapabilityReject,

    // The element functions of Promise.all, allSettled and any.
    AllResolve,
    AllSettledResolve,
    AllSettledReject,
    AnyReject,

    // Promise.prototype.finally.
    ThenFinally,
    CatchFinally,
    ReturnValue,
    ThrowValue,

    // The value of a return() on an ended async generator settled.
    GeneratorReturn,
    GeneratorThrow,

    // %AsyncFromSyncIterator%: the value of a step settled.
    SyncIteratorValue,
    SyncIteratorDone,
    SyncIteratorClose,
}

/// <summary>The functions promises hand to scripts, with the state each closes over.</summary>
internal sealed class PromiseFunction : JsFunction
{
    private const int ExtraBytes = 80;

    public PromiseFunction(Realm realm, PromiseFunctionKind kind, int length)
        : base(realm, realm.FunctionPrototype)
    {
        Heap.Allocate(ExtraBytes);
        Kind = kind;
        AddLengthAndName(length, "");
    }

    public PromiseFunctionKind Kind { get; }

    public JsPromise? Promise { get; init; }

    // Shared by a pair of functions of which only the first call counts.
    public PromiseFlag? Flag { get; init; }

    public PromiseCapability? Capability { get; init; }

    public PromiseElements? Elements { get; init; }

    public int Index { get; init; }

    // finally's callback, or the value a thunk returns or throws.
    public JsValue Value { get; init; }

    public JsObject? Constructor { get; init; }

    public JsAsyncGenerator? Generator { get; init; }

    public IteratorRecord? Iterator { get; init; }

    public override bool IsConstructor => false;

    public override JsValue Call(JsValue thisValue, ReadOnlySpan<JsValue> arguments)
    {
        Interpreter.EnsureStack();
        return Kind == PromiseFunctionKind.Executor
            ? Execute(arguments)
            : Realm.CallPromiseFunction(this, arguments.Length > 0 ? arguments[0] : JsValue.Undefined);
    }

    public override JsValue Construct(ReadOnlySpan<JsValue> arguments, JsObject newTarget) =>
        throw JsException.Type("anonymous is not a constructor");

    // GetCapabilitiesExecutor: keeps the two functions a promise constructor hands it.
    private JsValue Execute(ReadOnlySpan<JsValue> arguments)
    {
        PromiseCapability capability = Capability!;
        if (!capability.ResolveFunction.IsUndefined || !capability.RejectFunction.IsUndefined)
            throw JsException.Type("Promise executor has already been invoked with non-undefined arguments");
        capability.ResolveFunction = arguments.Length > 0 ? arguments[0] : JsValue.Undefined;
        capability.RejectFunction = arguments.Length > 1 ? arguments[1] : JsValue.Undefined;
        return JsValue.Undefined;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(ExtraBytes);
        tracer.Visit(Promise);
        tracer.Visit(Capability);
        tracer.Visit(Elements);
        tracer.Visit(Value);
        tracer.Visit(Constructor);
        tracer.Visit(Generator);
        tracer.Visit(Iterator);
    }
}

internal sealed class PromiseFlag
{
    public bool Done;
}

/// <summary>The values or errors Promise.all, allSettled and any gather, and how many are still to come.</summary>
internal sealed class PromiseElements(PromiseCapability capability) : HeapItem(Bytes)
{
    private const int Bytes = 40 + 2 * Heap.HeaderBytes;

    public PromiseCapability Capability { get; } = capability;

    public List<JsValue> Values { get; } = [];

    public int Remaining { get; set; } = 1;

    public void Add()
    {
        Heap.Allocate(Heap.ValueBytes);
        Values.Add(JsValue.Undefined);
    }

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Bytes + (long)Values.Capacity * Heap.ValueBytes);
        tracer.Visit(Capability);
        foreach (JsValue value in Values)
            tracer.Visit(value);
    }
}
