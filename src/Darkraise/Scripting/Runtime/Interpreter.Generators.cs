using System.Runtime.CompilerServices;
using Darkraise.Scripting.Compiling;

namespace Darkraise.Scripting.Runtime;

// Generators. Their frames are pushed on the caller that steps them, in the same dispatch loop, so a chain of yield* or of
// nested loops needs no native stack; only a built-in that steps one (Array.from, a spread) nests the loop.
internal sealed partial class Interpreter
{
    // InitialYield: the call of a generator function ends with its object, which keeps the frame.
    private static JsValue MakeGenerator(Frame frame)
    {
        frame.CountWaiting();
        frame.Resumed = true;
        ScriptFunction function = frame.Function!;
        if (function.Template.IsAsync)
        {
            JsObject prototype = Realm.PrototypeFor(function, function.Realm.AsyncGeneratorPrototype);
            frame.AsyncGenerator = new JsAsyncGenerator(prototype, frame);
            return frame.AsyncGenerator.AsValue();
        }
        frame.Generator = new JsGenerator(Realm.PrototypeFor(function, function.Realm.GeneratorPrototype), frame);
        return frame.Generator.AsValue();
    }

    // A generator's frame runs only in the loops of its own realm.
    private bool IsOwn(Frame? frame) => frame is null || InterpreterOf(frame) == this;

    private static Interpreter InterpreterOf(Frame frame) => frame.Function!.Realm.Interpreter;

    // Leaves a frame for its caller, which becomes the current one.
    private Frame PopFrame(Frame frame)
    {
        _frames--;
        Frame caller = frame.Caller!;
        frame.Caller = null;
        _current = caller;
        return caller;
    }

    // The generator's frame, ready to be pushed; null when no code of it is to run, with its result.
    private Frame? Resume(JsGenerator generator, ResumeMode mode, JsValue value, Delivery delivery, out JsValue result)
    {
        result = JsValue.Undefined;
        if (generator.IsExecuting)
            throw JsException.Type("Generator is already running");
        if (generator.Frame is not { } frame || !generator.Started && mode != ResumeMode.Next)
        {
            generator.Complete();
            if (mode == ResumeMode.Throw)
                throw new JsException(value);
            if (mode == ResumeMode.Return)
                result = value;
            return null;
        }
        PushFrameCount();
        if (generator.Started)
            PushResumption(frame, mode, value);
        generator.Started = true;
        generator.IsExecuting = true;
        generator.Mode = mode;
        generator.Delivery = delivery;
        return frame;
    }

    private static void PushResumption(Frame frame, ResumeMode mode, JsValue value)
    {
        frame.Slots[frame.Sp++] = value;
        frame.Slots[frame.Sp++] = (int)mode;
    }

    // Resumes a generator for a built-in: the value it yields or ends with.
    public JsValue RunGenerator(JsGenerator generator, ResumeMode mode, JsValue value, out bool done)
    {
        if (!IsOwn(generator.Frame))
            return InterpreterOf(generator.Frame!).RunGenerator(generator, mode, value, out done);
        RequireReentry();
        Frame? frame = Resume(generator, mode, value, Delivery.Result, out JsValue result);
        if (frame is not null)
            result = Run(frame);
        done = generator.Frame is null;
        return result;
    }

    // Before a frame's state changes for a nested loop that may not start.
    private void RequireReentry()
    {
        if (_agent.Reentry >= MaxNativeReentry || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw JsException.Range("Maximum call stack size exceeded");
    }

    // next, throw and return called by a built-in.
    public JsValue StepGenerator(JsGenerator generator, ResumeMode mode, JsValue value)
    {
        JsValue result = RunGenerator(generator, mode, value, out bool done);
        return !done && generator.YieldedResult ? result : _realm.IteratorResult(result, done);
    }

    // Hands what a generator yielded or ended with to the frame that resumed it. The caller stands past the instruction
    // that did, whose exit and register are its last two operands.
    private void Deliver(Frame frame, JsValue value, bool done)
    {
        JsGenerator generator = frame.Generator!;
        bool isResult = !done && generator.YieldedResult;
        Frame caller = PopFrame(frame);
        int[] code = caller.Template.Code;
        switch (generator.Delivery)
        {
            case Delivery.Result:
                caller.Slots[caller.Sp++] = isResult ? value : _realm.IteratorResult(value, done);
                break;
            case Delivery.Step:
                if (isResult)
                    done = ReadResult(ref value, readValue: false);
                if (done)
                    caller.Pc = code[caller.Pc - 2];
                else
                {
                    IteratorAt(caller.Slots, code[caller.Pc - 1]).IsDone = false;
                    caller.Slots[caller.Sp++] = value;
                }
                break;
            case Delivery.Delegate:
                if (isResult)
                    done = ReadResult(ref value, readValue: true);
                caller.Slots[caller.Sp++] = value;
                caller.Slots[caller.Sp++] = done ? generator.Mode == ResumeMode.Return : isResult;
                if (done)
                    caller.Pc = code[caller.Pc - 2];
                break;
        }
    }

    // Reads an iterator's result object: whether it is done, and its value. For a delegate (`readValue`) the value is only
    // read once it is done, for a loop only until then.
    private static bool ReadResult(ref JsValue result, bool readValue)
    {
        JsObject obj = IteratorRecord.ResultObject(result);
        bool done = Operations.ToBoolean(obj.Get("done"));
        if (done == readValue)
            result = obj.Get("value");
        return done;
    }

    // DelegateStep: passes a resumption on to the iterator of a yield*. Returns the frame to push when that is a generator;
    // else the outcome is on the stack.
    private Frame? DelegateStep(Frame f, IteratorRecord iterator, out bool done)
    {
        JsValue[] s = f.Slots;
        var mode = (ResumeMode)(int)s[--f.Sp].Number;
        JsValue received = s[--f.Sp];
        done = false;
        JsFunction? method = iterator.MethodFor(mode);
        if (method is null)
        {
            if (mode == ResumeMode.Return)
            {
                Leave(received, true, out done);
                return null;
            }
            iterator.IsDone = false;
            iterator.Close();
            throw NoThrowMethod();
        }
        JsValue result;
        if (
            method is NativeFunction { Resumes: { } resumes }
            && resumes == mode
            && iterator.Iterator is JsGenerator generator
            && IsOwn(generator.Frame)
        )
        {
            if (Resume(generator, mode, received, Delivery.Delegate, out result) is { } frame)
                return frame;
            Leave(result, mode == ResumeMode.Return, out done);
            return null;
        }
        result = method.Call(iterator.Iterator.AsValue(), [received]);
        if (ReadResult(ref result, readValue: true))
        {
            Leave(result, mode == ResumeMode.Return, out done);
            return null;
        }
        s[f.Sp++] = result;
        s[f.Sp++] = true;
        return null;

        void Leave(JsValue value, bool returned, out bool done)
        {
            s[f.Sp++] = value;
            s[f.Sp++] = returned;
            done = true;
        }
    }

    public static JsException NoThrowMethod() => JsException.Type("The iterator does not provide a 'throw' method.");

    // Async generators.

    // A call of next, throw or return: the frame to push, whose caller then gets the promise, or null with the promise when
    // the call waits its turn or is answered at once.
    private Frame? Request(JsAsyncGenerator generator, ResumeMode mode, JsValue value, out JsValue promise)
    {
        JsPromise own = _realm.NewAsyncPromise();
        promise = own.AsValue();
        if (generator.State == AsyncGeneratorState.Suspended)
        {
            if (generator.Started || mode == ResumeMode.Next)
            {
                PushFrameCount();
                generator.Enqueue(mode, value, own);
                Frame frame = generator.Frame!;
                if (generator.Started)
                    PushResumption(frame, mode, value);
                generator.Started = true;
                generator.IsExecuting = true;
                generator.State = AsyncGeneratorState.Busy;
                generator.Reply = promise;
                return frame;
            }
            generator.End();
            generator.State = AsyncGeneratorState.Completed;
        }
        generator.Enqueue(mode, value, own);
        if (generator.State == AsyncGeneratorState.Completed)
            AnswerRequests(generator);
        return null;
    }

    // The same for a built-in.
    public JsValue RunRequest(JsAsyncGenerator generator, ResumeMode mode, JsValue value)
    {
        if (!IsOwn(generator.Frame))
            return InterpreterOf(generator.Frame!).RunRequest(generator, mode, value);
        RequireReentry();
        if (Request(generator, mode, value, out JsValue promise) is { } frame)
            Run(frame);
        return promise;
    }

    // Takes the reply of an async generator that waits; undefined for one a promise job resumed.
    private static JsValue TakeReply(JsAsyncGenerator generator)
    {
        JsValue reply = generator.Reply;
        generator.Reply = JsValue.Undefined;
        return reply;
    }

    // AsyncYield, its value awaited: answers the oldest request. False when the generator then waits for one.
    private bool YieldAsync(Frame frame, JsValue value)
    {
        JsAsyncGenerator generator = frame.AsyncGenerator!;
        _realm.ResolvePromise(generator.Dequeue().Promise, _realm.IteratorResult(value, done: false));
        if (generator.RequestCount > 0)
        {
            JsAsyncGenerator.Request next = generator.NextRequest;
            PushResumption(frame, next.Mode, next.Value);
            return true;
        }
        generator.State = AsyncGeneratorState.Suspended;
        generator.IsExecuting = false;
        return false;
    }

    // The body returned or threw: answers the request it ran for and those after it.
    private void FinishAsyncGenerator(JsAsyncGenerator generator, JsValue value, bool threw)
    {
        generator.End();
        Settle(generator, value, threw);
        AnswerRequests(generator);
    }

    private void Settle(JsAsyncGenerator generator, JsValue value, bool rejected)
    {
        JsPromise promise = generator.Dequeue().Promise;
        if (rejected)
            _realm.RejectPromise(promise, value);
        else
            _realm.ResolvePromise(promise, _realm.IteratorResult(value, done: true));
    }

    // AsyncGeneratorDrainQueue: a return() waits for its value before the requests after it are answered.
    private void AnswerRequests(JsAsyncGenerator generator)
    {
        generator.State = AsyncGeneratorState.Busy;
        while (generator.RequestCount > 0)
        {
            Step();
            JsAsyncGenerator.Request request = generator.NextRequest;
            if (request.Mode != ResumeMode.Return)
            {
                Settle(generator, request.Value, request.Mode == ResumeMode.Throw, request.Mode);
                continue;
            }
            JsException exception;
            try
            {
                _realm.AwaitReturn(generator, request.Value);
                return;
            }
            catch (JsException e)
            {
                exception = e;
            }
            Settle(generator, _realm.Materialize(exception), rejected: true);
        }
        generator.State = AsyncGeneratorState.Completed;
    }

    private void Settle(JsAsyncGenerator generator, JsValue value, bool rejected, ResumeMode mode) =>
        Settle(generator, mode == ResumeMode.Next ? JsValue.Undefined : value, rejected);

    // The value of a return() on an ended generator settled.
    public void FinishReturn(JsAsyncGenerator generator, JsValue value, bool rejected)
    {
        Settle(generator, value, rejected);
        AnswerRequests(generator);
    }

    // Calls a method of the iterator of a for await or an async yield*: the frame to push, whose caller then gets the result
    // to await, or null with that result.
    private Frame? CallAsync(IteratorRecord iterator, JsFunction method, ResumeMode mode, JsValue value, out JsValue result)
    {
        if (
            method is NativeFunction { ResumesAsync: { } resumes }
            && resumes == mode
            && iterator.Iterator is JsAsyncGenerator generator
            && IsOwn(generator.Frame)
        )
            return Request(generator, mode, value, out result);
        result = method.Call(iterator.Iterator.AsValue(), [value]);
        return null;
    }

    private Frame? AsyncIteratorNext(IteratorRecord iterator, out JsValue result)
    {
        iterator.IsDone = true;
        if (!iterator.IsFromSync)
            return CallAsync(iterator, iterator.MethodFor(ResumeMode.Next)!, ResumeMode.Next, JsValue.Undefined, out result);
        result = _realm.StepSyncIterator(iterator, ResumeMode.Next, JsValue.Undefined);
        return null;
    }

    // AsyncDelegateCall; `missing` when the iterator has no return(), whose value is then left as the result. Without a
    // throw() it is closed, and AsyncDelegateResult throws once that is awaited.
    private Frame? AsyncDelegateCall(Frame f, IteratorRecord iterator, int modeRegister, out JsValue result, out bool missing)
    {
        JsValue[] s = f.Slots;
        var mode = (ResumeMode)(int)s[--f.Sp].Number;
        JsValue received = s[--f.Sp];
        s[modeRegister] = (int)mode;
        missing = false;
        if (iterator.IsFromSync)
        {
            result = _realm.StepSyncIterator(iterator, mode, received);
            return null;
        }
        JsFunction? method = iterator.MethodFor(mode);
        if (method is not null)
            return CallAsync(iterator, method, mode, received, out result);
        result = received;
        missing = true;
        if (mode == ResumeMode.Return)
            return null;
        if (iterator.MethodFor(ResumeMode.Return) is not { } close)
            throw NoThrowMethod();
        missing = false;
        s[modeRegister] = MissingThrow;
        return CallAsync(iterator, close, ResumeMode.Return, JsValue.Undefined, out result);
    }

    private const int MissingThrow = 3;

    // AsyncDelegateResult: whether the delegate is done, with its value in place of its result.
    private static bool AsyncDelegateDone(ref JsValue result, ref JsValue mode)
    {
        JsObject obj = IteratorRecord.ResultObject(result);
        if (mode.Number == MissingThrow)
            throw NoThrowMethod();
        bool done = Operations.ToBoolean(obj.Get("done"));
        result = obj.Get("value");
        if (done && mode.Number == (int)ResumeMode.Throw)
            mode = (int)ResumeMode.Next;
        return done;
    }

    // AsyncIteratorReturn: false when there is nothing to close, or closing quietly failed.
    private bool AsyncIteratorReturn(IteratorRecord iterator, bool quietly, out Frame? frame, out JsValue result)
    {
        frame = null;
        result = default;
        try
        {
            if (iterator.IsDone)
                return false;
            iterator.IsDone = true;
            if (iterator.IsFromSync)
            {
                result = _realm.StepSyncIterator(iterator, ResumeMode.Return, JsValue.Undefined);
                return true;
            }
            if (iterator.MethodFor(ResumeMode.Return) is not { } method)
                return false;
            frame = CallAsync(iterator, method, ResumeMode.Return, JsValue.Undefined, out result);
            return true;
        }
        catch (JsException) when (quietly)
        {
            return false;
        }
    }

    // IteratorClose and IteratorCloseQuietly: the frame to push when the iterator is a generator.
    private Frame? CloseIterator(IteratorRecord iterator, bool quietly)
    {
        if (iterator.IsDone)
            return null;
        try
        {
            iterator.IsDone = true;
            if (iterator.MethodFor(ResumeMode.Return) is not { } method)
                return null;
            if (
                method is NativeFunction { Resumes: ResumeMode.Return }
                && iterator.Iterator is JsGenerator generator
                && IsOwn(generator.Frame)
            )
            {
                Delivery delivery = quietly ? Delivery.DiscardQuietly : Delivery.Discard;
                return Resume(generator, ResumeMode.Return, JsValue.Undefined, delivery, out _);
            }
            JsValue result = method.Call(iterator.Iterator.AsValue(), []);
            if (!quietly)
                IteratorRecord.ResultObject(result);
        }
        catch (JsException) when (quietly) { }
        return null;
    }

    // A generator whose frame an ended task left on the stack is over: its frame would be held uncounted.
    private void AbandonGenerators(Frame? outer)
    {
        for (Frame? f = _current; f is not null && f != outer; f = f.Caller)
        {
            if (f.Generator is { IsExecuting: true } generator)
                generator.Complete();
            if (f.AsyncGenerator is { IsExecuting: true } asyncGenerator)
            {
                asyncGenerator.End();
                asyncGenerator.State = AsyncGeneratorState.Completed;
            }
        }
    }
}
