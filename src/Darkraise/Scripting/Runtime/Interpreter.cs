using System.Text;
using Darkraise.Scripting.Compiling;

namespace Darkraise.Scripting.Runtime;

/// <summary>A function's activation: its registers and operand stack, environment, handlers and caller.</summary>
internal sealed class Frame
{
    public Frame(FunctionTemplate template, ScriptFunction? function, Environment? environment)
    {
        Template = template;
        Function = function;
        Environment = environment;
        Slots = new JsValue[template.RegisterCount + template.MaxStack];
        Sp = template.RegisterCount;
    }

    public FunctionTemplate Template { get; }

    public ScriptFunction? Function { get; }

    public JsValue[] Slots { get; }

    public int Sp;
    public int Pc;
    public Environment? Environment;
    public JsValue This;
    public JsObject? NewTarget;
    public JsValue[]? Arguments;
    public Frame? Caller;
    public bool IsConstruct;

    private Handler[]? _handlers;
    public int HandlerCount;

    public struct Handler
    {
        public int Pc;
        public int Sp;
        public Environment? Environment;
    }

    public void PushHandler(int pc, int sp)
    {
        _handlers ??= new Handler[4];
        if (HandlerCount == _handlers.Length)
            Array.Resize(ref _handlers, HandlerCount * 2);
        _handlers[HandlerCount++] = new Handler
        {
            Pc = pc,
            Sp = sp,
            Environment = Environment,
        };
    }

    public Handler PopHandler() => _handlers![--HandlerCount];
}

/// <summary>
/// The stack machine. Script-to-script calls push heap frames inside one dispatch loop, so script recursion needs no
/// native stack; a native built-in that calls back into script starts a nested loop, at most
/// <see cref="MaxNativeReentry"/> deep. Every <see cref="StepsPerCheck"/> instructions it reads the clock and ends the
/// task past its deadline.
/// </summary>
internal sealed class Interpreter(Realm realm)
{
    public const int StepsPerCheck = 4096;
    public const int MaxCallDepth = 400;
    public const int MaxNativeReentry = 64;

    private readonly Realm _realm = realm;
    private int _budget = StepsPerCheck;
    private int _frames;
    private int _reentry;
    private Frame? _current;

    public TimeSpan Deadline { get; set; } = TimeSpan.MaxValue;

    // Where the running code is: the instruction the innermost frame executes.
    public SourcePosition CurrentPosition => _current is { } f ? f.Template.PositionAt(f.Pc) : default;

    public bool IsRunning => _reentry > 0;

    public void CheckDeadline()
    {
        _budget = StepsPerCheck;
        if (_realm.Clock() >= Deadline)
            throw new ScriptDeadlineException(CurrentPosition);
    }

    // Counts a step of a native built-in's loop over its input.
    public void Step()
    {
        if (--_budget <= 0)
            CheckDeadline();
    }

    public JsValue RunProgram(FunctionTemplate code)
    {
        var frame = new Frame(code, null, null) { This = _realm.GlobalObject.AsValue() };
        PushFrameCount();
        return Run(frame);
    }

    public JsValue Call(ScriptFunction function, JsValue thisValue, ReadOnlySpan<JsValue> arguments)
    {
        Frame frame = NewFrame(function, thisValue, arguments, null);
        return Run(frame);
    }

    public JsValue Construct(ScriptFunction function, ReadOnlySpan<JsValue> arguments, JsObject newTarget)
    {
        if (!function.IsConstructor)
            throw JsException.Type($"{function.Template.Name} is not a constructor");
        Frame frame = NewConstructFrame(function, arguments, newTarget);
        return Run(frame);
    }

    // A built-in may call another through a conversion (Error.prototype.toString reading a name whose toString is
    // itself) without passing through Run, so the native stack is checked here too.
    public JsValue CallNative(NativeCall call, JsValue thisValue, ReadOnlySpan<JsValue> arguments)
    {
        EnsureStack();
        return call(_realm, thisValue, arguments);
    }

    public JsValue ConstructNative(NativeConstruct construct, ReadOnlySpan<JsValue> arguments, JsObject newTarget)
    {
        EnsureStack();
        return construct(_realm, arguments, newTarget);
    }

    private static void EnsureStack()
    {
        if (!System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw JsException.Range("Maximum call stack size exceeded");
    }

    private void PushFrameCount()
    {
        if (_frames >= MaxCallDepth)
            throw JsException.Range("Maximum call stack size exceeded");
        _frames++;
    }

    private Frame NewFrame(ScriptFunction function, JsValue thisValue, ReadOnlySpan<JsValue> arguments, JsObject? newTarget)
    {
        PushFrameCount();
        FunctionTemplate template = function.Template;
        var frame = new Frame(template, function, function.Environment) { NewTarget = newTarget };
        int count = Math.Min(arguments.Length, template.ParameterCount);
        arguments[..count].CopyTo(frame.Slots);
        if (template.NeedsArguments)
            frame.Arguments = arguments.ToArray();
        if (!template.IsArrow)
        {
            frame.This =
                template.Strict ? thisValue
                : thisValue.IsNullish ? _realm.GlobalObject.AsValue()
                : thisValue.IsObject ? thisValue
                : Operations.ToObject(_realm, thisValue).AsValue();
        }
        return frame;
    }

    private Frame NewConstructFrame(ScriptFunction function, ReadOnlySpan<JsValue> arguments, JsObject newTarget)
    {
        JsObject prototype = newTarget.Get("prototype").ObjectOrNull ?? function.Realm.ObjectPrototype;
        Frame frame = NewFrame(function, new JsObject(prototype).AsValue(), arguments, newTarget);
        frame.IsConstruct = true;
        return frame;
    }

    private JsValue Run(Frame entry)
    {
        if (_reentry >= MaxNativeReentry)
        {
            _frames--;
            throw JsException.Range("Maximum call stack size exceeded");
        }
        _reentry++;
        Frame? saved = _current;
        int savedFrames = _frames - 1;
        entry.Caller = null;
        _current = entry;
        try
        {
            while (true)
            {
                try
                {
                    return Execute(entry);
                }
                catch (JsException exception)
                {
                    // Not a filter: a nested loop's finally block must restore the current frame first.
                    if (!Unwind(exception, entry))
                        throw;
                }
            }
        }
        finally
        {
            _current = saved;
            _frames = savedFrames;
            _reentry--;
        }
    }

    // Finds the nearest handler for a script exception, from the current frame out to the loop's entry frame.
    private bool Unwind(JsException exception, Frame entry)
    {
        _realm.Materialize(exception);
        Frame f = _current!;
        if (!exception.Position.IsKnown)
            exception.Position = f.Template.PositionAt(f.Pc);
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
                return true;
            }
            if (f == entry)
                return false;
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
            if (--_budget <= 0)
                CheckDeadline();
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
                    s[sp++] = JsValue.True;
                    break;
                case OpCode.PushFalse:
                    s[sp++] = JsValue.False;
                    break;
                case OpCode.PushEmpty:
                    s[sp++] = JsValue.Empty;
                    break;
                case OpCode.PushInt:
                    s[sp++] = code[pc++];
                    break;
                case OpCode.PushConst:
                    s[sp++] = t.Constants[code[pc++]];
                    break;

                // Stack.
                case OpCode.Pop:
                    sp--;
                    break;
                case OpCode.Dup:
                    s[sp] = s[sp - 1];
                    sp++;
                    break;
                case OpCode.Dup2:
                    s[sp] = s[sp - 2];
                    s[sp + 1] = s[sp - 1];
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
                case OpCode.Rot4:
                {
                    JsValue top = s[sp - 1];
                    s[sp - 1] = s[sp - 2];
                    s[sp - 2] = s[sp - 3];
                    s[sp - 3] = s[sp - 4];
                    s[sp - 4] = top;
                    break;
                }

                // Bindings.
                case OpCode.LoadLocal:
                    s[sp++] = s[code[pc++]];
                    break;
                case OpCode.StoreLocal:
                    s[code[pc++]] = s[--sp];
                    break;
                case OpCode.LoadLocalChecked:
                {
                    JsValue value = s[code[pc]];
                    if (value.IsEmpty)
                        throw Realm.DeadZone(t.Keys[code[pc + 1]].Name);
                    s[sp++] = value;
                    pc += 2;
                    break;
                }
                case OpCode.StoreLocalChecked:
                {
                    if (s[code[pc]].IsEmpty)
                        throw Realm.DeadZone(t.Keys[code[pc + 1]].Name);
                    s[code[pc]] = s[--sp];
                    pc += 2;
                    break;
                }
                case OpCode.LoadEnv:
                    s[sp++] = EnvironmentAt(f, code[pc]).Slots[code[pc + 1]];
                    pc += 2;
                    break;
                case OpCode.StoreEnv:
                    EnvironmentAt(f, code[pc]).Slots[code[pc + 1]] = s[--sp];
                    pc += 2;
                    break;
                case OpCode.LoadEnvChecked:
                {
                    JsValue value = EnvironmentAt(f, code[pc]).Slots[code[pc + 1]];
                    if (value.IsEmpty)
                        throw Realm.DeadZone(t.Keys[code[pc + 2]].Name);
                    s[sp++] = value;
                    pc += 3;
                    break;
                }
                case OpCode.StoreEnvChecked:
                {
                    JsValue[] slots = EnvironmentAt(f, code[pc]).Slots;
                    if (slots[code[pc + 1]].IsEmpty)
                        throw Realm.DeadZone(t.Keys[code[pc + 2]].Name);
                    slots[code[pc + 1]] = s[--sp];
                    pc += 3;
                    break;
                }
                case OpCode.LoadGlobal:
                    s[sp++] = realm.GetGlobal(t.Keys[code[pc++]].Name);
                    break;
                case OpCode.TypeofGlobal:
                    s[sp++] = realm.TypeofGlobal(t.Keys[code[pc++]].Name);
                    break;
                case OpCode.StoreGlobal:
                    realm.SetGlobal(t.Keys[code[pc++]].Name, s[--sp], t.Strict);
                    break;
                case OpCode.InitGlobalLexical:
                    realm.InitializeGlobalLexical(t.Keys[code[pc++]].Name, s[--sp]);
                    break;
                case OpCode.DeleteGlobal:
                    s[sp++] = realm.DeleteGlobal(t.Keys[code[pc++]].Name);
                    break;
                case OpCode.ThrowConstAssign:
                    throw JsException.Type("Assignment to constant variable.");
                case OpCode.PushEnv:
                    f.Environment = new Environment((JsValue[])t.Environments[code[pc++]].Clone(), f.Environment);
                    break;
                case OpCode.PopEnv:
                    f.Environment = f.Environment!.Parent;
                    break;
                case OpCode.CopyEnv:
                    f.Environment = new Environment((JsValue[])f.Environment!.Slots.Clone(), f.Environment.Parent);
                    break;

                // The frame.
                case OpCode.LoadThis:
                    s[sp++] = f.This;
                    break;
                case OpCode.LoadNewTarget:
                    s[sp++] = f.NewTarget is { } newTarget ? newTarget.AsValue() : JsValue.Undefined;
                    break;
                case OpCode.LoadCallee:
                    s[sp++] = f.Function!.AsValue();
                    break;
                case OpCode.LoadGlobalObject:
                    s[sp++] = realm.GlobalObject.AsValue();
                    break;
                case OpCode.CreateArguments:
                    s[sp++] = CreateArguments(f).AsValue();
                    break;
                case OpCode.CreateRest:
                {
                    int first = code[pc++];
                    JsValue[] all = f.Arguments!;
                    JsValue[] rest = first < all.Length ? all[first..] : [];
                    s[sp++] = new JsArray(realm.ArrayPrototype, rest).AsValue();
                    break;
                }

                // Objects.
                case OpCode.NewObject:
                    s[sp++] = new JsObject(realm.ObjectPrototype).AsValue();
                    break;
                case OpCode.NewArray:
                {
                    int count = code[pc++];
                    sp -= count;
                    s[sp] = new JsArray(realm.ArrayPrototype, s.AsSpan(sp, count).ToArray()).AsValue();
                    sp++;
                    break;
                }
                case OpCode.DefineField:
                    s[sp - 2].AsObject.CreateDataProperty(t.Keys[code[pc++]], s[sp - 1]);
                    sp--;
                    break;
                case OpCode.DefineComputed:
                    s[sp - 3].AsObject.CreateDataProperty(Operations.ToPropertyKey(realm, s[sp - 2]), s[sp - 1]);
                    sp -= 2;
                    break;
                case OpCode.SetPrototypeField:
                {
                    JsValue value = s[--sp];
                    if (value.IsObject || value.IsNull)
                        s[sp - 1].AsObject.SetPrototype(value.ObjectOrNull);
                    break;
                }
                case OpCode.GetNamed:
                {
                    JsValue target = s[sp - 1];
                    PropertyKey key = t.Keys[code[pc++]];
                    s[sp - 1] =
                        target.Tag == JsTag.Object ? target.AsObject.Get(key, target) : Operations.GetValue(realm, target, key);
                    break;
                }
                case OpCode.GetElement:
                    s[sp - 2] = GetElement(s[sp - 2], s[sp - 1]);
                    sp--;
                    break;
                case OpCode.SetNamed:
                    Operations.SetValue(realm, s[sp - 2], t.Keys[code[pc++]], s[sp - 1], t.Strict);
                    s[sp - 2] = s[sp - 1];
                    sp--;
                    break;
                case OpCode.SetElement:
                    SetElement(s[sp - 3], s[sp - 2], s[sp - 1], t.Strict);
                    s[sp - 3] = s[sp - 1];
                    sp -= 2;
                    break;
                case OpCode.GetMethod:
                {
                    JsValue target = s[sp - 1];
                    PropertyKey key = t.Keys[code[pc++]];
                    s[sp - 1] =
                        target.Tag == JsTag.Object ? target.AsObject.Get(key, target) : Operations.GetValue(realm, target, key);
                    s[sp++] = target;
                    break;
                }
                case OpCode.GetMethodElement:
                {
                    JsValue target = s[sp - 2];
                    s[sp - 2] = GetElement(target, s[sp - 1]);
                    s[sp - 1] = target;
                    break;
                }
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

                // Operators.
                case OpCode.Add:
                {
                    JsValue a = s[sp - 2];
                    JsValue b = s[sp - 1];
                    s[sp - 2] =
                        a.Tag == JsTag.Number && b.Tag == JsTag.Number ? a.Number + b.Number : Operations.Add(realm, a, b);
                    sp--;
                    break;
                }
                case OpCode.Subtract:
                    Numeric(s, ref sp, static (a, b) => a - b);
                    break;
                case OpCode.Multiply:
                    Numeric(s, ref sp, static (a, b) => a * b);
                    break;
                case OpCode.Divide:
                    Numeric(s, ref sp, static (a, b) => a / b);
                    break;
                case OpCode.Remainder:
                    Numeric(s, ref sp, static (a, b) => a % b);
                    break;
                case OpCode.Exponent:
                    Numeric(s, ref sp, Operations.Exponent);
                    break;
                case OpCode.ShiftLeft:
                    Numeric(s, ref sp, static (a, b) => Operations.ToInt32(a) << (int)(Operations.ToUint32(b) & 31));
                    break;
                case OpCode.ShiftRight:
                    Numeric(s, ref sp, static (a, b) => Operations.ToInt32(a) >> (int)(Operations.ToUint32(b) & 31));
                    break;
                case OpCode.UnsignedShiftRight:
                    Numeric(s, ref sp, static (a, b) => Operations.ToUint32(a) >> (int)(Operations.ToUint32(b) & 31));
                    break;
                case OpCode.BitwiseAnd:
                    Numeric(s, ref sp, static (a, b) => Operations.ToInt32(a) & Operations.ToInt32(b));
                    break;
                case OpCode.BitwiseOr:
                    Numeric(s, ref sp, static (a, b) => Operations.ToInt32(a) | Operations.ToInt32(b));
                    break;
                case OpCode.BitwiseXor:
                    Numeric(s, ref sp, static (a, b) => Operations.ToInt32(a) ^ Operations.ToInt32(b));
                    break;
                case OpCode.Equal:
                    s[sp - 2] = Operations.LooseEquals(realm, s[sp - 2], s[sp - 1]);
                    sp--;
                    break;
                case OpCode.NotEqual:
                    s[sp - 2] = !Operations.LooseEquals(realm, s[sp - 2], s[sp - 1]);
                    sp--;
                    break;
                case OpCode.StrictEqual:
                    s[sp - 2] = Operations.StrictEquals(s[sp - 2], s[sp - 1]);
                    sp--;
                    break;
                case OpCode.StrictNotEqual:
                    s[sp - 2] = !Operations.StrictEquals(s[sp - 2], s[sp - 1]);
                    sp--;
                    break;
                case OpCode.Less:
                    s[sp - 2] = Compare(s[sp - 2], s[sp - 1], OpCode.Less);
                    sp--;
                    break;
                case OpCode.Greater:
                    s[sp - 2] = Compare(s[sp - 2], s[sp - 1], OpCode.Greater);
                    sp--;
                    break;
                case OpCode.LessEqual:
                    s[sp - 2] = Compare(s[sp - 2], s[sp - 1], OpCode.LessEqual);
                    sp--;
                    break;
                case OpCode.GreaterEqual:
                    s[sp - 2] = Compare(s[sp - 2], s[sp - 1], OpCode.GreaterEqual);
                    sp--;
                    break;
                case OpCode.In:
                {
                    if (s[sp - 1].ObjectOrNull is not { } target)
                    {
                        throw JsException.Type(
                            $"Cannot use 'in' operator to search for '{Describe(s[sp - 2])}' in {Describe(s[sp - 1])}"
                        );
                    }
                    s[sp - 2] = target.HasProperty(Operations.ToPropertyKey(realm, s[sp - 2]));
                    sp--;
                    break;
                }
                case OpCode.Instanceof:
                    s[sp - 2] = Operations.InstanceOf(realm, s[sp - 2], s[sp - 1]);
                    sp--;
                    break;
                case OpCode.Negate:
                    s[sp - 1] = -Operations.ToNumber(realm, s[sp - 1]);
                    break;
                case OpCode.ToNumber:
                    if (s[sp - 1].Tag != JsTag.Number)
                        s[sp - 1] = Operations.ToNumber(realm, s[sp - 1]);
                    break;
                case OpCode.Not:
                    s[sp - 1] = !Operations.ToBoolean(s[sp - 1]);
                    break;
                case OpCode.BitwiseNot:
                    s[sp - 1] = ~Operations.ToInt32(Operations.ToNumber(realm, s[sp - 1]));
                    break;
                case OpCode.Typeof:
                    s[sp - 1] = Operations.TypeOf(s[sp - 1]);
                    break;
                case OpCode.Void:
                    s[sp - 1] = JsValue.Undefined;
                    break;
                case OpCode.Increment:
                    s[sp - 1] = s[sp - 1].Number + 1;
                    break;
                case OpCode.Decrement:
                    s[sp - 1] = s[sp - 1].Number - 1;
                    break;
                case OpCode.TemplateConcat:
                {
                    int count = code[pc++];
                    sp -= count;
                    s[sp] = Concatenate(s.AsSpan(sp, count));
                    sp++;
                    break;
                }

                // Control.
                case OpCode.Jump:
                    pc = code[pc];
                    break;
                case OpCode.JumpIfFalse:
                    pc = Operations.ToBoolean(s[--sp]) ? pc + 1 : code[pc];
                    break;
                case OpCode.JumpIfTrue:
                    pc = Operations.ToBoolean(s[--sp]) ? code[pc] : pc + 1;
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
                case OpCode.OptionalJump:
                    if (s[sp - 1 - code[pc + 1]].IsNullish)
                    {
                        sp -= code[pc + 2];
                        pc = code[pc];
                    }
                    else
                        pc += 3;
                    break;
                case OpCode.Call:
                {
                    int count = code[pc];
                    int text = code[pc + 1];
                    pc += 2;
                    int bottom = sp - count - 2;
                    JsValue callee = s[bottom];
                    if (callee.Ref is ScriptFunction function && callee.Tag == JsTag.Object)
                    {
                        Frame frame = NewFrame(function, s[bottom + 1], s.AsSpan(bottom + 2, count), null);
                        f.Sp = bottom;
                        f.Pc = pc;
                        frame.Caller = f;
                        f = frame;
                        _current = f;
                        t = f.Template;
                        code = t.Code;
                        s = f.Slots;
                        pc = 0;
                        sp = f.Sp;
                        break;
                    }
                    if (callee.Ref is not JsFunction native || callee.Tag != JsTag.Object)
                        throw JsException.Type($"{t.Constants[text].AsStringUnchecked} is not a function");
                    JsValue result = native.Call(s[bottom + 1], s.AsSpan(bottom + 2, count));
                    s[bottom] = result;
                    sp = bottom + 1;
                    break;
                }
                case OpCode.New:
                {
                    int count = code[pc];
                    int text = code[pc + 1];
                    pc += 2;
                    int bottom = sp - count - 1;
                    JsValue callee = s[bottom];
                    if (callee.ObjectOrNull is not JsFunction { IsConstructor: true } constructor)
                        throw JsException.Type($"{t.Constants[text].AsStringUnchecked} is not a constructor");
                    if (constructor is ScriptFunction function)
                    {
                        Frame frame = NewConstructFrame(function, s.AsSpan(bottom + 1, count), function);
                        f.Sp = bottom;
                        f.Pc = pc;
                        frame.Caller = f;
                        f = frame;
                        _current = f;
                        t = f.Template;
                        code = t.Code;
                        s = f.Slots;
                        pc = 0;
                        sp = f.Sp;
                        break;
                    }
                    s[bottom] = constructor.Construct(s.AsSpan(bottom + 1, count), constructor);
                    sp = bottom + 1;
                    break;
                }
                case OpCode.Closure:
                    s[sp++] = new ScriptFunction(realm, t.Functions[code[pc++]], f.Environment).AsValue();
                    break;
                case OpCode.Return:
                case OpCode.ReturnUndefined:
                {
                    JsValue value = (OpCode)code[pc - 1] == OpCode.Return ? s[--sp] : JsValue.Undefined;
                    if (f.IsConstruct && !value.IsObject)
                        value = f.This;
                    // Run's finally block counts the entry frame out.
                    if (f == entry)
                        return value;
                    _frames--;
                    f = f.Caller!;
                    _current = f;
                    t = f.Template;
                    code = t.Code;
                    s = f.Slots;
                    pc = f.Pc;
                    sp = f.Sp;
                    s[sp++] = value;
                    break;
                }

                // Exceptions.
                case OpCode.Throw:
                    throw new JsException(s[--sp]);
                case OpCode.EnterTry:
                    f.PushHandler(code[pc++], sp);
                    break;
                case OpCode.LeaveTry:
                    f.PopHandler();
                    break;
                case OpCode.Gosub:
                    s[sp++] = pc + 1;
                    pc = code[pc];
                    break;
                case OpCode.Ret:
                    pc = (int)s[--sp].Number;
                    break;

                // for-in.
                case OpCode.ForInStart:
                    s[sp - 1] = JsValue.Internal(new ForInIterator(realm, s[sp - 1]));
                    break;
                case OpCode.ForInNext:
                {
                    var iterator = (ForInIterator)s[code[pc + 1]].Ref!;
                    if (iterator.MoveNext(out string key))
                    {
                        s[sp++] = key;
                        pc += 2;
                    }
                    else
                        pc = code[pc];
                    break;
                }

                default:
                    throw new InvalidOperationException($"Unknown instruction {code[pc - 1]} at {pc - 1}.");
            }
        }
    }

    private static Environment EnvironmentAt(Frame f, int hops)
    {
        Environment environment = f.Environment!;
        for (; hops > 0; hops--)
            environment = environment.Parent!;
        return environment;
    }

    private void Numeric(JsValue[] s, ref int sp, Func<double, double, double> op)
    {
        JsValue a = s[sp - 2];
        JsValue b = s[sp - 1];
        double x = a.Tag == JsTag.Number ? a.Number : Operations.ToNumber(_realm, a);
        double y = b.Tag == JsTag.Number ? b.Number : Operations.ToNumber(_realm, b);
        s[sp - 2] = op(x, y);
        sp--;
    }

    private bool Compare(JsValue a, JsValue b, OpCode op)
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

    private JsValue GetElement(JsValue target, JsValue key)
    {
        if (key.Tag == JsTag.Number)
        {
            double number = key.Number;
            uint index = (uint)number;
            if (index == number && index != uint.MaxValue)
            {
                if (target.Ref is JsArray array && target.Tag == JsTag.Object && array.TryGetDense(index, out JsValue value))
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
                $"Cannot read properties of {(target.IsNull ? "null" : "undefined")} (reading '{Describe(key)}')"
            );
        }
        PropertyKey propertyKey = Operations.ToPropertyKey(_realm, key);
        return target.Tag == JsTag.Object
            ? target.AsObject.Get(propertyKey, target)
            : Operations.GetValue(_realm, target, propertyKey);
    }

    private void SetElement(JsValue target, JsValue key, JsValue value, bool strict)
    {
        if (key.Tag == JsTag.Number && target.Ref is JsArray array && target.Tag == JsTag.Object)
        {
            double number = key.Number;
            uint index = (uint)number;
            if (index == number && index != uint.MaxValue && array.TrySetDense(index, value))
                return;
        }
        if (target.IsNullish)
        {
            throw JsException.Type(
                $"Cannot set properties of {(target.IsNull ? "null" : "undefined")} (setting '{Describe(key)}')"
            );
        }
        Operations.SetValue(_realm, target, Operations.ToPropertyKey(_realm, key), value, strict);
    }

    private JsValue Delete(JsValue target, in PropertyKey key, bool strict)
    {
        JsObject obj = Operations.ToObject(_realm, target);
        if (obj.Delete(key))
            return JsValue.True;
        if (strict)
            throw JsException.Type($"Cannot delete property '{Operations.KeyText(key)}' of {Describe(target)}");
        return JsValue.False;
    }

    private JsValue Concatenate(ReadOnlySpan<JsValue> parts)
    {
        var builder = new StringBuilder();
        foreach (JsValue part in parts)
        {
            builder.Append(Operations.ToString(_realm, part));
            if (builder.Length > Realm.MaxStringLength)
                throw JsException.Range("Invalid string length");
        }
        return builder.ToString();
    }

    private JsArguments CreateArguments(Frame f)
    {
        var arguments = new JsArguments(_realm.ObjectPrototype);
        JsValue[] values = f.Arguments!;
        for (int i = 0; i < values.Length; i++)
            arguments.Add(NumberFormatter.ToString((uint)i), values[i]);
        arguments.Add("length", values.Length, PropertyFlags.Hidden);
        if (!f.Template.Strict)
            arguments.Add("callee", f.Function!.AsValue(), PropertyFlags.Hidden);
        return arguments;
    }

    // A value as an error message shows it, without running script.
    private static string Describe(JsValue value) =>
        value.Tag switch
        {
            JsTag.String => value.AsStringUnchecked,
            JsTag.Object => value.AsObject is JsFunction ? "function" : $"#<{value.AsObject.Class}>",
            _ => value.ToString(),
        };
}

/// <summary>
/// The keys a for-in loop visits: the enumerable string keys of the object and its prototypes, each once, read when the
/// loop starts; a key deleted before its turn is skipped.
/// </summary>
internal sealed class ForInIterator
{
    private readonly JsObject? _target;
    private readonly List<string> _keys = [];
    private int _next;

    public ForInIterator(Realm realm, JsValue value)
    {
        if (value.IsNullish)
            return;
        _target = Operations.ToObject(realm, value);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var own = new List<PropertyKey>();
        for (JsObject? o = _target; o is not null; o = o.Prototype)
        {
            own.Clear();
            o.CollectOwnKeys(own);
            foreach (PropertyKey key in own)
            {
                if (key.IsSymbol || !seen.Add(key.Name))
                    continue;
                realm.Interpreter.Step();
                if (o.TryGetOwnProperty(key, out PropertyDescriptor descriptor) && descriptor.Enumerable)
                    _keys.Add(key.Name);
            }
        }
    }

    public bool MoveNext(out string key)
    {
        while (_next < _keys.Count)
        {
            key = _keys[_next++];
            if (_target!.HasProperty(key))
                return true;
        }
        key = "";
        return false;
    }
}
