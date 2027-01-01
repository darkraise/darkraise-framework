using System.Runtime.CompilerServices;
using Darkraise.Scripting.Compiling;
using Darkraise.Scripting.Parsing;
using Darkraise.Scripting.Runtime.Trees;

namespace Darkraise.Scripting.Runtime;

/// <summary>A function's activation: its registers and operand stack, environment, handlers and caller.</summary>
internal sealed class Frame
{
    private const int CountedFrom = 64;
    private const int FrameBytes = 176;
    private const int FewHandlers = 4;
    private const int HandlerBytes = 16;

    public Frame(FunctionTemplate template, ScriptFunction? function, Environment? environment)
    {
        Template = template;
        Function = function;
        Environment = environment;
        int size = template.RegisterCount + template.MaxStack;
        // Ordinary frames are few at a time and die young; only one a script made huge counts as its memory, and one that
        // waits (CountWaiting).
        if (size > CountedFrom)
            Heap.Allocate((long)size * Heap.ValueBytes);
        Slots = new JsValue[size];
        Sp = template.RegisterCount;
    }

    public FunctionTemplate Template { get; private set; }

    public ScriptFunction? Function { get; private set; }

    public JsValue[] Slots { get; }

    public int Sp;
    public int Pc;
    public Environment? Environment;
    public JsValue This;
    public JsObject? NewTarget;
    public JsValue[]? Arguments;
    public Frame? Caller;
    public bool IsConstruct;

    // Where its blocks go on after the call they made; anything else that moved the frame shows in Pc and Sp.
    public Edge? Next;

    // The frame of the last call this one made, kept for the next call of the same function: it holds no more than its
    // function, environment and `this`, and Trace drops it. Busy from when a call takes it until that ends.
    public Frame? Idle;
    public bool IsBusy;

    // An async function's promise, and whether its first await already gave that promise to its caller.
    public JsPromise? AsyncPromise;
    public bool Resumed;

    // The object of a generator's frame, once its call made it.
    public JsGenerator? Generator;
    public JsAsyncGenerator? AsyncGenerator;

    private Handler[]? _handlers;
    public int HandlerCount;

    public struct Handler
    {
        public int Pc;
        public int Sp;
        public Environment? Environment;
    }

    // An async function's frame outlives its call from its first await on, and a generator's from the start: a script can
    // keep any number of them.
    public void CountWaiting()
    {
        if (!Resumed && Slots.Length <= CountedFrom)
            Heap.Allocate(FrameBytes + (long)Slots.Length * Heap.ValueBytes + HandlersBytes);
    }

    private int HandlersBytes => (_handlers?.Length ?? 0) * HandlerBytes;

    // Readies a frame that ended for another call, of a function with as many slots.
    public void Reuse(ScriptFunction function)
    {
        Template = function.Template;
        Sp = Template.RegisterCount;
        Function = function;
        Environment = function.Environment;
    }

    // Whether nothing can come back to a frame that returned, which then lets go of all it held.
    public bool TryClear()
    {
        if (AsyncPromise is not null || Generator is not null || AsyncGenerator is not null)
            return false;
        Slots.AsSpan().Clear();
        if (_handlers?.Length > FewHandlers)
            _handlers = null;
        else
            _handlers.AsSpan().Clear();
        Pc = 0;
        HandlerCount = 0;
        Template = null!;
        Function = null;
        Environment = null;
        This = default;
        NewTarget = null;
        Arguments = null;
        Caller = null;
        Next = null;
        Idle = null;
        IsBusy = false;
        IsConstruct = false;
        return true;
    }

    // Readies a frame that returned for another call of its function; false when it has to be cleared or let go.
    public bool TryRest()
    {
        if (_handlers is not null || Arguments is not null || AsyncPromise is not null)
            return false;
        if (Generator is not null || AsyncGenerator is not null || Function is not { } function)
            return false;
        Slots.AsSpan().Clear();
        Pc = 0;
        Sp = Template.RegisterCount;
        if (Environment != function.Environment)
            Environment = function.Environment;
        if (IsConstruct)
        {
            IsConstruct = false;
            NewTarget = null;
        }
        IsBusy = false;
        return true;
    }

    public void PushHandler(int pc, int sp)
    {
        if (_handlers is null)
        {
            _handlers = new Handler[FewHandlers];
            if (Resumed)
                Heap.Allocate(HandlersBytes);
        }
        if (HandlerCount == _handlers.Length)
        {
            Heap.Allocate(HandlersBytes);
            Array.Resize(ref _handlers, HandlerCount * 2);
        }
        _handlers[HandlerCount++] = new Handler
        {
            Pc = pc,
            Sp = sp,
            Environment = Environment,
        };
    }

    public Handler PopHandler() => _handlers![--HandlerCount];

    public void Trace(HeapTracer tracer)
    {
        // Not counted, so let go of: a frame that waits is measured here too.
        Idle = null;
        tracer.Add(FrameBytes + HandlersBytes + (Slots.Length + (Arguments?.LongLength ?? 0)) * Heap.ValueBytes);
        tracer.Visit(Function);
        tracer.Visit(Template.Source.TemplateTexts);
        tracer.Visit(Template.Source.Imports);
        tracer.Visit(Template.Source.Kept);
        tracer.Visit(Environment);
        tracer.Visit(This);
        tracer.Visit(NewTarget);
        tracer.Visit(AsyncPromise);
        tracer.Visit(Generator);
        tracer.Visit(AsyncGenerator);
        // The whole operand stack: the running frame's depth is in a local of Execute.
        foreach (ref readonly JsValue slot in Slots.AsSpan())
            tracer.Visit(slot);
        foreach (ref readonly JsValue argument in Arguments.AsSpan())
            tracer.Visit(argument);
        for (int i = 0; i < HandlerCount; i++)
            tracer.Visit(_handlers![i].Environment);
    }
}

/// <summary>
/// The stack machine. Script-to-script calls push heap frames inside one dispatch loop, so script recursion needs no
/// native stack; a native built-in that calls back into script starts a nested loop, at most
/// <see cref="MaxNativeReentry"/> deep, and built-ins that call each other nest at most <see cref="MaxNativeCalls"/>
/// deep. After about <see cref="StepsPerCheck"/> instructions, counted where a loop, a call or a return passes, it reads
/// the clock and ends the task past its deadline.
/// </summary>
internal sealed partial class Interpreter(Realm realm)
{
    public const int StepsPerCheck = 4096;
    public const int MaxNativeReentry = 64;
    public const int MaxNativeCalls = 256;

    private const int MaxEndedFrames = 16;
    private const int MaxEndedSlots = 48;

    private readonly Realm _realm = realm;

    private int _budget = StepsPerCheck;

    // The frames kept for reuse by their number of slots, linked through Caller: under a megabyte in all.
    private struct EndedFrames
    {
        public Frame? First;
        public int Count;
    }

    private readonly EndedFrames[] _ended = new EndedFrames[MaxEndedSlots + 1];
    private int _frames;
    private readonly Agent _agent = realm.Agent;
    private Frame? _current;

    public TimeSpan Deadline => _agent.Deadline;

    // The native stack a built-in starts with at least, besides what .NET needs: a host whose built-ins parse, restyle or
    // lay out asks for more.
    public int StackReserve { get; set; }

    // What is left of the running task's time, for a built-in that can stop at a deadline of its own; MaxValue outside
    // a task.
    public TimeSpan TimeLeft => Deadline == TimeSpan.MaxValue ? TimeSpan.MaxValue : Deadline - _realm.Clock();

    // Where the running code is: the instruction the innermost frame executes.
    public SourcePosition CurrentPosition => _agent.Running._current is { } f ? f.Template.PositionAt(f.Pc) : default;

    public object? CurrentOrigin => _agent.Running._current is { } frame ? frame.Template.Source.Origin : _agent.JobOrigin;

    public bool IsRunning => _agent.Reentry > 0;

    // Whether script alone runs, all of whose values the heap walk finds.
    public bool HidesNothing => _agent.Reentry == 1 && _agent.NativeCalls == 0;

    // Measures the heap when enough was allocated since the last time, then reads the clock.
    private void Check()
    {
        _budget = StepsPerCheck;
        if (_realm.Heap.MeasureDue || _realm.Heap.ForgetDue)
            _realm.Heap.Measure();
        if (_realm.Clock() < Deadline)
            return;
        throw TimedOut();
    }

    public ScriptStoppedException TimedOut() =>
        new(ScriptErrorKind.Timeout, $"The script ran longer than {_agent.TaskTime.TotalMilliseconds:0} ms", CurrentPosition);

    // Makes the next instruction or step check.
    public void RequestCheck()
    {
        _budget = 0;
        // A built-in of another realm was called, whose own loop may run no more.
        _agent.Running._budget = 0;
    }

    // Counts steps of a native built-in's loop over its input.
    public void Step(int count = 1)
    {
        _budget -= count;
        if (_budget <= 0)
            Check();
    }

    // The frames of this loop and of the ones it is nested in.
    public void Trace(HeapTracer tracer)
    {
        Frame? inner = null;
        for (Frame? f = _current; f is not null; f = f.Caller)
        {
            Frame? next = f.Idle;
            f.Trace(tracer);
            // A call whose arguments are being evaluated.
            if (next is { IsBusy: true } && next != inner)
            {
                next.Trace(tracer);
                f.Idle = next;
            }
            inner = f;
        }
        for (int i = 0; i < _heldCount; i++)
            tracer.Visit(_held[i]);
    }

    // Continues an async function past its await, with the awaited promise's result, as a promise job.
    public void Resume(Frame frame, JsValue value, bool rejected)
    {
        frame.Slots[frame.Sp++] = value;
        frame.Slots[frame.Sp++] = rejected;
        PushFrameCount();
        if (frame.AsyncGenerator is { } generator)
            generator.IsExecuting = true;
        Run(frame);
    }

    public JsValue RunProgram(FunctionTemplate code)
    {
        var frame = new Frame(code, null, null) { This = _realm.GlobalThis.AsValue() };
        PushFrameCount();
        return Run(frame);
    }

    // Calls a module's function up to where its functions are made: the frame waits there until RunModule.
    public Frame EnterModule(ScriptFunction function, JsValue meta)
    {
        Frame frame = NewFrame(function, JsValue.Undefined, [meta], null);
        Run(frame);
        frame.CountWaiting();
        return frame;
    }

    // Runs a module's code: what its own `await` leaves goes to the frame's promise.
    public void RunModule(Frame frame)
    {
        PushFrameCount();
        Run(frame);
    }

    public JsValue Call(ScriptFunction function, JsValue thisValue, ReadOnlySpan<JsValue> arguments)
    {
        Frame frame = NewFrame(function, thisValue, arguments, null);
        if (function.Template.Tree?.Whole is { } whole)
            return CallWhole(frame, whole);
        JsValue result = Run(frame);
        EndFrame(frame, _current);
        return result;
    }

    public JsValue Construct(ScriptFunction function, ReadOnlySpan<JsValue> arguments, JsObject newTarget)
    {
        if (!function.IsConstructor)
            throw JsException.Type($"{function.Template.Name} is not a constructor");
        Frame frame = NewConstructFrame(function, arguments, newTarget);
        JsValue result = Run(frame);
        EndFrame(frame, _current);
        return result;
    }

    // A built-in may call another without passing through Run: through a conversion (Error.prototype.toString reading a
    // name whose toString is itself), or as a callback made with bind.
    public JsValue CallNative(NativeCall call, JsValue thisValue, ReadOnlySpan<JsValue> arguments)
    {
        EnterNative();
        try
        {
            return call(_realm, thisValue, arguments);
        }
        finally
        {
            _agent.NativeCalls--;
            // The heap is measured before the task ends for things that the built-in let go of.
            if (_realm.Heap.ForgetDue)
                RequestCheck();
        }
    }

    public JsValue ConstructNative(NativeConstruct construct, ReadOnlySpan<JsValue> arguments, JsObject newTarget)
    {
        EnterNative();
        try
        {
            return construct(_realm, arguments, newTarget);
        }
        finally
        {
            _agent.NativeCalls--;
            if (_realm.Heap.ForgetDue)
                RequestCheck();
        }
    }

    // For work of an instruction that holds what the heap walk does not find, as a built-in does.
    public T Hiding<T>(Func<T> work)
    {
        _agent.NativeCalls++;
        try
        {
            return work();
        }
        finally
        {
            _agent.NativeCalls--;
            if (_realm.Heap.ForgetDue)
                RequestCheck();
        }
    }

    private void EnterNative()
    {
        if (_agent.NativeCalls >= MaxNativeCalls || !NativeStack.Has(StackReserve))
            throw JsException.Range("Maximum call stack size exceeded");
        _agent.NativeCalls++;
    }

    // For what recurses over a script's data or its text.
    public static void EnsureStack()
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw JsException.Range("Maximum call stack size exceeded");
    }

    internal void PushFrameCount()
    {
        if (_frames >= _realm.Limits.MaxCallDepth)
            throw JsException.Range("Maximum call stack size exceeded");
        _frames++;
    }

    internal Frame NewFrame(ScriptFunction function, in JsValue thisValue, ReadOnlySpan<JsValue> arguments, JsObject? newTarget)
    {
        FunctionTemplate template = function.Template;
        if (template.IsClassConstructor && newTarget is null)
        {
            throw JsException.Type(
                template.Name.Length == 0
                    ? "Class constructors cannot be invoked without 'new'"
                    : $"Class constructor {template.Name} cannot be invoked without 'new'"
            );
        }
        if (_frames >= _realm.Limits.MaxCallDepth)
            throw JsException.Range("Maximum call stack size exceeded");
        Frame frame = PrepareFrame(function, thisValue);
        frame.NewTarget = newTarget;
        if (template is { IsAsync: true, IsGenerator: false })
            frame.AsyncPromise = _realm.NewAsyncPromise();
        int count = Math.Min(arguments.Length, template.ParameterCount);
        arguments[..count].CopyTo(frame.Slots);
        if (template.NeedsArguments)
        {
            Heap.Allocate((long)arguments.Length * Heap.ValueBytes);
            frame.Arguments = arguments.ToArray();
        }
        // Counted once nothing here can end the task any more: Run takes the count back.
        _frames++;
        return frame;
    }

    // A frame with its `this` but without its arguments, not counted yet.
    internal Frame PrepareFrame(ScriptFunction function, in JsValue thisValue)
    {
        FunctionTemplate template = function.Template;
        Frame? frame = _current?.Idle;
        if (frame is not null && frame.Function == function && !frame.IsBusy)
        {
            frame.IsBusy = true;
            if (!template.IsArrow)
                SetThis(frame, thisValue);
            return frame;
        }
        int size = template.RegisterCount + template.MaxStack;
        if (size <= MaxEndedSlots && (frame = _ended[size].First) is not null)
        {
            _ended[size].First = frame.Caller;
            _ended[size].Count--;
            frame.Caller = null;
            frame.Reuse(function);
        }
        else
            frame = new Frame(template, function, function.Environment);
        frame.IsBusy = true;
        if (!template.IsArrow)
            SetThis(frame, thisValue);
        return frame;
    }

    // Writes it only when it changes: a method is mostly called again on the same object.
    private void SetThis(Frame frame, in JsValue value)
    {
        if (value.Tag == JsTag.Object)
        {
            if (frame.This.Ref != value.Ref)
                frame.This = value;
        }
        else if (frame.Template.Strict)
            frame.This = value;
        else if (!value.IsNullish)
            frame.This = Operations.ToObject(_realm, value).AsValue();
        else if (frame.This.Ref != _realm.GlobalThis)
            frame.This = _realm.GlobalThis.AsValue();
    }

    // Leaves a frame that returned with its caller, for the next call of the same function, and the one it replaces to
    // the frames any call may take.
    private void EndFrame(Frame frame, Frame? caller)
    {
        if (caller is null || frame.Slots.Length > MaxEndedSlots || !frame.TryRest())
        {
            // In one place only: the frames any call may take are cleared for whoever takes them.
            if (caller?.Idle == frame)
                caller.Idle = null;
            Recycle(frame);
            return;
        }
        if (caller.Idle == frame)
            return;
        if (caller.Idle is { } replaced)
        {
            // A getter's call that ended while the caller prepares another.
            if (replaced.IsBusy)
            {
                Recycle(frame);
                return;
            }
            Recycle(replaced);
        }
        caller.Idle = frame;
    }

    // Puts a frame that is being prepared with its caller, in the place of the one that rests there.
    internal void SetIdle(Frame caller, Frame frame)
    {
        if (caller.Idle is { IsBusy: false } replaced)
            Recycle(replaced);
        caller.Idle = frame;
    }

    // Keeps a few small frames of each size for the next calls: a call is otherwise mostly the making of its frame.
    private void Recycle(Frame? frame)
    {
        // With the one that rests with it, whose caller is gone.
        while (frame is not null)
        {
            Frame? resting = frame.Idle is { IsBusy: false } idle ? idle : null;
            if (!frame.TryClear())
                return;
            int size = frame.Slots.Length;
            if (size <= MaxEndedSlots && _ended[size].Count < MaxEndedFrames)
            {
                ref EndedFrames ended = ref _ended[size];
                frame.Caller = ended.First;
                ended.First = frame;
                ended.Count++;
            }
            frame = resting;
        }
    }

    // The frame to enter when `new` meets a script's function, else the object a built-in made.
    internal Frame? Construct(in JsValue value, ReadOnlySpan<JsValue> arguments, FunctionTemplate t, int text, out JsValue result)
    {
        JsFunction constructor = ConstructorAt(value, t, text);
        // The result may take the constructor's place.
        result = default;
        if (constructor is BoundFunction bound)
            constructor = bound.Forward(ref arguments);
        if (constructor is ScriptFunction function && function.Realm == _realm)
            return NewConstructFrame(function, arguments, function);
        result = constructor.Construct(arguments, constructor);
        Step();
        return null;
    }

    private Frame NewConstructFrame(ScriptFunction function, ReadOnlySpan<JsValue> arguments, JsObject newTarget)
    {
        // A derived constructor's `this` is what super() returns.
        JsValue self = function.Template.IsDerivedConstructor
            ? JsValue.Empty
            : JsObject.Create(Realm.PrototypeFor(newTarget, function.Realm.ObjectPrototype)).AsValue();
        Frame frame = NewFrame(function, self, arguments, newTarget);
        frame.IsConstruct = true;
        return frame;
    }

    private JsValue Run(Frame entry)
    {
        if (_agent.Reentry >= MaxNativeReentry || !NativeStack.Has(0))
        {
            _frames--;
            throw JsException.Range("Maximum call stack size exceeded");
        }
        _agent.Reentry++;
        Frame? saved = _current;
        Frame? savedEntry = _entry;
        int savedFrames = _frames - 1;
        int savedHeld = _heldCount;
        Interpreter outer = _agent.Running;
        if (outer != this)
            _agent.Enter(_realm);
        // Never returned to; the heap walk follows it to the frames outside this loop.
        entry.Caller = saved;
        _current = entry;
        try
        {
            // A frame that threw or was suspended left its count without a check.
            if (_budget <= 0)
                Check();
            while (true)
            {
                JsException thrown;
                try
                {
                    return IsHot(_current!.Template) && RunBlocks(entry, out JsValue returned) ? returned : Execute(entry);
                }
                catch (JsException exception)
                {
                    // Not a filter: a nested loop's finally block must restore the current frame first.
                    thrown = exception;
                }
                // After the catch block, not in it: a throw inside one keeps the native stack of the loop it came
                // from, and sixty-four nested loops unwinding would overflow a small stack.
                ReleaseTo(savedHeld);
                switch (Unwind(thrown, entry, out JsValue result))
                {
                    case Unwound.Caught:
                        // It may be one that threw, or whose arguments did.
                        _current!.Idle = null;
                        continue;
                    case Unwound.Returned:
                        return result;
                    default:
                        throw thrown;
                }
            }
        }
        finally
        {
            AbandonGenerators(saved);
            entry.Caller = null;
            _entry = savedEntry;
            _other = default;
            _result = default;
            _current = saved;
            _frames = savedFrames;
            ReleaseTo(savedHeld);
            if (outer != this)
                _agent.Exit(outer);
            _agent.Reentry--;
        }
    }

    private enum Unwound
    {
        Caught,

        // An async function at the loop's entry rejected its promise.
        Returned,
        Uncaught,
    }

    // Makes the error a built-in threw, where the frame is.
    private void Place(JsException exception, Frame f)
    {
        _realm.Materialize(exception);
        // What the frame ran, as a return counts it.
        _budget -= f.Pc;
        if (!exception.Position.IsKnown)
            exception.Position = f.Template.PositionAt(f.Pc);
    }

    // Finds the nearest handler for a script exception, from the current frame out to the loop's entry frame. An async
    // function the exception leaves rejects its promise, which its caller receives.
    private Unwound Unwind(JsException exception, Frame entry, out JsValue result)
    {
        result = JsValue.Undefined;
        Frame f = _current!;
        Place(exception, f);
        while (true)
        {
            if (f.HandlerCount > 0)
            {
                Frame.Handler handler = f.PopHandler();
                f.Environment = handler.Environment;
                f.Slots[handler.Sp] = exception.Value;
                f.Sp = handler.Sp + 1;
                f.Pc = handler.Pc;
                _current = f;
                return Unwound.Caught;
            }
            if (f.AsyncPromise is { } promise)
            {
                _realm.RejectPromise(promise, exception.Value, f.Template.Source.Origin);
                result = f.Resumed ? JsValue.Undefined : promise.AsValue();
                if (f == entry)
                    return Unwound.Returned;
                _frames--;
                f = f.Caller!;
                _current = f;
                f.Slots[f.Sp++] = result;
                return Unwound.Caught;
            }
            if (f.AsyncGenerator is { } asyncGenerator)
            {
                FinishAsyncGenerator(asyncGenerator, exception.Value, threw: true);
                if (f == entry)
                    return Unwound.Returned;
                f = PopFrame(f);
                f.Slots[f.Sp++] = TakeReply(asyncGenerator);
                return Unwound.Caught;
            }
            if (f.Generator is { } generator)
            {
                generator.Complete();
                if (f != entry && generator.Delivery == Delivery.DiscardQuietly)
                {
                    PopFrame(f);
                    return Unwound.Caught;
                }
            }
            if (f == entry)
                return Unwound.Uncaught;
            _frames--;
            f = f.Caller!;
            _current = f;
        }
    }

    private JsValue Execute(Frame entry)
    {
        Realm realm = _realm;
        Frame f = _current!;
        FunctionTemplate t = f.Template;
        int[] code = t.Code;
        JsValue[] s = f.Slots;
        int pc = f.Pc;
        int sp = f.Sp;

        while (true)
        {
            Frame callee;
            f.Pc = pc;
            switch ((OpCode)code[pc++])
            {
                case OpCode.Nop:
                    break;

                // Constants.
                case OpCode.PushUndefined:
                    s[sp++] = JsValue.Undefined;
                    break;
                case OpCode.PushNull:
                    s[sp++] = JsValue.Null;
                    break;
                case OpCode.PushTrue:
                    JsValue.Write(out s[sp++], true);
                    break;
                case OpCode.PushFalse:
                    JsValue.Write(out s[sp++], false);
                    break;
                case OpCode.PushEmpty:
                    s[sp++] = JsValue.Empty;
                    break;
                case OpCode.PushInt:
                    JsValue.Write(out s[sp++], (double)code[pc++]);
                    break;
                case OpCode.PushConst:
                    JsValue.Copy(t.Constants[code[pc++]], out s[sp++]);
                    break;

                // Stack.
                case OpCode.Pop:
                    sp--;
                    break;
                case OpCode.Drop:
                    sp -= code[pc++];
                    break;
                case OpCode.Dup:
                    JsValue.Copy(s[sp - 1], out s[sp]);
                    sp++;
                    break;
                case OpCode.Dup2:
                    JsValue.Copy(s[sp - 2], out s[sp]);
                    JsValue.Copy(s[sp - 1], out s[sp + 1]);
                    sp += 2;
                    break;
                case OpCode.Swap:
                    (s[sp - 1], s[sp - 2]) = (s[sp - 2], s[sp - 1]);
                    break;
                case OpCode.Rot3:
                {
                    JsValue top = s[sp - 1];
                    s[sp - 1] = s[sp - 2];
                    s[sp - 2] = s[sp - 3];
                    s[sp - 3] = top;
                    break;
                }

                // Bindings.
                case OpCode.LoadLocal:
                    JsValue.Copy(s[code[pc++]], out s[sp++]);
                    break;
                case OpCode.StoreLocal:
                    JsValue.Copy(s[--sp], out s[code[pc++]]);
                    break;
                case OpCode.LoadLocalChecked:
                {
                    ref JsValue value = ref s[code[pc]];
                    if (value.IsEmpty)
                        throw Realm.DeadZone(t.Keys[code[pc + 1]].Name);
                    JsValue.Copy(value, out s[sp++]);
                    pc += 2;
                    break;
                }
                case OpCode.StoreLocalChecked:
                {
                    ref JsValue value = ref s[code[pc]];
                    if (value.IsEmpty)
                        throw Realm.DeadZone(t.Keys[code[pc + 1]].Name);
                    JsValue.Copy(s[--sp], out value);
                    pc += 2;
                    break;
                }
                case OpCode.StepLocal:
                {
                    ref JsValue value = ref s[code[pc]];
                    if (value.Tag == JsTag.Number)
                        JsValue.Write(out value, value.Number + code[pc + 2]);
                    else
                        StepSlow(t, ref value, code[pc + 1], code[pc + 2]);
                    pc += 3;
                    break;
                }
                case OpCode.LoadEnv:
                    JsValue.Copy(EnvironmentAt(f, code[pc]).Slots[code[pc + 1]], out s[sp++]);
                    pc += 2;
                    break;
                case OpCode.StoreEnv:
                    JsValue.Copy(s[--sp], out EnvironmentAt(f, code[pc]).Slots[code[pc + 1]]);
                    pc += 2;
                    break;
                case OpCode.LoadEnvChecked:
                {
                    ref JsValue value = ref EnvironmentAt(f, code[pc]).Slots[code[pc + 1]];
                    if (value.IsEmpty)
                        throw Realm.DeadZone(t.Keys[code[pc + 2]].Name);
                    JsValue.Copy(value, out s[sp++]);
                    pc += 3;
                    break;
                }
                case OpCode.LoadImport:
                    t.Source.Imports!.Load(code[pc], t, code[pc + 1], out s[sp++]);
                    pc += 2;
                    break;
                case OpCode.StoreEnvChecked:
                {
                    ref JsValue value = ref EnvironmentAt(f, code[pc]).Slots[code[pc + 1]];
                    if (value.IsEmpty)
                        throw Realm.DeadZone(t.Keys[code[pc + 2]].Name);
                    JsValue.Copy(s[--sp], out value);
                    pc += 3;
                    break;
                }
                case OpCode.LoadGlobal:
                    LoadGlobal(t, code[pc++], out s[sp++]);
                    break;
                case OpCode.StoreGlobal:
                    realm.SetGlobal(t.Keys[code[pc++]].Name, s[--sp], t.Strict, t.Source.Scope);
                    break;
                case OpCode.PopEnv:
                    f.Environment = f.Environment!.Parent;
                    break;

                // The frame.
                case OpCode.LoadThis:
                    s[sp++] = f.This;
                    break;
                case OpCode.GetNamed:
                {
                    GetNamed(t, code[pc++], ref s[sp - 1]);
                    break;
                }
                case OpCode.GetElement:
                {
                    ref JsValue target = ref s[sp - 2];
                    ref JsValue key = ref s[--sp];
                    if (key.Tag == JsTag.Number && target.Ref is JsArray array)
                    {
                        ref JsValue element = ref array.FindDense(key.Number);
                        if (!Unsafe.IsNullRef(ref element))
                        {
                            JsValue.Copy(element, out target);
                            break;
                        }
                    }
                    ReadElement(out target, target, key);
                    break;
                }
                case OpCode.SetNamed:
                    SetNamed(t, code[pc++], s[sp - 2], s[sp - 1]);
                    JsValue.Copy(s[sp - 1], out s[sp - 2]);
                    sp--;
                    break;
                case OpCode.SetElement:
                    SetElement(s[sp - 3], s[sp - 2], s[sp - 1], t.Strict);
                    JsValue.Copy(s[sp - 1], out s[sp - 3]);
                    sp -= 2;
                    break;
                case OpCode.GetMethod:
                {
                    s[sp] = s[sp - 1];
                    GetNamed(t, code[pc++], ref s[sp - 1]);
                    sp++;
                    break;
                }
                case OpCode.GetMethodElement:
                {
                    JsValue target = s[sp - 2];
                    ReadElement(out s[sp - 2], target, s[sp - 1]);
                    s[sp - 1] = target;
                    break;
                }

                // Operators.
                case OpCode.Add:
                {
                    ref JsValue a = ref s[sp - 2];
                    ref JsValue b = ref s[--sp];
                    if (a.Tag == JsTag.Number && b.Tag == JsTag.Number)
                        JsValue.Write(out a, a.Number + b.Number);
                    else
                        AddSlow(out a, a, b);
                    break;
                }
                case OpCode.Subtract:
                {
                    ref JsValue a = ref s[sp - 2];
                    ref JsValue b = ref s[--sp];
                    if (a.Tag == JsTag.Number && b.Tag == JsTag.Number)
                        JsValue.Write(out a, a.Number - b.Number);
                    else
                        Arithmetic(OpCode.Subtract, a, b, out a);
                    break;
                }
                case OpCode.Multiply:
                {
                    ref JsValue a = ref s[sp - 2];
                    ref JsValue b = ref s[--sp];
                    if (a.Tag == JsTag.Number && b.Tag == JsTag.Number)
                        JsValue.Write(out a, a.Number * b.Number);
                    else
                        Arithmetic(OpCode.Multiply, a, b, out a);
                    break;
                }
                case OpCode.Divide:
                {
                    ref JsValue a = ref s[sp - 2];
                    ref JsValue b = ref s[--sp];
                    if (a.Tag == JsTag.Number && b.Tag == JsTag.Number)
                        JsValue.Write(out a, a.Number / b.Number);
                    else
                        Arithmetic(OpCode.Divide, a, b, out a);
                    break;
                }
                case OpCode.Remainder:
                {
                    ref JsValue a = ref s[sp - 2];
                    ref JsValue b = ref s[--sp];
                    if (a.Tag == JsTag.Number && b.Tag == JsTag.Number)
                        JsValue.Write(out a, Operations.Remainder(a.Number, b.Number));
                    else
                        Arithmetic(OpCode.Remainder, a, b, out a);
                    break;
                }
                case OpCode.ShiftLeft:
                {
                    ref JsValue a = ref s[sp - 2];
                    ref JsValue b = ref s[--sp];
                    if (a.Tag == JsTag.Number && b.Tag == JsTag.Number)
                        JsValue.Write(out a, (double)(Operations.ToInt32(a.Number) << (Operations.ToInt32(b.Number) & 31)));
                    else
                        Arithmetic(OpCode.ShiftLeft, a, b, out a);
                    break;
                }
                case OpCode.ShiftRight:
                {
                    ref JsValue a = ref s[sp - 2];
                    ref JsValue b = ref s[--sp];
                    if (a.Tag == JsTag.Number && b.Tag == JsTag.Number)
                        JsValue.Write(out a, (double)(Operations.ToInt32(a.Number) >> (Operations.ToInt32(b.Number) & 31)));
                    else
                        Arithmetic(OpCode.ShiftRight, a, b, out a);
                    break;
                }
                case OpCode.UnsignedShiftRight:
                {
                    ref JsValue a = ref s[sp - 2];
                    ref JsValue b = ref s[--sp];
                    if (a.Tag == JsTag.Number && b.Tag == JsTag.Number)
                        JsValue.Write(out a, (double)((uint)Operations.ToInt32(a.Number) >> (Operations.ToInt32(b.Number) & 31)));
                    else
                        Arithmetic(OpCode.UnsignedShiftRight, a, b, out a);
                    break;
                }
                case OpCode.BitwiseAnd:
                {
                    ref JsValue a = ref s[sp - 2];
                    ref JsValue b = ref s[--sp];
                    if (a.Tag == JsTag.Number && b.Tag == JsTag.Number)
                        JsValue.Write(out a, (double)(Operations.ToInt32(a.Number) & Operations.ToInt32(b.Number)));
                    else
                        Arithmetic(OpCode.BitwiseAnd, a, b, out a);
                    break;
                }
                case OpCode.BitwiseOr:
                {
                    ref JsValue a = ref s[sp - 2];
                    ref JsValue b = ref s[--sp];
                    if (a.Tag == JsTag.Number && b.Tag == JsTag.Number)
                        JsValue.Write(out a, (double)(Operations.ToInt32(a.Number) | Operations.ToInt32(b.Number)));
                    else
                        Arithmetic(OpCode.BitwiseOr, a, b, out a);
                    break;
                }
                case OpCode.BitwiseXor:
                {
                    ref JsValue a = ref s[sp - 2];
                    ref JsValue b = ref s[--sp];
                    if (a.Tag == JsTag.Number && b.Tag == JsTag.Number)
                        JsValue.Write(out a, (double)(Operations.ToInt32(a.Number) ^ Operations.ToInt32(b.Number)));
                    else
                        Arithmetic(OpCode.BitwiseXor, a, b, out a);
                    break;
                }
                case OpCode.StrictEqual:
                {
                    ref JsValue a = ref s[sp - 2];
                    ref JsValue b = ref s[--sp];
                    bool holds = Operations.StrictEquals(a, b);
                    if ((OpCode)code[pc] == OpCode.JumpIfFalse)
                    {
                        sp--;
                        if (holds)
                            pc += 2;
                        else
                        {
                            pc++;
                            goto Branch;
                        }
                    }
                    else
                        JsValue.Write(out a, holds);
                    break;
                }
                case OpCode.StrictNotEqual:
                {
                    ref JsValue a = ref s[sp - 2];
                    ref JsValue b = ref s[--sp];
                    bool holds = !Operations.StrictEquals(a, b);
                    if ((OpCode)code[pc] == OpCode.JumpIfFalse)
                    {
                        sp--;
                        if (holds)
                            pc += 2;
                        else
                        {
                            pc++;
                            goto Branch;
                        }
                    }
                    else
                        JsValue.Write(out a, holds);
                    break;
                }
                case OpCode.Less:
                {
                    ref JsValue a = ref s[sp - 2];
                    ref JsValue b = ref s[--sp];
                    bool holds =
                        a.Tag == JsTag.Number && b.Tag == JsTag.Number ? a.Number < b.Number : Compare(a, b, OpCode.Less);
                    if ((OpCode)code[pc] == OpCode.JumpIfFalse)
                    {
                        sp--;
                        if (holds)
                            pc += 2;
                        else
                        {
                            pc++;
                            goto Branch;
                        }
                    }
                    else
                        JsValue.Write(out a, holds);
                    break;
                }
                case OpCode.Greater:
                {
                    ref JsValue a = ref s[sp - 2];
                    ref JsValue b = ref s[--sp];
                    bool holds =
                        a.Tag == JsTag.Number && b.Tag == JsTag.Number ? a.Number > b.Number : Compare(a, b, OpCode.Greater);
                    if ((OpCode)code[pc] == OpCode.JumpIfFalse)
                    {
                        sp--;
                        if (holds)
                            pc += 2;
                        else
                        {
                            pc++;
                            goto Branch;
                        }
                    }
                    else
                        JsValue.Write(out a, holds);
                    break;
                }
                case OpCode.LessEqual:
                {
                    ref JsValue a = ref s[sp - 2];
                    ref JsValue b = ref s[--sp];
                    bool holds =
                        a.Tag == JsTag.Number && b.Tag == JsTag.Number ? a.Number <= b.Number : Compare(a, b, OpCode.LessEqual);
                    if ((OpCode)code[pc] == OpCode.JumpIfFalse)
                    {
                        sp--;
                        if (holds)
                            pc += 2;
                        else
                        {
                            pc++;
                            goto Branch;
                        }
                    }
                    else
                        JsValue.Write(out a, holds);
                    break;
                }
                case OpCode.GreaterEqual:
                {
                    ref JsValue a = ref s[sp - 2];
                    ref JsValue b = ref s[--sp];
                    bool holds =
                        a.Tag == JsTag.Number && b.Tag == JsTag.Number
                            ? a.Number >= b.Number
                            : Compare(a, b, OpCode.GreaterEqual);
                    if ((OpCode)code[pc] == OpCode.JumpIfFalse)
                    {
                        sp--;
                        if (holds)
                            pc += 2;
                        else
                        {
                            pc++;
                            goto Branch;
                        }
                    }
                    else
                        JsValue.Write(out a, holds);
                    break;
                }
                case OpCode.ToNumber:
                    if (s[sp - 1].Tag != JsTag.Number)
                        s[sp - 1] = Operations.ToNumber(realm, s[sp - 1]);
                    break;
                case OpCode.ToNumeric:
                    if (s[sp - 1].Tag != JsTag.Number)
                        s[sp - 1] = Operations.ToNumeric(realm, s[sp - 1]);
                    break;
                case OpCode.ToText:
                    if (s[sp - 1].Tag != JsTag.String)
                        s[sp - 1] = Operations.ToStringValue(realm, s[sp - 1]);
                    break;
                case OpCode.TemplateConcat:
                {
                    int count = code[pc++];
                    sp -= count;
                    ConcatenateTo(ref s[sp], s.AsSpan(sp, count));
                    sp++;
                    break;
                }
                case OpCode.Not:
                    JsValue.Write(out s[sp - 1], !Operations.ToBoolean(s[sp - 1]));
                    break;
                case OpCode.Increment:
                    if (s[sp - 1].Tag == JsTag.Number)
                        JsValue.Write(out s[sp - 1], s[sp - 1].Number + 1);
                    else
                        s[sp - 1] = JsBigInt.From(s[sp - 1].AsBigInt + 1);
                    break;
                case OpCode.Decrement:
                    if (s[sp - 1].Tag == JsTag.Number)
                        JsValue.Write(out s[sp - 1], s[sp - 1].Number - 1);
                    else
                        s[sp - 1] = JsBigInt.From(s[sp - 1].AsBigInt - 1);
                    break;

                // Control.
                case OpCode.Jump:
                    goto Branch;
                case OpCode.JumpIfFalse:
                    if (!Operations.ToBoolean(s[--sp]))
                        goto Branch;
                    pc++;
                    break;
                case OpCode.JumpIfTrue:
                    if (Operations.ToBoolean(s[--sp]))
                        goto Branch;
                    pc++;
                    break;
                case OpCode.JumpIfFalseKeep:
                    if (Operations.ToBoolean(s[sp - 1]))
                    {
                        sp--;
                        pc++;
                    }
                    else
                        pc = code[pc];
                    break;
                case OpCode.JumpIfTrueKeep:
                    if (Operations.ToBoolean(s[sp - 1]))
                        pc = code[pc];
                    else
                    {
                        sp--;
                        pc++;
                    }
                    break;
                case OpCode.JumpIfNotNullishKeep:
                    if (s[sp - 1].IsNullish)
                    {
                        sp--;
                        pc++;
                    }
                    else
                        pc = code[pc];
                    break;
                case OpCode.JumpIfNotUndefined:
                    pc = s[--sp].IsUndefined ? pc + 1 : code[pc];
                    break;
                case OpCode.Call:
                {
                    int count = code[pc];
                    int text = code[pc + 1];
                    pc += 2;
                    sp -= count + 2;
                    ReadOnlySpan<JsValue> arguments = s.AsSpan(sp + 2, count);
                    if (s[sp].Tag == JsTag.Object && s[sp].Ref is ScriptFunction function && function.Realm == _realm)
                    {
                        callee = NewFrame(function, s[sp + 1], arguments, null);
                        goto EnterCallee;
                    }
                    if (CallOther(s[sp], s[sp + 1], arguments, t, text, out s[sp]) is { } forwarded)
                    {
                        callee = forwarded;
                        goto EnterCallee;
                    }
                    sp++;
                    break;
                }
                case OpCode.Return:
                case OpCode.ReturnUndefined:
                {
                    // A back jump counts what it repeats, so all that ran once is before this place.
                    if ((_budget -= pc) <= 0)
                        Check();
                    JsValue value = (OpCode)code[pc - 1] == OpCode.Return ? s[--sp] : JsValue.Undefined;
                    if (f.IsConstruct && !value.IsObject)
                        value = f.This;
                    if (f.AsyncPromise is { } asyncPromise)
                    {
                        realm.ResolvePromise(asyncPromise, value);
                        // A resumed frame is its loop's entry, run by a promise job.
                        if (f.Resumed)
                            return JsValue.Undefined;
                        value = asyncPromise.AsValue();
                    }
                    else if (f.Generator is { } generator)
                    {
                        generator.Complete();
                        if (f == entry)
                            return value;
                        Deliver(f, value, done: true);
                        goto Reload;
                    }
                    else if (f.AsyncGenerator is { } asyncGenerator)
                    {
                        FinishAsyncGenerator(asyncGenerator, value, threw: false);
                        goto LeaveAsyncGenerator;
                    }
                    // Run's finally block counts the entry frame out.
                    if (f == entry)
                        return value;
                    _frames--;
                    Frame ended = f;
                    f = f.Caller!;
                    _current = f;
                    t = f.Template;
                    code = t.Code;
                    s = f.Slots;
                    pc = f.Pc;
                    sp = f.Sp;
                    s[sp++] = value;
                    EndFrame(ended, f);
                    if (t.Tree is null)
                        break;
                    f.Sp = sp;
                    goto Reload;
                }

                // Async functions: the frame waits in the awaited promise's reaction, and its caller goes on.
                case OpCode.Await:
                {
                    _budget -= pc;
                    f.CountWaiting();
                    JsPromise awaited = realm.PromiseForAwait(s[sp - 1]);
                    sp--;
                    f.Pc = pc;
                    f.Sp = sp;
                    realm.AwaitPromise(awaited, f);
                    if (f.AsyncGenerator is { } generator)
                    {
                        generator.IsExecuting = false;
                        goto LeaveAsyncGenerator;
                    }
                    JsValue result = f.Resumed ? JsValue.Undefined : f.AsyncPromise!.AsValue();
                    f.Resumed = true;
                    Frame? caller = f.Caller;
                    f.Caller = null;
                    if (f == entry)
                        return result;
                    _frames--;
                    f = caller!;
                    _current = f;
                    t = f.Template;
                    code = t.Code;
                    s = f.Slots;
                    pc = f.Pc;
                    sp = f.Sp;
                    s[sp++] = result;
                    break;
                }

                // Generators.
                case OpCode.InitialYield:
                {
                    f.Pc = pc;
                    f.Sp = sp;
                    // It stays with the module, which called it from outside any script (ModuleLinking).
                    if (t.IsModule)
                        return JsValue.Undefined;
                    JsValue generator = MakeGenerator(f);
                    if (f == entry)
                        return generator;
                    PopFrame(f);
                    _current!.Slots[_current.Sp++] = generator;
                    goto Reload;
                }
                case OpCode.Yield:
                case OpCode.YieldDelegate:
                {
                    bool isResult = (OpCode)code[pc - 1] == OpCode.YieldDelegate && s[--sp].Number != 0;
                    JsValue value = s[--sp];
                    _budget -= pc;
                    f.Pc = pc;
                    f.Sp = sp;
                    f.Generator!.IsExecuting = false;
                    f.Generator.YieldedResult = isResult;
                    if (f == entry)
                        return value;
                    Deliver(f, value, done: false);
                    goto Reload;
                }
                case OpCode.AsyncYield:
                {
                    _budget -= pc;
                    f.Pc = pc;
                    f.Sp = --sp;
                    if (!YieldAsync(f, s[sp]))
                        goto LeaveAsyncGenerator;
                    sp = f.Sp;
                    break;
                }

                default:
                {
                    int depth = sp;
                    pc = ExecuteCold(f, pc - 1, ref depth, out Frame? entered);
                    sp = depth;
                    if (entered is null)
                        break;
                    callee = entered;
                    goto EnterCallee;
                }
            }
            continue;

            // To the target the operand at pc names. What a loop repeats is counted here, by its length.
            Branch:
            {
                int target = code[pc];
                if (target <= pc)
                {
                    if ((_budget -= pc - target + 1) <= 0)
                        Check();
                    if (IsHot(t))
                    {
                        f.Pc = target;
                        f.Sp = sp;
                        goto Reload;
                    }
                }
                pc = target;
            }
            continue;

            // An async generator that waits or ended: whoever called it goes on with the promise, a promise job is over.
            LeaveAsyncGenerator:
            if (f == entry)
                return JsValue.Undefined;
            {
                JsValue reply = TakeReply(f.AsyncGenerator!);
                PopFrame(f);
                _current!.Slots[_current.Sp++] = reply;
            }

            // Goes on in the current frame, where it left off.
            Reload:
            f = _current!;
            t = f.Template;
            if (t.Tree is not null)
            {
                if (RunBlocks(entry, out JsValue returned))
                    return returned;
                goto Reload;
            }
            code = t.Code;
            s = f.Slots;
            pc = f.Pc;
            sp = f.Sp;
            continue;

            // Its result lands on the caller's stack, whose operands were popped.
            EnterCallee:
            _budget -= pc;
            f.Sp = sp;
            f.Pc = pc;
            callee.Caller = f;
            f = callee;
            _current = f;
            t = f.Template;
            if (IsHot(t))
                goto Reload;
            code = t.Code;
            s = f.Slots;
            // Past zero for a generator's frame, which waited.
            pc = f.Pc;
            sp = f.Sp;
            if (_budget <= 0)
                Check();
        }
    }

    // The instructions that the loop above leaves to others, so that it keeps its state in registers. Returns where the code goes
    // on, and the frame to run first, if any. What holds a JsValue of its own is a method apart: this one's start would clear
    // the room of every one of them for each instruction.
    internal int ExecuteCold(Frame f, int pc, ref int sp, out Frame? callee)
    {
        callee = null;
        FunctionTemplate t = f.Template;
        int[] code = t.Code;
        JsValue[] s = f.Slots;
        switch ((OpCode)code[pc++])
        {
            case OpCode.ArrayAppend:
                ((JsArray)s[sp - 2].AsObject).Append(s[sp - 1]);
                sp--;
                break;
            case OpCode.Closure:
                JsValue.Write(out s[sp++], NewClosure(f, t.Functions[code[pc++]]));
                break;
            case OpCode.MethodClosure:
                JsValue.Write(
                    out s[sp],
                    new ScriptFunction(_realm, t.Functions[code[pc]], f.Environment)
                    {
                        HomeObject = s[sp - 1 - code[pc + 1]].AsObject,
                    }
                );
                pc += 2;
                sp++;
                break;
            case OpCode.NewObject:
                JsValue.Write(out s[sp++], JsObject.Create(_realm.ObjectPrototype, code[pc++]));
                break;
            case OpCode.NewArray:
            {
                int count = code[pc++];
                sp -= count;
                JsValue.Write(out s[sp], new JsArray(_realm.ArrayPrototype, s.AsSpan(sp, count).ToArray()));
                sp++;
                break;
            }
            case OpCode.DefineField:
                DefineField(s[sp - 2].AsObject, t.Keys[code[pc++]], s[sp - 1]);
                sp--;
                break;
            case OpCode.Equal:
                JsValue.Write(out s[sp - 2], Operations.LooseEquals(_realm, s[sp - 2], s[sp - 1]));
                sp--;
                break;
            case OpCode.NotEqual:
                JsValue.Write(out s[sp - 2], !Operations.LooseEquals(_realm, s[sp - 2], s[sp - 1]));
                sp--;
                break;
            case OpCode.Instanceof:
                JsValue.Write(out s[sp - 2], Operations.InstanceOf(_realm, s[sp - 2], s[sp - 1]));
                sp--;
                break;
            case OpCode.In:
                JsValue.Write(out s[sp - 2], HasProperty(s[sp - 1], s[sp - 2]));
                sp--;
                break;
            case OpCode.OptionalJump:
                if (s[sp - 1 - code[pc + 1]].IsNullish)
                {
                    sp -= code[pc + 2];
                    pc = code[pc];
                }
                else
                    pc += 3;
                break;
            case OpCode.Typeof:
                JsValue.Write(out s[sp - 1], Operations.TypeOf(s[sp - 1]));
                break;
            case OpCode.Void:
                s[sp - 1] = default;
                break;
            case OpCode.CheckThis:
                if (s[sp - 1].IsEmpty)
                    throw UnboundThis();
                break;
            case OpCode.CheckObject:
                if (s[sp - 1].IsNullish)
                    throw CannotDestructure(s[sp - 1], code[pc], code[pc + 1], t);
                pc += 2;
                break;
            case OpCode.EnterTry:
                f.PushHandler(code[pc++], sp);
                break;
            case OpCode.LeaveTry:
                f.PopHandler();
                break;
            case OpCode.Gosub:
                JsValue.Write(out s[sp++], (double)(pc + 1));
                pc = code[pc];
                break;
            case OpCode.Ret:
                pc = (int)s[--sp].Number;
                break;
            case OpCode.ForInNext:
                if (((ForInIterator)s[code[pc + 1]].Ref!).MoveNext(out string key))
                {
                    JsValue.Write(out s[sp++], key);
                    pc += 2;
                }
                else
                    pc = code[pc];
                break;
            case OpCode.GetIterator:
            {
                var iterator = IteratorRecord.From(_realm, s[sp - 1], new(t, code[pc]), (IterableUse)code[pc + 1]);
                JsValue.Write(out s[sp - 1], JsTag.Internal, iterator);
                pc += 2;
                break;
            }
            case OpCode.IteratorStep:
                IteratorAt(s, code[pc++]).MoveNext(out s[sp++]);
                break;
            case OpCode.IteratorNext:
            {
                IteratorRecord iterator = IteratorAt(s, code[pc + 1]);
                if (iterator.Generator is not null && !iterator.IsDone)
                {
                    callee = NextOfGenerator(iterator);
                    if (callee is null)
                    {
                        pc = code[pc];
                        break;
                    }
                    return pc + 2;
                }
                if (iterator.MoveNext(out s[sp]))
                {
                    sp++;
                    pc += 2;
                }
                else
                    pc = code[pc];
                break;
            }
            case OpCode.New:
            {
                int count = code[pc];
                int text = code[pc + 1];
                pc += 2;
                sp -= count + 1;
                callee = Construct(s[sp], s.AsSpan(sp + 1, count), t, text, out s[sp]);
                if (callee is not null)
                    return pc;
                sp++;
                break;
            }
            case OpCode.PushEnv:
                f.Environment = new Environment((JsValue[])t.Environments[code[pc++]].Clone(), f.Environment);
                break;
            case OpCode.CopyEnv:
                f.Environment = new Environment((JsValue[])f.Environment!.Slots.Clone(), f.Environment.Parent);
                break;
            case OpCode.CreateArguments:
                JsValue.Write(out s[sp++], CreateArguments(f));
                break;
            case OpCode.CreateRest:
            {
                int first = code[pc++];
                JsValue[] all = f.Arguments!;
                JsValue.Write(out s[sp++], new JsArray(_realm.ArrayPrototype, first < all.Length ? all[first..] : []));
                break;
            }
            default:
                pc = ExecuteRare(f, pc - 1, ref sp, out callee);
                if (callee is not null)
                    return pc;
                break;
        }
        // What an instruction that allocates did may ask for a check, and no jump back need follow.
        Step();
        return pc;
    }

    private ScriptFunction NewClosure(Frame f, FunctionTemplate template)
    {
        var function = new ScriptFunction(_realm, template, f.Environment);
        if (template.IsArrow)
            function.HomeObject = f.Function?.HomeObject;
        return function;
    }

    private bool HasProperty(in JsValue value, in JsValue key) =>
        value.ObjectOrNull is { } target
            ? target.HasProperty(Operations.ToPropertyKey(_realm, key))
            : throw JsException.Type(
                $"Cannot use 'in' operator to search for '{Operations.Describe(key)}' in {Operations.Describe(value)}"
            );

    // The frame that makes the next value, which marks the iterator done until it has one; null for a generator that ended.
    private Frame? NextOfGenerator(IteratorRecord iterator)
    {
        iterator.IsDone = true;
        return Resume(iterator.Generator!, ResumeMode.Next, JsValue.Undefined, Delivery.Step, out _);
    }

    private int ExecuteRare(Frame f, int pc, ref int sp, out Frame? callee)
    {
        callee = null;
        Realm realm = _realm;
        FunctionTemplate t = f.Template;
        int[] code = t.Code;
        JsValue[] s = f.Slots;
        switch ((OpCode)code[pc++])
        {
            case OpCode.Rot4:
            {
                JsValue top = s[sp - 1];
                s[sp - 1] = s[sp - 2];
                s[sp - 2] = s[sp - 3];
                s[sp - 3] = s[sp - 4];
                s[sp - 4] = top;
                break;
            }
            case OpCode.TypeofGlobal:
                s[sp++] = realm.TypeofGlobal(t.Keys[code[pc++]].Name, t.Source.Scope);
                break;
            case OpCode.StoreGlobalVar:
                realm.SetGlobalVar(t.Keys[code[pc++]].Name, s[--sp]);
                break;
            case OpCode.InitGlobalLexical:
                realm.InitializeGlobalLexical(t.Keys[code[pc++]].Name, s[--sp]);
                break;
            case OpCode.DeleteGlobal:
                s[sp++] = realm.DeleteGlobal(t.Keys[code[pc++]].Name);
                break;
            case OpCode.LoadScopeThis:
                s[sp++] = Realm.ScopeOf(t.Source.Scope, t.Keys[code[pc++]].Name)?.AsValue() ?? JsValue.Undefined;
                break;
            case OpCode.LoadName:
            {
                JsObject? names = NamesWith(t, code, pc, s[--sp]);
                pc = names is null ? code[pc] : pc + 3;
                if (names is not null)
                    s[sp++] = names.Get(t.Keys[code[pc - 2]]);
                break;
            }
            case OpCode.LoadNameMethod:
            {
                JsObject? names = NamesWith(t, code, pc, s[--sp]);
                pc = names is null ? code[pc] : pc + 3;
                if (names is null)
                    break;
                s[sp++] = names.Get(t.Keys[code[pc - 2]]);
                s[sp++] = code[pc - 1] != 0 ? names.AsValue() : JsValue.Undefined;
                break;
            }
            case OpCode.StoreName:
            {
                JsObject? names = NamesWith(t, code, pc, s[--sp]);
                pc = names is null ? code[pc] : pc + 3;
                if (names is null)
                    break;
                PropertyKey key = t.Keys[code[pc - 2]];
                if (!names.Set(key, s[--sp], names.AsValue()) && t.Strict)
                    throw Operations.RefusedAssignment(names, key);
                break;
            }
            case OpCode.DeleteName:
            {
                JsObject? names = NamesWith(t, code, pc, s[--sp]);
                pc = names is null ? code[pc] : pc + 3;
                if (names is not null)
                    s[sp++] = names.Delete(t.Keys[code[pc - 2]]);
                break;
            }
            case OpCode.ToNames:
                s[sp - 1] = Operations.ToObject(realm, s[sp - 1]).AsValue();
                break;
            case OpCode.DeclareVariable:
                Realm.DeclareVariable(ref EnvironmentAt(f, code[pc]).Slots[code[pc + 1]], t.Keys[code[pc + 2]], s[--sp]);
                pc += 3;
                break;
            case OpCode.DeclareGlobalFunction:
                realm.DeclareGlobalFunction(t.Keys[code[pc++]].Name, s[--sp], isDeletable: true);
                break;
            case OpCode.CallEval:
            {
                int count = code[pc];
                int text = code[pc + 1];
                EvalSite site = t.EvalSites[code[pc + 2]];
                pc += 3;
                sp -= count < 0 ? 3 : count + 2;
                ReadOnlySpan<JsValue> arguments =
                    count < 0 ? ((JsArray)s[sp + 2].AsObject).DenseElements : s.AsSpan(sp + 2, count);
                if (s[sp].Ref is NativeFunction called && called == realm.Eval)
                {
                    if (arguments.Length == 0 || !Realm.IsCode(arguments[0]))
                        s[sp] = arguments.Length == 0 ? JsValue.Undefined : arguments[0];
                    else
                    {
                        ScriptFunction made = realm.CompileEval(arguments[0], site, f.Environment);
                        made.HomeObject = f.Function?.HomeObject;
                        callee = NewFrame(made, JsValue.Undefined, [], null);
                        return pc;
                    }
                }
                else if (s[sp].Ref is ScriptFunction function && function.Realm == _realm)
                {
                    callee = NewFrame(function, s[sp + 1], arguments, null);
                    return pc;
                }
                else if ((callee = CallOther(s[sp], s[sp + 1], arguments, t, text, out s[sp])) is not null)
                    return pc;
                sp++;
                break;
            }
            case OpCode.ThrowConstAssign:
                throw JsException.Type("Assignment to constant variable.");
            case OpCode.LoadNewTarget:
                s[sp++] = f.NewTarget is { } newTarget ? newTarget.AsValue() : JsValue.Undefined;
                break;
            case OpCode.LoadCallee:
                s[sp++] = f.Function!.AsValue();
                break;
            case OpCode.LoadGlobalObject:
                s[sp++] = realm.GlobalThis.AsValue();
                break;
            case OpCode.BindThis:
                if (!f.This.IsEmpty)
                    throw BoundThis();
                f.This = s[sp - 1];
                break;
            case OpCode.BindThisEnv:
            {
                ref JsValue bound = ref EnvironmentAt(f, code[pc]).Slots[code[pc + 1]];
                if (!bound.IsEmpty)
                    throw BoundThis();
                bound = s[sp - 1];
                pc += 2;
                break;
            }
            case OpCode.DerivedResult:
                s[sp - 2] = DerivedResult(s[sp - 2], s[sp - 1]);
                sp--;
                break;
            case OpCode.MapArgument:
            {
                (int index, int hops, int slot) = (code[pc++], code[pc++], code[pc++]);
                Environment around = f.Environment!;
                for (; hops > 0; hops--)
                    around = around.Parent!;
                ((JsArguments)s[--sp].AsObject).Map(index, around, slot);
                break;
            }
            case OpCode.ArraySpread:
                Spread((JsArray)s[sp - 2].AsObject, s[sp - 1], new(t, code[pc]), (IterableUse)code[pc + 1]);
                pc += 2;
                sp--;
                break;
            case OpCode.DefineComputed:
            {
                PropertyKey key = Operations.ToPropertyKey(realm, s[sp - 2]);
                if (code[pc++] != 0)
                    NameFunction(s[sp - 1].AsObject, key, "");
                s[sp - 3].AsObject.CreateDataProperty(key, s[sp - 1]);
                sp -= 2;
                break;
            }
            case OpCode.DefineMember:
            {
                var flags = (MemberFlags)code[pc];
                JsValue target = s[sp - ((flags & MemberFlags.Static) != 0 ? 3 : 2)];
                DefineMember(target.AsObject, t.Keys[code[pc + 1]], (ScriptFunction)s[sp - 1].AsObject, flags);
                pc += 2;
                sp--;
                break;
            }
            case OpCode.DefineMemberComputed:
            {
                var flags = (MemberFlags)code[pc++];
                JsValue target = s[sp - ((flags & MemberFlags.Static) != 0 ? 4 : 3)];
                PropertyKey key = Operations.ToPropertyKey(realm, s[sp - 2]);
                var function = (ScriptFunction)s[sp - 1].AsObject;
                NameFunction(function, key, Prefix(flags));
                DefineMember(target.AsObject, key, function, flags);
                sp -= 2;
                break;
            }
            case OpCode.DefineClass:
            {
                JsValue? superclass = code[pc + 1] != 0 ? s[--sp] : default(JsValue?);
                ScriptFunction constructor = DefineClass(t.Functions[code[pc]], f.Environment, superclass);
                s[sp++] = constructor.AsValue();
                s[sp++] = constructor.HomeObject!.AsValue();
                pc += 2;
                break;
            }
            case OpCode.NameClass:
                NameFunction(s[sp - 2].AsObject, Operations.ToPropertyKey(realm, s[sp - 3]), "");
                break;
            case OpCode.TemplateObject:
                s[sp++] = t.TemplateSites[code[pc++]].GetTexts(realm, t.Source).AsValue();
                break;
            case OpCode.ImportCall:
                sp--;
                s[sp - 1] = realm.ImportCall(s[sp - 1], s[sp], t.Source).AsValue();
                break;
            case OpCode.NewPrivateName:
                Heap.Allocate(Heap.ObjectBytes);
                s[sp++] = JsValue.From(
                    new PrivateName(TextAt(t, code[pc])!, TextAt(t, code[pc + 1])!, (PrivateKind)code[pc + 2])
                );
                pc += 3;
                break;
            case OpCode.DefinePrivateMember:
            {
                var flags = (MemberFlags)code[pc++];
                JsValue target = s[sp - ((flags & MemberFlags.Static) != 0 ? 4 : 3)];
                DefinePrivateMember(target.AsObject, PrivateNameAt(s[sp - 2]), s[sp - 1].AsObject, flags);
                sp -= 2;
                break;
            }
            case OpCode.DefinePrivate:
                DefinePrivate(s[sp - 3].AsObject, PrivateNameAt(s[sp - 2]), s[sp - 1]);
                sp -= 2;
                break;
            case OpCode.DefineClassField:
            {
                PropertyKey key = Operations.ToPropertyKey(realm, s[sp - 2]);
                if (code[pc++] != 0)
                    NameFunction(s[sp - 1].AsObject, key, "");
                DefineClassField(s[sp - 3].AsObject, key, s[sp - 1]);
                sp -= 2;
                break;
            }
            case OpCode.GetPrivate:
                s[sp - 2] = GetPrivate(s[sp - 2], PrivateNameAt(s[sp - 1]));
                sp--;
                break;
            case OpCode.SetPrivate:
                SetPrivate(s[sp - 3], PrivateNameAt(s[sp - 2]), s[sp - 1]);
                s[sp - 3] = s[sp - 1];
                sp -= 2;
                break;
            case OpCode.GetPrivateMethod:
            {
                JsValue target = s[sp - 2];
                s[sp - 2] = GetPrivate(target, PrivateNameAt(s[sp - 1]));
                s[sp - 1] = target;
                break;
            }
            case OpCode.HasPrivate:
            {
                PrivateName name = PrivateNameAt(s[sp - 2]);
                if (s[sp - 1].ObjectOrNull is not { } target)
                {
                    throw JsException.Type(
                        $"Cannot use 'in' operator to search for '{name.Text}' in {Operations.Describe(s[sp - 1])}"
                    );
                }
                s[sp - 2] = target.HasPrivate(name);
                sp--;
                break;
            }
            case OpCode.CopyProperties:
                Operations.CopyProperties(realm, s[sp - 2].AsObject, s[sp - 1]);
                sp--;
                break;
            case OpCode.ObjectRest:
            {
                int count = code[pc++];
                sp -= count;
                s[sp - 1] = ObjectRest(s[sp - 1], s.AsSpan(sp, count));
                break;
            }
            case OpCode.SetPrototypeField:
            {
                JsValue value = s[--sp];
                if (value.IsObject || value.IsNull)
                    s[sp - 1].AsObject.SetPrototype(value.ObjectOrNull);
                break;
            }
            case OpCode.GetSuper:
                s[sp - 2] = GetSuper(f, s[sp - 2], s[sp - 1]);
                sp--;
                break;
            case OpCode.SetSuper:
                SetSuper(f, s[sp - 3], s[sp - 2], s[sp - 1]);
                s[sp - 3] = s[sp - 1];
                sp -= 2;
                break;
            case OpCode.DeleteNamed:
                s[sp - 1] = Delete(s[sp - 1], t.Keys[code[pc++]], t.Strict);
                break;
            case OpCode.DeleteElement:
                s[sp - 2] = Delete(s[sp - 2], Operations.ToPropertyKey(realm, s[sp - 1]), t.Strict);
                sp--;
                break;
            case OpCode.ToPropertyKey:
                s[sp - 1] = Operations.ToPropertyKey(realm, s[sp - 1]).ToValue();
                break;
            case OpCode.Exponent:
                Arithmetic(OpCode.Exponent, s[sp - 2], s[sp - 1], out s[sp - 2]);
                sp--;
                break;
            case OpCode.BitwiseNot:
                s[sp - 1] = Operations.Sign(Operations.ToNumeric(realm, s[sp - 1]), negates: false);
                break;
            case OpCode.SuperConstructor:
                s[sp - 1] = s[sp - 1].AsObject.Prototype is { } parent ? parent.AsValue() : JsValue.Null;
                break;

            case OpCode.NewRegExp:
                s[sp++] = realm
                    .CreateRegExp(t.Constants[code[pc]].AsStringUnchecked, t.Constants[code[pc + 1]].AsStringUnchecked)
                    .AsValue();
                pc += 2;
                break;
            case OpCode.AwaitResume:
                sp -= 2;
                if (s[sp + 1].Number != 0)
                    throw new JsException(s[sp]);
                sp++;
                break;
            case OpCode.ResumeYield:
                switch ((ResumeMode)(int)s[--sp].Number)
                {
                    case ResumeMode.Next:
                        pc = code[pc];
                        break;
                    case ResumeMode.Throw:
                        throw new JsException(s[--sp]);
                    default:
                        pc++;
                        break;
                }
                break;
            case OpCode.JumpIfNotReturn:
                pc = s[sp - 1].Number == (int)ResumeMode.Return ? pc + 1 : code[pc];
                break;
            case OpCode.AwaitedReturn:
                s[sp - 1] = (int)(s[sp - 1].Number != 0 ? ResumeMode.Throw : ResumeMode.Return);
                break;
            case OpCode.AsyncDelegateResult:
                pc = AsyncDelegateDone(ref s[sp - 1], ref s[code[pc + 1]]) ? code[pc] : pc + 2;
                break;

            // Exceptions.
            case OpCode.Throw:
                throw new JsException(s[--sp]);
            case OpCode.ThrowReference:
                throw JsException.Reference(t.Constants[code[pc]].AsStringUnchecked);

            // for-in.
            case OpCode.ForInStart:
                s[sp - 1] = JsValue.Internal(new ForInIterator(realm, s[sp - 1]));
                break;

            // Iteration.
            case OpCode.IteratorRest:
                s[sp++] = Rest(IteratorAt(s, code[pc++])).AsValue();
                break;

            // Async iteration.
            case OpCode.GetAsyncIterator:
                s[sp - 1] = JsValue.Internal(IteratorRecord.FromAsync(realm, s[sp - 1], new(t, code[pc++])));
                break;
            case OpCode.AsyncIteratorValue:
                if (ReadResult(ref s[sp - 1], readValue: false))
                {
                    sp--;
                    pc = code[pc];
                    break;
                }
                IteratorAt(s, code[pc + 1]).IsDone = false;
                pc += 2;
                break;
            case OpCode.CheckIteratorResult:
                IteratorRecord.ResultObject(s[sp - 1]);
                break;
            case OpCode.CallSpread:
            {
                int text = code[pc++];
                sp -= 3;
                ReadOnlySpan<JsValue> arguments = ((JsArray)s[sp + 2].AsObject).DenseElements;
                if (s[sp].Tag == JsTag.Object && s[sp].Ref is ScriptFunction function && function.Realm == _realm)
                {
                    callee = NewFrame(function, s[sp + 1], arguments, null);
                    return pc;
                }
                if (CallOther(s[sp], s[sp + 1], arguments, t, text, out s[sp]) is { } forwarded)
                {
                    callee = forwarded;
                    return pc;
                }
                sp++;
                break;
            }
            case OpCode.NewSpread:
            {
                int text = code[pc++];
                sp -= 2;
                JsFunction constructor = ConstructorAt(s[sp], t, text);
                ReadOnlySpan<JsValue> arguments = ((JsArray)s[sp + 1].AsObject).DenseElements;
                if (constructor is BoundFunction bound)
                    constructor = bound.Forward(ref arguments);
                if (constructor is ScriptFunction function && function.Realm == _realm)
                {
                    callee = NewConstructFrame(function, arguments, function);
                    return pc;
                }
                s[sp++] = constructor.Construct(arguments, constructor);
                break;
            }
            case OpCode.SuperCall:
            {
                int count = code[pc];
                int name = code[pc + 1];
                pc += 2;
                sp -= count + 2;
                JsFunction constructor = SuperConstructorAt(s[sp], t, name);
                ReadOnlySpan<JsValue> arguments = s.AsSpan(sp + 2, count);
                if (constructor is ScriptFunction function && function.Realm == _realm)
                {
                    callee = NewConstructFrame(function, arguments, s[sp + 1].AsObject);
                    return pc;
                }
                s[sp] = constructor.Construct(arguments, s[sp + 1].AsObject);
                sp++;
                break;
            }
            case OpCode.SuperCallSpread:
            {
                int name = code[pc++];
                sp -= 3;
                JsFunction constructor = SuperConstructorAt(s[sp], t, name);
                ReadOnlySpan<JsValue> arguments = ((JsArray)s[sp + 2].AsObject).DenseElements;
                if (constructor is ScriptFunction function && function.Realm == _realm)
                {
                    callee = NewConstructFrame(function, arguments, s[sp + 1].AsObject);
                    return pc;
                }
                s[sp] = constructor.Construct(arguments, s[sp + 1].AsObject);
                sp++;
                break;
            }
            case OpCode.DelegateStep:
            {
                int done = code[pc];
                IteratorRecord iterator = IteratorAt(s, code[pc + 1]);
                pc += 2;
                f.Sp = sp;
                bool finished;
                if (DelegateStep(f, iterator, out finished) is { } generatorFrame)
                {
                    sp = f.Sp;
                    callee = generatorFrame;
                    return pc;
                }
                sp = f.Sp;
                if (finished)
                    pc = done;
                break;
            }
            case OpCode.AsyncDelegateCall:
            {
                int missing = code[pc];
                IteratorRecord iterator = IteratorAt(s, code[pc + 1]);
                int mode = code[pc + 2];
                pc += 3;
                f.Sp = sp;
                Frame? generatorFrame = AsyncDelegateCall(f, iterator, mode, out JsValue result, out bool isMissing);
                sp = f.Sp;
                if (generatorFrame is not null)
                {
                    callee = generatorFrame;
                    return pc;
                }
                s[sp++] = result;
                if (isMissing)
                    pc = missing;
                break;
            }
            case OpCode.IteratorClose:
            case OpCode.IteratorCloseQuietly:
            {
                bool quietly = (OpCode)code[pc - 1] == OpCode.IteratorCloseQuietly;
                if (CloseIterator(IteratorAt(s, code[pc++]), quietly) is not { } generatorFrame)
                    break;
                callee = generatorFrame;
                return pc;
            }
            case OpCode.AsyncIteratorNext:
            {
                if (AsyncIteratorNext(IteratorAt(s, code[pc++]), out JsValue result) is { } generatorFrame)
                {
                    callee = generatorFrame;
                    return pc;
                }
                s[sp++] = result;
                break;
            }
            case OpCode.AsyncIteratorReturn:
            {
                int skip = code[pc];
                IteratorRecord iterator = IteratorAt(s, code[pc + 1]);
                bool quietly = code[pc + 2] != 0;
                pc += 3;
                if (!AsyncIteratorReturn(iterator, quietly, out Frame? generatorFrame, out JsValue result))
                    pc = skip;
                else if (generatorFrame is null)
                    s[sp++] = result;
                else
                {
                    callee = generatorFrame;
                    return pc;
                }
                break;
            }

            // Objects.
            case OpCode.Negate:
                s[sp - 1] = Operations.Sign(Operations.ToNumeric(realm, s[sp - 1]), negates: true);
                break;
            default:
                throw new InvalidOperationException($"Unknown instruction {code[pc - 1]} at {pc - 1}.");
        }
        return pc;
    }

    internal static Environment EnvironmentAt(Frame f, int hops)
    {
        Environment environment = f.Environment!;
        for (; hops > 0; hops--)
            environment = environment.Parent!;
        return environment;
    }

    internal void StepSlow(FunctionTemplate t, ref JsValue value, int key, int step)
    {
        if (value.IsEmpty)
            throw Realm.DeadZone(t.Keys[key].Name);
        JsValue number = Operations.ToNumeric(_realm, value);
        value = number.Tag == JsTag.BigInt ? JsBigInt.From(number.AsBigInt + step) : number.Number + step;
    }

    internal static void DefineField(JsObject obj, in PropertyKey key, in JsValue value)
    {
        if (!obj.TryCreate(key, value))
            obj.CreateDataProperty(key, value);
    }

    internal void AddSlow(out JsValue result, in JsValue a, in JsValue b)
    {
        result = Operations.Add(_realm, a, b);
        Step();
    }

    internal void ConcatenateTo(ref JsValue result, ReadOnlySpan<JsValue> parts)
    {
        result = Concatenate(parts);
        Step();
    }

    internal void ReadElement(out JsValue result, in JsValue target, in JsValue key)
    {
        result = GetElement(target, key);
        Step();
    }

    internal void Arithmetic(OpCode op, in JsValue a, in JsValue b, out JsValue result)
    {
        JsValue x = Operations.ToNumeric(_realm, a);
        JsValue y = Operations.ToNumeric(_realm, b);
        if (x.Tag == JsTag.Number && y.Tag == JsTag.Number)
            JsValue.Write(out result, Arithmetic(op, x.Number, y.Number));
        else
            result = Operations.BigIntOperator(op, x, y);
    }

    private static double Arithmetic(OpCode op, double x, double y) =>
        op switch
        {
            OpCode.Subtract => x - y,
            OpCode.Multiply => x * y,
            OpCode.Divide => x / y,
            OpCode.Remainder => Operations.Remainder(x, y),
            OpCode.Exponent => Operations.Exponent(x, y),
            OpCode.ShiftLeft => Operations.ToInt32(x) << (Operations.ToInt32(y) & 31),
            OpCode.ShiftRight => Operations.ToInt32(x) >> (Operations.ToInt32(y) & 31),
            OpCode.UnsignedShiftRight => Operations.ToUint32(x) >> (Operations.ToInt32(y) & 31),
            OpCode.BitwiseAnd => Operations.ToInt32(x) & Operations.ToInt32(y),
            OpCode.BitwiseOr => Operations.ToInt32(x) | Operations.ToInt32(y),
            _ => Operations.ToInt32(x) ^ Operations.ToInt32(y),
        };

    // The object of a `with` statement or of direct evals' variables, when it has the name; the operands are the jump, the key and
    // which of the two it is. V8 asks a proxy no more than this before it reads or writes.
    private JsObject? NamesWith(FunctionTemplate t, int[] code, int pc, in JsValue value)
    {
        if (value.ObjectOrNull is not { } names)
            return null;
        PropertyKey key = t.Keys[code[pc + 1]];
        if (!names.HasProperty(key))
            return null;
        return
            code[pc + 2] != 0
            && names.Get(_realm.SymbolUnscopables).ObjectOrNull is { } hidden
            && Operations.ToBoolean(hidden.Get(key))
            ? null
            : names;
    }

    internal void LoadGlobal(FunctionTemplate t, int index, out JsValue result)
    {
        ref KeySite site = ref t.KeySites[index];
        if (site.Lexical is { } lexical && !lexical.Value.IsEmpty)
        {
            JsValue.Copy(lexical.Value, out result);
            return;
        }
        if (t.Source.Scope is null && site.Lexical is null && site.LexicalCount == _realm.LexicalCount)
        {
            ref JsValue known = ref _realm.GlobalObject.FindAt(site.Slot, t.Keys[index]);
            if (!Unsafe.IsNullRef(ref known))
            {
                JsValue.Copy(known, out result);
                return;
            }
        }
        string name = t.Keys[index].Name;
        if (t.Source.Scope is null)
        {
            if (site.LexicalCount != _realm.LexicalCount)
            {
                site.Lexical = _realm.FindLexical(name);
                site.LexicalCount = _realm.LexicalCount;
            }
            if (site.Lexical is null)
            {
                ref JsValue found = ref _realm.GlobalObject.FindData(ref t.Keys[index], ref site);
                if (!Unsafe.IsNullRef(ref found))
                {
                    JsValue.Copy(found, out result);
                    return;
                }
            }
        }
        result = _realm.GetGlobal(name, t.Source.Scope);
        Step();
    }

    // Puts the property in the place of its object.
    private void GetNamed(FunctionTemplate t, int index, ref JsValue target)
    {
        ref PropertyKey key = ref t.Keys[index];
        if (target.Tag == JsTag.Object)
        {
            JsObject obj = target.AsObject;
            if (obj is JsArray array && key.Reference is "length")
            {
                JsValue.Write(out target, (double)array.Length);
                return;
            }
            ref JsValue found = ref obj.FindData(ref key, ref t.KeySites[index]);
            if (!Unsafe.IsNullRef(ref found))
            {
                JsValue.Copy(found, out target);
                return;
            }
            if (obj is JsArguments { Whole: { } arguments } && key.Reference is "length")
            {
                JsValue.Write(out target, (double)arguments.Length);
                return;
            }
            target = obj.Get(key, target);
        }
        else
            target = Operations.GetValue(_realm, target, key);
        Step();
    }

    internal void SetNamed(FunctionTemplate t, int index, in JsValue target, in JsValue value)
    {
        ref PropertyKey key = ref t.Keys[index];
        if (target.Tag == JsTag.Object && target.AsObject.TrySetOwn(ref key, ref t.KeySites[index], value))
            return;
        Operations.SetValue(_realm, target, key, value, t.Strict);
        Step();
    }

    internal bool Compare(in JsValue a, in JsValue b, OpCode op)
    {
        if (a.Tag == JsTag.Number && b.Tag == JsTag.Number)
        {
            return op switch
            {
                OpCode.Less => a.Number < b.Number,
                OpCode.Greater => a.Number > b.Number,
                OpCode.LessEqual => a.Number <= b.Number,
                _ => a.Number >= b.Number,
            };
        }
        return op switch
        {
            OpCode.Less => Operations.LessThan(_realm, a, b, leftFirst: true) == true,
            OpCode.Greater => Operations.LessThan(_realm, b, a, leftFirst: false) == true,
            OpCode.LessEqual => Operations.LessThan(_realm, b, a, leftFirst: false) == false,
            _ => Operations.LessThan(_realm, a, b, leftFirst: true) == false,
        };
    }

    private JsValue GetElement(in JsValue target, in JsValue key)
    {
        if (key.Tag == JsTag.Number)
        {
            double number = key.Number;
            uint index = (uint)number;
            if (index == number && index != uint.MaxValue)
            {
                JsValue value;
                if (target.Ref is JsArray array && target.Tag == JsTag.Object && array.TryGetDense(index, out value))
                    return value;
                if (target.Ref is JsTypedArray typed)
                    return typed.At(index);
                if (target.Ref is JsArguments arguments && arguments.TryGetWhole(index, out value))
                    return value;
                if (target.Tag == JsTag.String)
                {
                    string text = target.AsStringUnchecked;
                    return index < text.Length ? text[(int)index].ToString() : JsValue.Undefined;
                }
            }
        }
        if (target.IsNullish)
        {
            throw JsException.Type(
                $"Cannot read properties of {(target.IsNull ? "null" : "undefined")} (reading '{Operations.Describe(key)}')"
            );
        }
        PropertyKey propertyKey = Operations.ToPropertyKey(_realm, key);
        return target.Tag == JsTag.Object
            ? target.AsObject.Get(propertyKey, target)
            : Operations.GetValue(_realm, target, propertyKey);
    }

    internal void SetElement(in JsValue target, in JsValue key, in JsValue value, bool strict)
    {
        if (key.Tag == JsTag.Number && target.Ref is JsArray array && target.Tag == JsTag.Object)
        {
            double number = key.Number;
            uint index = (uint)number;
            if (index == number && index != uint.MaxValue && array.TrySetElement(index, value))
                return;
        }
        if (key.Tag == JsTag.Number && target.Ref is JsTypedArray typed && key.Number is >= 0 and < int.MaxValue and var at)
        {
            if (at == (int)at)
            {
                typed.SetAt((int)at, value);
                Step();
                return;
            }
        }
        if (target.IsNullish)
        {
            throw JsException.Type(
                $"Cannot set properties of {(target.IsNull ? "null" : "undefined")} (setting '{Operations.Describe(key)}')"
            );
        }
        Operations.SetValue(_realm, target, Operations.ToPropertyKey(_realm, key), value, strict);
        Step();
    }

    private JsValue Delete(JsValue target, in PropertyKey key, bool strict)
    {
        JsObject obj = Operations.ToObject(_realm, target);
        if (obj.Delete(key))
            return JsValue.True;
        if (strict)
            throw Operations.RefusedDeletion(obj, key);
        return JsValue.False;
    }

    private JsArguments CreateArguments(Frame f) => new(_realm, f.Arguments!, f.Template.HasCallee ? f.Function : null);
}

/// <summary>
/// The keys a for-in loop visits: the enumerable string keys of the object and its prototypes, each once, read when the
/// loop starts; a key deleted before its turn is skipped.
/// </summary>
internal sealed class ForInIterator : HeapItem
{
    private const int Bytes = 40 + Heap.HeaderBytes;
    private const int SeenKeyBytes = 48;

    private readonly JsObject? _target;
    private readonly List<string> _keys = [];
    private int _next;

    public ForInIterator(Realm realm, JsValue value)
        : base(Bytes)
    {
        if (value.IsNullish)
            return;
        _target = Operations.ToObject(realm, value);
        var own = new List<PropertyKey>();
        bool isAlone = IsAlone(_target);
        HashSet<string>? seen = isAlone ? null : new HashSet<string>(StringComparer.Ordinal);
        int hops = 0;
        for (JsObject? o = _target; o is not null; o = isAlone ? null : o.Next(ref hops))
        {
            own.Clear();
            o.CollectOwnKeys(own);
            foreach (PropertyKey key in own)
            {
                realm.Interpreter.Step();
                // The key's entries in the set and in the list.
                Heap.Allocate(SeenKeyBytes);
                if (key.IsSymbol)
                    continue;
                Heap.StepText(key.Name.Length);
                if (seen?.Add(key.Name) == false)
                    continue;
                // A proxy is asked about each name when its turn comes, as in V8.
                if (o.IsProxy || o.TryGetOwnProperty(key, out PropertyDescriptor descriptor) && descriptor.Enumerable)
                    _keys.Add(key.Name);
            }
        }
    }

    // Mostly nothing on the prototypes is enumerable, and no name of the object has to be looked for among others.
    private static bool IsAlone(JsObject target)
    {
        if (target.IsProxy)
            return false;
        int hops = 0;
        for (JsObject? o = target.Next(ref hops); o is not null; o = o.Next(ref hops))
            if (o.IsProxy || o.MayEnumerate())
                return false;
        return true;
    }

    public bool MoveNext(out string key)
    {
        while (_next < _keys.Count)
        {
            key = _keys[_next++];
            if (_target!.IsProxy ? IsEnumerable(_target, key) : _target.HasProperty(key))
                return true;
        }
        key = "";
        return false;
    }

    private static bool IsEnumerable(JsObject target, string key)
    {
        int hops = 0;
        for (JsObject? o = target; o is not null; o = o.Next(ref hops))
        {
            if (o.TryGetOwnProperty(key, out PropertyDescriptor descriptor))
                return descriptor.Enumerable;
        }
        return false;
    }

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Bytes + (long)_keys.Capacity * IntPtr.Size);
        tracer.Visit(_target);
        foreach (string key in _keys)
            tracer.VisitReference(key);
    }
}
