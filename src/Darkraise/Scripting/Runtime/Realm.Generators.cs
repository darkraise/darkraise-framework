using Darkraise.Scripting.Compiling;

namespace Darkraise.Scripting.Runtime;

// The prototypes of generator functions and their objects, and the async iteration of sync iterables.
internal sealed partial class Realm
{
    public JsObject GeneratorFunctionPrototype { get; }

    public JsObject GeneratorPrototype { get; }

    public JsObject AsyncGeneratorFunctionPrototype { get; }

    public JsObject AsyncGeneratorPrototype { get; }

    public JsObject AsyncIteratorPrototype { get; }

    public JsObject FunctionPrototypeFor(FunctionTemplate template) =>
        (template.IsGenerator, template.IsAsync) switch
        {
            (true, true) => AsyncGeneratorFunctionPrototype,
            (true, false) => GeneratorFunctionPrototype,
            (false, true) => AsyncFunctionPrototype,
            _ => FunctionPrototype,
        };

    private void AddGenerators()
    {
        Method(AsyncIteratorPrototype, SymbolAsyncIterator, "[Symbol.asyncIterator]", 0, static (_, self, _) => self);
        AddGeneratorKind("Generator", GeneratorFunctionPrototype, GeneratorPrototype);
        AddGeneratorKind("AsyncGenerator", AsyncGeneratorFunctionPrototype, AsyncGeneratorPrototype);
        AddResumption("next", ResumeMode.Next);
        AddResumption("return", ResumeMode.Return);
        AddResumption("throw", ResumeMode.Throw);
        AddAsyncResumption("next", ResumeMode.Next);
        AddAsyncResumption("return", ResumeMode.Return);
        AddAsyncResumption("throw", ResumeMode.Throw);
    }

    // The function kind's constructor, reached only from its functions: code from strings is refused.
    private void AddGeneratorKind(string name, JsObject functionPrototype, JsObject prototype)
    {
        var constructor = new NativeFunction(
            this,
            $"{name}Function",
            1,
            static (_, _, _) => throw Refusal(),
            static (_, _, _) => throw Refusal()
        );
        constructor.SetPrototype(FunctionPrototype.Get("constructor").ObjectOrNull);
        constructor.Add("prototype", functionPrototype.AsValue(), PropertyFlags.None);
        functionPrototype.Add("constructor", constructor.AsValue(), PropertyFlags.Configurable);
        functionPrototype.Add("prototype", prototype.AsValue(), PropertyFlags.Configurable);
        functionPrototype.Add(SymbolToStringTag, $"{name}Function", PropertyFlags.Configurable);
        prototype.Add("constructor", functionPrototype.AsValue(), PropertyFlags.Configurable);
        prototype.Add(SymbolToStringTag, name, PropertyFlags.Configurable);
    }

    private void AddResumption(string name, ResumeMode mode)
    {
        var function = new NativeFunction(
            this,
            name,
            1,
            (realm, self, arguments) =>
                self.ObjectOrNull is JsGenerator generator
                    ? realm.Interpreter.StepGenerator(generator, mode, Argument(arguments, 0))
                    : throw NotGenerator("Generator", name, self)
        )
        {
            IsIteratorNext = mode == ResumeMode.Next,
            Resumes = mode,
        };
        GeneratorPrototype.Add(name, function.AsValue(), PropertyFlags.Hidden);
    }

    private void AddAsyncResumption(string name, ResumeMode mode)
    {
        var function = new NativeFunction(
            this,
            name,
            1,
            (realm, self, arguments) =>
            {
                if (self.ObjectOrNull is JsAsyncGenerator generator)
                    return realm.Interpreter.RunRequest(generator, mode, Argument(arguments, 0));
                JsPromise refused = realm.NewAsyncPromise();
                realm.RejectPromise(refused, realm.Materialize(NotGenerator("AsyncGenerator", name, self)));
                return refused.AsValue();
            }
        )
        {
            ResumesAsync = mode,
        };
        AsyncGeneratorPrototype.Add(name, function.AsValue(), PropertyFlags.Hidden);
    }

    private static JsException NotGenerator(string kind, string method, JsValue self) =>
        JsException.Type($"Method [{kind}].prototype.{method} called on incompatible receiver {Operations.Describe(self)}");

    private void TraceGenerators(HeapTracer tracer)
    {
        tracer.Visit(GeneratorFunctionPrototype);
        tracer.Visit(GeneratorPrototype);
        tracer.Visit(AsyncGeneratorFunctionPrototype);
        tracer.Visit(AsyncGeneratorPrototype);
        tracer.Visit(AsyncIteratorPrototype);
    }

    // A return() on an ended async generator waits for its value.
    public void AwaitReturn(JsAsyncGenerator generator, JsValue value)
    {
        JsPromise promise = PromiseForAwait(value);
        PerformThen(
            promise,
            new PromiseFunction(this, PromiseFunctionKind.GeneratorReturn, 1) { Generator = generator }.AsValue(),
            new PromiseFunction(this, PromiseFunctionKind.GeneratorThrow, 1) { Generator = generator }.AsValue(),
            null
        );
    }

    // %AsyncFromSyncIteratorPrototype%'s next, throw and return: a promise of the sync iterator's result with its value
    // awaited; a rejected value closes the iterator.
    public JsValue StepSyncIterator(IteratorRecord iterator, ResumeMode mode, JsValue value)
    {
        JsPromise promise = NewAsyncPromise();
        JsException exception;
        try
        {
            StepSyncIterator(iterator, mode, value, promise);
            return promise.AsValue();
        }
        catch (JsException e)
        {
            exception = e;
        }
        RejectPromise(promise, Materialize(exception));
        return promise.AsValue();
    }

    private void StepSyncIterator(IteratorRecord iterator, ResumeMode mode, JsValue value, JsPromise promise)
    {
        // V8 closes the iterator when its own next or throw fails, not only when a value it gave does.
        bool closes = mode != ResumeMode.Return;
        bool done;
        JsPromise wrapper;
        try
        {
            // A generator reads the value it is given and ends with one, which a built-in step knows nothing of.
            if (
                mode != ResumeMode.Next
                || iterator.Generator is not null
                || !iterator.TryStepBuiltIn(out done, out JsValue stepped)
            )
            {
                if (iterator.MethodFor(mode) is not { } method)
                {
                    if (mode == ResumeMode.Return)
                    {
                        ResolvePromise(promise, IteratorResult(value, done: true));
                        return;
                    }
                    closes = false;
                    iterator.IsDone = false;
                    iterator.Close();
                    throw Interpreter.NoThrowMethod();
                }
                JsObject result = IteratorRecord.ResultObject(method.Call(iterator.Iterator.AsValue(), [value]));
                done = Operations.ToBoolean(result.Get("done"));
                stepped = result.Get("value");
            }
            closes &= !done;
            wrapper = PromiseForAwait(stepped);
        }
        catch (JsException) when (closes)
        {
            iterator.IsDone = false;
            iterator.CloseQuietly();
            throw;
        }
        var unwrap = new PromiseFunction(
            this,
            done ? PromiseFunctionKind.SyncIteratorDone : PromiseFunctionKind.SyncIteratorValue,
            1
        );
        JsValue close = closes
            ? new PromiseFunction(this, PromiseFunctionKind.SyncIteratorClose, 1) { Iterator = iterator }.AsValue()
            : JsValue.Undefined;
        PerformThen(wrapper, unwrap.AsValue(), close, new PromiseCapability(promise));
    }
}
