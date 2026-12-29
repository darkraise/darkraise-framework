namespace Darkraise.Scripting.Runtime;

// Promise, the job queue and the rejections no handler took.
internal sealed partial class Realm
{
    private readonly Queue<Microtask> _microtasks = new();
    private readonly List<JsPromise> _rejected = [];
    private JsObject? _promisePrototype;
    private NativeFunction? _promiseConstructor;

    public JsObject PromisePrototype => _promisePrototype!;

    public int PendingMicrotasks => _microtasks.Count;

    public bool HasRejections => _rejected.Count > 0;

    public void Enqueue(Microtask job)
    {
        Heap.Allocate(IntPtr.Size);
        _microtasks.Enqueue(job);
    }

    public JsValue DrainMicrotasks()
    {
        while (_microtasks.TryDequeue(out Microtask? job))
            job.Run(this);
        return JsValue.Undefined;
    }

    // HostPromiseRejectionTracker's list: the promises rejected while they had no reaction and still have none.
    public List<JsValue> TakeUnhandledRejections()
    {
        var reasons = new List<JsValue>();
        foreach (JsPromise promise in _rejected)
        {
            if (!promise.IsHandled)
                reasons.Add(promise.Result);
        }
        _rejected.Clear();
        return reasons;
    }

    private void TracePromises(HeapTracer tracer)
    {
        tracer.Visit(_promisePrototype);
        tracer.Visit(_promiseConstructor);
        tracer.Add((long)(_microtasks.Count + _rejected.Capacity) * IntPtr.Size);
        foreach (Microtask job in _microtasks)
            tracer.Visit(job);
        foreach (JsPromise promise in _rejected)
            tracer.Visit(promise);
    }

    private void AddPromise()
    {
        _promisePrototype = new JsObject(ObjectPrototype);
        _promiseConstructor = Constructor(
            "Promise",
            1,
            _promisePrototype,
            static (_, _, _) => throw JsException.Type("Promise constructor cannot be invoked without 'new'"),
            static (realm, arguments, newTarget) => realm.NewPromise(Argument(arguments, 0), newTarget)
        );
        NativeFunction promise = _promiseConstructor;
        Method(promise, "all", 1, static (realm, self, arguments) => realm.Combine(self, Argument(arguments, 0), Combinator.All));
        Method(
            promise,
            "allSettled",
            1,
            static (realm, self, arguments) => realm.Combine(self, Argument(arguments, 0), Combinator.AllSettled)
        );
        Method(promise, "any", 1, static (realm, self, arguments) => realm.Combine(self, Argument(arguments, 0), Combinator.Any));
        Method(
            promise,
            "race",
            1,
            static (realm, self, arguments) => realm.Combine(self, Argument(arguments, 0), Combinator.Race)
        );
        Method(
            promise,
            "reject",
            1,
            static (realm, self, arguments) =>
            {
                PromiseCapability capability = realm.NewPromiseCapability(self);
                capability.Reject(realm, Argument(arguments, 0));
                return capability.Promise!.AsValue();
            }
        );
        Method(
            promise,
            "resolve",
            1,
            static (realm, self, arguments) =>
            {
                if (self.ObjectOrNull is not { } constructor)
                    throw JsException.Type("PromiseResolve called on non-object");
                return realm.PromiseResolve(constructor, Argument(arguments, 0)).AsValue();
            }
        );
        Method(
            promise,
            "try",
            1,
            static (realm, self, arguments) =>
            {
                if (self.ObjectOrNull is null)
                    throw JsException.Type("Promise.try called on non-object");
                PromiseCapability capability = realm.NewPromiseCapability(self);
                JsValue result = JsValue.Undefined;
                JsException? exception = null;
                try
                {
                    if (Argument(arguments, 0).ObjectOrNull is not JsFunction callback)
                        throw JsException.Type($"{Operations.DescribeTyped(Argument(arguments, 0))} is not a function");
                    result = callback.Call(JsValue.Undefined, arguments.Length > 1 ? arguments[1..] : []);
                }
                catch (JsException e)
                {
                    exception = e;
                }
                if (exception is null)
                    capability.Resolve(realm, result);
                else
                    capability.Reject(realm, realm.Materialize(exception));
                return capability.Promise!.AsValue();
            }
        );
        Method(
            promise,
            "withResolvers",
            0,
            static (realm, self, _) =>
            {
                PromiseCapability capability = realm.NewPromiseCapability(self);
                var result = new JsObject(realm.ObjectPrototype);
                result.CreateDataProperty("promise", capability.Promise!.AsValue());
                result.CreateDataProperty("resolve", capability.ResolveValue(realm));
                result.CreateDataProperty("reject", capability.RejectValue(realm));
                return result.AsValue();
            }
        );
        Accessor(promise, SymbolSpecies, "[Symbol.species]", static (_, self, _) => self);

        Method(
            _promisePrototype,
            "catch",
            1,
            static (realm, self, arguments) => realm.Invoke(self, "then", JsValue.Undefined, Argument(arguments, 0))
        );
        Method(_promisePrototype, "finally", 1, static (realm, self, arguments) => realm.Finally(self, Argument(arguments, 0)));
        Method(
            _promisePrototype,
            "then",
            2,
            static (realm, self, arguments) =>
            {
                if (self.ObjectOrNull is not JsPromise promise)
                {
                    throw JsException.Type(
                        $"Method Promise.prototype.then called on incompatible receiver {Operations.DescribeTyped(self)}"
                    );
                }
                JsObject constructor = realm.SpeciesConstructor(promise, realm._promiseConstructor!);
                PromiseCapability capability = realm.NewPromiseCapability(constructor.AsValue());
                realm.PerformThen(promise, Argument(arguments, 0), Argument(arguments, 1), capability);
                return capability.Promise!.AsValue();
            }
        );
        _promisePrototype.Add(SymbolToStringTag, "Promise", PropertyFlags.Configurable);
    }

    private JsValue NewPromise(JsValue executor, JsObject newTarget)
    {
        if (executor.ObjectOrNull is not JsFunction function)
            throw JsException.Type($"Promise resolver {Operations.DescribeTyped(executor)} is not a function");
        var promise = new JsPromise(PrototypeFor(newTarget, _promisePrototype!));
        (PromiseFunction resolve, PromiseFunction reject) = CreateResolvingFunctions(promise);
        JsException? exception = null;
        try
        {
            function.Call(JsValue.Undefined, [resolve.AsValue(), reject.AsValue()]);
        }
        catch (JsException e)
        {
            exception = e;
        }
        if (exception is not null)
            reject.Call(JsValue.Undefined, [Materialize(exception)]);
        return promise.AsValue();
    }

    public (PromiseFunction Resolve, PromiseFunction Reject) CreateResolvingFunctions(JsPromise promise)
    {
        var flag = new PromiseFlag();
        return (
            new PromiseFunction(this, PromiseFunctionKind.Resolve, 1) { Promise = promise, Flag = flag },
            new PromiseFunction(this, PromiseFunctionKind.Reject, 1) { Promise = promise, Flag = flag }
        );
    }

    // The steps of a promise resolve function past its already-resolved check.
    public void ResolvePromise(JsPromise promise, JsValue resolution)
    {
        if (resolution.ObjectOrNull is not { } obj)
        {
            FulfillPromise(promise, resolution);
            return;
        }
        if (obj == promise)
        {
            RejectPromise(
                promise,
                CreateError(ErrorType.TypeError, "Chaining cycle detected for promise #<Promise>", Interpreter.CurrentPosition)
                    .AsValue()
            );
            return;
        }
        JsValue then = JsValue.Undefined;
        JsException? exception = null;
        try
        {
            then = obj.Get("then", resolution);
        }
        catch (JsException e)
        {
            exception = e;
        }
        if (exception is not null)
            RejectPromise(promise, Materialize(exception));
        else if (then.ObjectOrNull is JsFunction function)
            Enqueue(new PromiseThenableJob(promise, resolution, function));
        else
            FulfillPromise(promise, resolution);
    }

    private void FulfillPromise(JsPromise promise, JsValue value) =>
        Trigger(promise.Settle(PromiseState.Fulfilled, value), rejected: false, value);

    public void RejectPromise(JsPromise promise, JsValue reason)
    {
        List<PromiseReaction>? reactions = promise.Settle(PromiseState.Rejected, reason);
        if (!promise.IsHandled)
        {
            Heap.Allocate(IntPtr.Size);
            _rejected.Add(promise);
        }
        Trigger(reactions, rejected: true, reason);
    }

    private void Trigger(List<PromiseReaction>? reactions, bool rejected, JsValue argument)
    {
        if (reactions is null)
            return;
        foreach (PromiseReaction reaction in reactions)
            Enqueue(new PromiseReactionJob(reaction, rejected, argument));
    }

    // PerformPromiseThen.
    public void PerformThen(JsPromise promise, JsValue onFulfilled, JsValue onRejected, PromiseCapability? capability) =>
        AddReaction(
            promise,
            new PromiseReaction(
                capability,
                onFulfilled.ObjectOrNull is JsFunction ? onFulfilled : JsValue.Undefined,
                onRejected.ObjectOrNull is JsFunction ? onRejected : JsValue.Undefined
            )
        );

    private void AddReaction(JsPromise promise, PromiseReaction reaction)
    {
        switch (promise.State)
        {
            case PromiseState.Pending:
                promise.AddReaction(reaction);
                break;
            case PromiseState.Fulfilled:
                Enqueue(new PromiseReactionJob(reaction, rejected: false, promise.Result));
                break;
            default:
                Enqueue(new PromiseReactionJob(reaction, rejected: true, promise.Result));
                break;
        }
        promise.IsHandled = true;
    }

    // import(): no module is loaded, with Chrome's messages.
    public JsPromise RefuseImport(JsValue specifier)
    {
        JsPromise promise = NewAsyncPromise();
        try
        {
            string name = Operations.Shortened(Operations.ToString(this, specifier));
            bool isPath = name.StartsWith('/') || name.StartsWith("./", StringComparison.Ordinal);
            isPath |= name.StartsWith("../", StringComparison.Ordinal) || Uri.TryCreate(name, UriKind.Absolute, out _);
            throw JsException.Type(
                isPath ? $"Failed to fetch dynamically imported module: {name}" : $"Failed to resolve module specifier '{name}'"
            );
        }
        catch (JsException e)
        {
            RejectPromise(promise, Materialize(e));
        }
        return promise;
    }

    // Await's first steps: the promise it waits on, which resumes the frame when it settles.
    public JsPromise PromiseForAwait(JsValue value) => PromiseResolve(_promiseConstructor!, value);

    public void AwaitPromise(JsPromise promise, Frame frame) => AddReaction(promise, new PromiseReaction(frame));

    public JsPromise NewAsyncPromise() => new(_promisePrototype!);

    // PromiseResolve: the value itself when it is a promise of this constructor, else a new one resolved with it.
    private JsObject PromiseResolve(JsObject constructor, JsValue value)
    {
        if (value.ObjectOrNull is JsPromise promise && promise.Get("constructor").ObjectOrNull == constructor)
            return promise;
        PromiseCapability capability = NewPromiseCapability(constructor.AsValue());
        capability.Resolve(this, value);
        return capability.Promise!;
    }

    private JsPromise PromiseResolve(NativeFunction constructor, JsValue value) =>
        (JsPromise)PromiseResolve((JsObject)constructor, value);

    // NewPromiseCapability.
    public PromiseCapability NewPromiseCapability(JsValue constructor)
    {
        if (constructor.ObjectOrNull == _promiseConstructor)
            return new PromiseCapability(new JsPromise(_promisePrototype!));
        if (constructor.ObjectOrNull is not JsFunction { IsConstructor: true } function)
            throw JsException.Type($"{Operations.DescribeTyped(constructor)} is not a constructor");
        var capability = new PromiseCapability();
        var executor = new PromiseFunction(this, PromiseFunctionKind.Executor, 2) { Capability = capability };
        JsValue promise = function.Construct([executor.AsValue()], function);
        if (capability.ResolveFunction.ObjectOrNull is not JsFunction || capability.RejectFunction.ObjectOrNull is not JsFunction)
            throw JsException.Type("Promise resolve or reject function is not callable");
        capability.Promise = promise.AsObject;
        return capability;
    }

    public JsObject SpeciesConstructor(JsObject obj, JsObject fallback)
    {
        JsValue constructor = obj.Get("constructor");
        if (constructor.IsUndefined)
            return fallback;
        if (constructor.ObjectOrNull is not { } named)
            throw JsException.Type("The .constructor property is not an object");
        JsValue species = named.Get(SymbolSpecies);
        if (species.IsNullish)
            return fallback;
        if (species.ObjectOrNull is JsFunction { IsConstructor: true } function)
            return function;
        throw JsException.Type("object.constructor[Symbol.species] is not a constructor");
    }

    private JsValue Invoke(JsValue target, string method, JsValue first, JsValue second)
    {
        JsValue function = Operations.GetValue(this, target, method);
        if (function.ObjectOrNull is not JsFunction callable)
            throw JsException.Type($"{Operations.DescribeTyped(function)} is not a function");
        return callable.Call(target, [first, second]);
    }

    private JsValue Finally(JsValue self, JsValue onFinally)
    {
        if (self.ObjectOrNull is not { } promise)
            throw JsException.Type(
                $"Method Promise.prototype.finally called on incompatible receiver {Operations.DescribeTyped(self)}"
            );
        JsObject constructor = SpeciesConstructor(promise, _promiseConstructor!);
        if (onFinally.ObjectOrNull is not JsFunction)
            return Invoke(self, "then", onFinally, onFinally);
        var thenFinally = new PromiseFunction(this, PromiseFunctionKind.ThenFinally, 1)
        {
            Value = onFinally,
            Constructor = constructor,
        };
        var catchFinally = new PromiseFunction(this, PromiseFunctionKind.CatchFinally, 1)
        {
            Value = onFinally,
            Constructor = constructor,
        };
        return Invoke(self, "then", thenFinally.AsValue(), catchFinally.AsValue());
    }

    public JsValue CallPromiseFunction(PromiseFunction function, JsValue argument)
    {
        switch (function.Kind)
        {
            case PromiseFunctionKind.Resolve:
            case PromiseFunctionKind.Reject:
                if (function.Flag!.Done)
                    return JsValue.Undefined;
                function.Flag.Done = true;
                if (function.Kind == PromiseFunctionKind.Resolve)
                    ResolvePromise(function.Promise!, argument);
                else
                    RejectPromise(function.Promise!, argument);
                return JsValue.Undefined;
            case PromiseFunctionKind.CapabilityResolve:
                function.Capability!.Resolve(this, argument);
                return JsValue.Undefined;
            case PromiseFunctionKind.CapabilityReject:
                function.Capability!.Reject(this, argument);
                return JsValue.Undefined;
            case PromiseFunctionKind.ThenFinally:
            case PromiseFunctionKind.CatchFinally:
            {
                JsValue result = ((JsFunction)function.Value.AsObject).Call(JsValue.Undefined, []);
                JsObject promise = PromiseResolve(function.Constructor!, result);
                PromiseFunctionKind thunk =
                    function.Kind == PromiseFunctionKind.ThenFinally
                        ? PromiseFunctionKind.ReturnValue
                        : PromiseFunctionKind.ThrowValue;
                var after = new PromiseFunction(this, thunk, 0) { Value = argument };
                return Invoke(promise.AsValue(), "then", after.AsValue(), JsValue.Undefined);
            }
            case PromiseFunctionKind.ReturnValue:
                return function.Value;
            case PromiseFunctionKind.ThrowValue:
                throw new JsException(function.Value);
            case PromiseFunctionKind.GeneratorReturn:
            case PromiseFunctionKind.GeneratorThrow:
                Interpreter.FinishReturn(function.Generator!, argument, function.Kind == PromiseFunctionKind.GeneratorThrow);
                return JsValue.Undefined;
            case PromiseFunctionKind.SyncIteratorValue:
            case PromiseFunctionKind.SyncIteratorDone:
                return IteratorResult(argument, function.Kind == PromiseFunctionKind.SyncIteratorDone);
            case PromiseFunctionKind.SyncIteratorClose:
                function.Iterator!.IsDone = false;
                function.Iterator.CloseQuietly();
                throw new JsException(argument);
            default:
                return SettleElement(function, argument);
        }
    }

    private JsValue SettleElement(PromiseFunction function, JsValue argument)
    {
        if (function.Flag!.Done)
            return JsValue.Undefined;
        function.Flag.Done = true;
        PromiseElements elements = function.Elements!;
        JsValue value = argument;
        if (function.Kind is PromiseFunctionKind.AllSettledResolve or PromiseFunctionKind.AllSettledReject)
        {
            var entry = new JsObject(ObjectPrototype);
            bool fulfilled = function.Kind == PromiseFunctionKind.AllSettledResolve;
            entry.CreateDataProperty("status", fulfilled ? "fulfilled" : "rejected");
            entry.CreateDataProperty(fulfilled ? "value" : "reason", argument);
            value = entry.AsValue();
        }
        elements.Values[function.Index] = value;
        if (--elements.Remaining == 0)
            FinishElements(elements, function.Kind == PromiseFunctionKind.AnyReject);
        return JsValue.Undefined;
    }

    private void FinishElements(PromiseElements elements, bool any)
    {
        Heap.Allocate((long)elements.Values.Count * Heap.ValueBytes);
        var array = new JsArray(ArrayPrototype, [.. elements.Values]);
        if (any)
            elements.Capability.Reject(this, NewAggregateError(array, "All promises were rejected").AsValue());
        else
            elements.Capability.Resolve(this, array.AsValue());
    }

    private enum Combinator
    {
        All,
        AllSettled,
        Any,
        Race,
    }

    // Promise.all, allSettled, any and race: a capability of the constructor, settled from the iterable's promises.
    private JsValue Combine(JsValue self, JsValue iterable, Combinator combinator)
    {
        PromiseCapability capability = NewPromiseCapability(self);
        JsObject constructor = self.AsObject;
        IteratorRecord? iterator = null;
        JsException? exception = null;
        try
        {
            JsValue resolve = constructor.Get("resolve");
            if (resolve.ObjectOrNull is not JsFunction promiseResolve)
                throw JsException.Type("Promise resolve or reject function is not callable");
            iterator = IteratorRecord.From(this, iterable, null, IterableUse.Argument);
            CombineEach(capability, constructor, promiseResolve, iterator, combinator);
        }
        catch (JsException e)
        {
            exception = e;
        }
        if (exception is not null)
        {
            iterator?.CloseQuietly();
            capability.Reject(this, Materialize(exception));
        }
        return capability.Promise!.AsValue();
    }

    private void CombineEach(
        PromiseCapability capability,
        JsObject constructor,
        JsFunction promiseResolve,
        IteratorRecord iterator,
        Combinator combinator
    )
    {
        PromiseElements? elements = combinator == Combinator.Race ? null : new PromiseElements(capability);
        int index = 0;
        while (iterator.MoveNext(out JsValue next))
        {
            Heap.Step();
            JsValue promise = promiseResolve.Call(constructor.AsValue(), [next]);
            JsValue onFulfilled;
            JsValue onRejected;
            if (elements is null)
            {
                onFulfilled = capability.ResolveValue(this);
                onRejected = capability.RejectValue(this);
            }
            else
            {
                elements.Add();
                elements.Remaining++;
                // A pair shares one flag: the second call of either does nothing.
                var flag = new PromiseFlag();
                (onFulfilled, onRejected) = combinator switch
                {
                    Combinator.All => (
                        Element(PromiseFunctionKind.AllResolve, elements, index, flag),
                        capability.RejectValue(this)
                    ),
                    Combinator.AllSettled => (
                        Element(PromiseFunctionKind.AllSettledResolve, elements, index, flag),
                        Element(PromiseFunctionKind.AllSettledReject, elements, index, flag)
                    ),
                    _ => (capability.ResolveValue(this), Element(PromiseFunctionKind.AnyReject, elements, index, flag)),
                };
            }
            Invoke(promise, "then", onFulfilled, onRejected);
            index++;
        }
        if (elements is not null && --elements.Remaining == 0)
            FinishElements(elements, combinator == Combinator.Any);
    }

    private JsValue Element(PromiseFunctionKind kind, PromiseElements elements, int index, PromiseFlag flag) =>
        new PromiseFunction(this, kind, 1)
        {
            Elements = elements,
            Index = index,
            Flag = flag,
        }.AsValue();
}
