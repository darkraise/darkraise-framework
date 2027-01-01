using Darkraise.Scripting.Compiling;

namespace Darkraise.Scripting.Runtime.Trees;

/// <summary>
/// Makes the block at one place of a function's instructions: it runs them on a stack of expressions instead of values.
/// What is on that stack has not run yet, so before a step that may change what it reads or that a script could notice,
/// it is run, in its order, each value into its own place of the frame's stack.
/// </summary>
internal sealed class BlockBuilder(FunctionTree tree, FunctionTemplate t, int start, int depth)
{
    // An expression runs its operands on the native stack.
    private const int MaxHeight = 24;

    // About what an instruction's node takes.
    public const int NodeBytes = 96;

    private readonly List<Step> _steps = [];

    // The expressions on top of the values that were on the stack at the block's start.
    private readonly List<Entry> _stack = [];
    private readonly int _startDepth = depth;
    private int _base;
    private bool _wentBack;

    private readonly record struct Entry(Expr Value, int Height);

    public int Instructions { get; private set; }

    private int Depth => _base + _stack.Count;

    public Block Build(int maxInstructions)
    {
        _base = _startDepth;
        int pc = start;
        int cost = 0;
        for (; ; Instructions++)
        {
            Heap.Step();
            Heap.Allocate(NodeBytes);
            int at = pc;
            Ending? ending = Instructions < maxInstructions ? Add(ref pc) : JumpTo(pc);
            cost += Math.Max(1, pc - at);
            if (ending is not null)
                return Finish(cost, ending);
        }
    }

    private Block Finish(int cost, Ending ending)
    {
        for (int i = 1; i < _steps.Count; i++)
            _steps[i - 1].Next = _steps[i];
        Expr? repeats = null;
        if (ending is TestEnding test && test.TryGetRepeat(start, _startDepth, out Expr? condition, out Edge? exit))
        {
            repeats = condition;
            ending = new JumpEnding(exit);
        }
        return new Block(start, cost, _steps.Count > 0 ? _steps[0] : null, repeats, ending);
    }

    private Edge EdgeTo(int pc) => new(tree, pc, Depth);

    private JumpEnding JumpTo(int pc)
    {
        SettleInPlace();
        return new JumpEnding(EdgeTo(pc));
    }

    private Ending? Add(ref int pc)
    {
        int[] code = t.Code;
        int at = pc;
        var op = (OpCode)code[pc++];
        switch (op)
        {
            case OpCode.Nop:
                return null;
            case OpCode.PushUndefined:
                Push(JsValue.Undefined);
                return null;
            case OpCode.PushNull:
                Push(JsValue.Null);
                return null;
            case OpCode.PushTrue:
                Push(JsValue.True);
                return null;
            case OpCode.PushFalse:
                Push(JsValue.False);
                return null;
            case OpCode.PushEmpty:
                Push(JsValue.Empty);
                return null;
            case OpCode.PushInt:
                Push((double)code[pc++]);
                return null;
            case OpCode.PushConst:
                Push(t.Constants[code[pc++]]);
                return null;

            case OpCode.Pop:
                Discard(Pop());
                return null;
            case OpCode.Drop:
                SettleInPlace();
                SetDepth(Depth - code[pc++]);
                return null;
            case OpCode.Dup:
                SettleTop(1);
                _stack.Add(_stack[^1]);
                return null;
            case OpCode.Dup2:
                SettleTop(2);
                _stack.Add(_stack[^2]);
                _stack.Add(_stack[^2]);
                return null;
            case OpCode.Swap:
            case OpCode.Rot3:
                SettleInPlace();
                _steps.Add(new ShuffleStep(op, Depth));
                return null;

            case OpCode.LoadLocal:
                Push(new SlotExpr(code[pc++]), 1);
                return null;
            case OpCode.StoreLocal:
                SetSlot(code[pc++], Pop());
                return null;
            case OpCode.LoadLocalChecked:
                Push(new CheckedSlotExpr(t, code[pc], code[pc + 1], at), 1);
                pc += 2;
                return null;
            case OpCode.StoreLocalChecked:
            {
                Entry value = Pop();
                Settle(writes: code[pc]);
                _steps.Add(new SetCheckedSlotStep(t, code[pc], code[pc + 1], value.Value, at));
                pc += 2;
                return null;
            }
            case OpCode.StepLocal:
                Settle(writes: code[pc]);
                _steps.Add(new CountStep(t, code[pc], code[pc + 1], code[pc + 2], at));
                pc += 3;
                return null;
            case OpCode.LoadEnv:
                Push(new CapturedExpr(t, code[pc], code[pc + 1], -1, at), 1);
                pc += 2;
                return null;
            case OpCode.LoadEnvChecked:
                Push(new CapturedExpr(t, code[pc], code[pc + 1], code[pc + 2], at), 1);
                pc += 3;
                return null;
            case OpCode.LoadImport:
                Push(new ImportExpr(t, code[pc], code[pc + 1], at), 1);
                pc += 2;
                return null;
            case OpCode.StoreEnv:
            case OpCode.StoreEnvChecked:
            {
                Entry value = Pop();
                Settle();
                bool isChecked = op == OpCode.StoreEnvChecked;
                _steps.Add(new SetCapturedStep(t, code[pc], code[pc + 1], isChecked ? code[pc + 2] : -1, value.Value, at));
                pc += isChecked ? 3 : 2;
                return null;
            }
            case OpCode.LoadGlobal:
                Push(new GlobalExpr(t, code[pc++], at), 1);
                return null;
            case OpCode.StoreGlobal:
            {
                Entry value = Pop();
                Settle();
                _steps.Add(new SetGlobalStep(t, code[pc++], value.Value, at));
                return null;
            }
            case OpCode.PopEnv:
                Settle();
                _steps.Add(new PopEnvironmentStep());
                return null;
            case OpCode.GetMethodElement:
                SettleInPlace();
                _steps.Add(new MethodElementStep(Depth - 2, at));
                return null;
            case OpCode.TemplateConcat:
            {
                int count = code[pc++];
                SettleInPlace();
                _steps.Add(new ConcatenateStep(Depth - count, count, at));
                SetDepth(Depth - count + 1);
                return null;
            }
            case OpCode.LoadThis:
                Push(new ThisExpr(), 1);
                return null;

            case OpCode.GetNamed:
                Push(Named(Pop(), code[pc++], at, out int namedHeight), namedHeight);
                return null;
            case OpCode.GetMethod:
            {
                // The object is the call's `this`, in the place above the function's.
                Entry target = Pop();
                if (!IsPlain(target.Value))
                {
                    Settle();
                    int place = Depth + 1;
                    _steps.Add(new SetSlotStep(place, target.Value));
                    target = new Entry(new SlotExpr(place), 1);
                }
                Push(Named(target, code[pc++], at, out int methodHeight), methodHeight);
                _stack.Add(target);
                return null;
            }
            case OpCode.NewObject:
                pc++;
                Push(new ObjectExpr(t, at), 1);
                return null;
            case OpCode.DefineField:
            {
                int key = code[pc++];
                Entry value = Pop();
                if (_stack.Count > 0 && _stack[^1].Value is ObjectExpr made && made.TryAdd(key, value.Value))
                {
                    Entry literal = Pop();
                    Push(made, HeightOver(literal, value));
                    return null;
                }
                SettleTop(1);
                _steps.Add(new DefineFieldStep(t, _stack[^1].Value, key, value.Value, at));
                return null;
            }
            case OpCode.NewArray:
            {
                var elements = new Expr[code[pc++]];
                int height = 0;
                for (int i = elements.Length - 1; i >= 0; i--)
                {
                    Entry element = Pop();
                    elements[i] = element.Value;
                    height = Math.Max(height, element.Height);
                }
                Push(new ArrayExpr(elements, at), height + 1);
                return null;
            }
            case OpCode.GetElement:
            {
                Entry key = Pop();
                Entry target = Pop();
                Push(Element(target, key, at), HeightOver(target, key));
                return null;
            }
            case OpCode.SetNamed:
            {
                int key = code[pc++];
                Entry value = Pop();
                Entry target = Pop();
                Settle();
                bool isNeeded = !SkipPop(ref pc);
                _steps.Add(new SetNamedStep(t, target.Value, key, value.Value, isNeeded ? Depth : -1, at));
                if (isNeeded)
                    PushPlace();
                return null;
            }
            case OpCode.SetElement:
            {
                Entry value = Pop();
                Entry key = Pop();
                Entry target = Pop();
                Settle();
                bool isNeeded = !SkipPop(ref pc);
                _steps.Add(new SetElementStep(target.Value, key.Value, value.Value, t.Strict, isNeeded ? Depth : -1, at));
                if (isNeeded)
                    PushPlace();
                return null;
            }

            case OpCode.Add:
            case OpCode.Subtract:
            case OpCode.Multiply:
            case OpCode.Divide:
            case OpCode.Remainder:
            case OpCode.ShiftLeft:
            case OpCode.ShiftRight:
            case OpCode.UnsignedShiftRight:
            case OpCode.BitwiseAnd:
            case OpCode.BitwiseOr:
            case OpCode.BitwiseXor:
            case OpCode.StrictEqual:
            case OpCode.StrictNotEqual:
            case OpCode.Less:
            case OpCode.Greater:
            case OpCode.LessEqual:
            case OpCode.GreaterEqual:
            {
                Entry right = Pop();
                Entry left = Pop();
                Push(Binary(op, left.Value, right.Value, at), HeightOver(left, right));
                return null;
            }
            case OpCode.Equal:
            case OpCode.NotEqual:
            {
                Entry right = Pop();
                Entry left = Pop();
                Push(new LooseEqualityExpr(left.Value, right.Value, op == OpCode.Equal, at), HeightOver(left, right));
                return null;
            }
            case OpCode.Negate:
            case OpCode.BitwiseNot:
            {
                Entry operand = Pop();
                Push(new SignExpr(operand.Value, op == OpCode.Negate, at), operand.Height + 1);
                return null;
            }
            case OpCode.Not:
            {
                Entry operand = Pop();
                Push(new NotExpr(operand.Value), operand.Height + 1);
                return null;
            }
            case OpCode.ToNumber:
            {
                Entry operand = Pop();
                Push(new ToNumberExpr(operand.Value, at), operand.Height + 1);
                return null;
            }
            case OpCode.ToNumeric:
            {
                Entry operand = Pop();
                Push(new StepExpr(operand.Value, 0, at), operand.Height + 1);
                return null;
            }
            case OpCode.ToText:
            {
                Entry operand = Pop();
                Push(new ToTextExpr(operand.Value, at), operand.Height + 1);
                return null;
            }
            case OpCode.Increment:
            case OpCode.Decrement:
            {
                Entry operand = Pop();
                Push(new StepExpr(operand.Value, op == OpCode.Increment ? 1 : -1, at), operand.Height + 1);
                return null;
            }

            case OpCode.Jump:
                // The block goes on through it, once from a loop's end to its test.
                if (code[pc] <= at)
                {
                    if (_wentBack || code[pc] == start)
                        return JumpTo(code[pc]);
                    _wentBack = true;
                }
                pc = code[pc];
                return null;
            case OpCode.IteratorNext:
            {
                SettleInPlace();
                var next = new Edge(tree, pc + 2, Depth + 1);
                return new IteratorNextEnding(
                    new InstructionEnding(tree, at, Depth),
                    code[pc + 1],
                    Depth,
                    at,
                    next,
                    EdgeTo(code[pc])
                );
            }
            case OpCode.JumpIfFalse:
            case OpCode.JumpIfTrue:
            {
                Entry test = Pop();
                SettleInPlace();
                Edge jump = EdgeTo(code[pc]);
                Edge next = EdgeTo(pc + 1);
                return op == OpCode.JumpIfFalse ? new TestEnding(test.Value, next, jump) : new TestEnding(test.Value, jump, next);
            }
            case OpCode.JumpIfFalseKeep:
            case OpCode.JumpIfTrueKeep:
                // `a && b` as a condition: the jump leads to the test of the same value.
                if ((OpCode)code[code[pc]] is OpCode.JumpIfFalse or OpCode.JumpIfTrue)
                {
                    Entry test = Pop();
                    SettleInPlace();
                    bool jumpsWhen = op == OpCode.JumpIfTrueKeep;
                    int second = code[pc];
                    bool secondJumps = (OpCode)code[second] == OpCode.JumpIfTrue == jumpsWhen;
                    Edge jump = EdgeTo(secondJumps ? code[second + 1] : second + 2);
                    Edge next = EdgeTo(pc + 1);
                    return jumpsWhen ? new TestEnding(test.Value, jump, next) : new TestEnding(test.Value, next, jump);
                }
                return Keep(op, code[pc], pc + 1);
            case OpCode.JumpIfNotNullishKeep:
                return Keep(op, code[pc], pc + 1);
            case OpCode.JumpIfNotUndefined:
            {
                SettleInPlace();
                int slot = Depth - 1;
                Edge jump = new(tree, code[pc], slot);
                Edge next = new(tree, pc + 1, slot);
                return new KeepEnding(op, slot, jump, next);
            }

            case OpCode.Call:
            {
                int count = code[pc];
                int text = code[pc + 1];
                pc += 2;
                var arguments = new Expr[count];
                for (int i = count - 1; i >= 0; i--)
                    arguments[i] = Pop().Value;
                Expr self = Pop().Value;
                Expr function = Pop().Value;
                SettleInPlace();
                int slot = Depth;
                return new CallEnding(t, function, self, arguments, slot, text, at, new Edge(tree, pc, slot + 1));
            }
            case OpCode.New:
            {
                int count = code[pc];
                int text = code[pc + 1];
                pc += 2;
                var arguments = new Expr[count];
                for (int i = count - 1; i >= 0; i--)
                    arguments[i] = Pop().Value;
                Expr constructor = Pop().Value;
                SettleInPlace();
                int slot = Depth;
                return new NewEnding(t, constructor, arguments, slot, text, at, new Edge(tree, pc, slot + 1));
            }
            case OpCode.Return:
                return new ReturnEnding(Pop().Value);
            case OpCode.ReturnUndefined:
                return new ReturnEnding(null);

            default:
                SettleInPlace();
                HasHandlers |= op == OpCode.EnterTry;
                if (!TryGetEffect(op, code, pc, out int operands, out int change))
                    return new InstructionEnding(tree, at, Depth);
                _steps.Add(new InstructionStep(at, Depth, Depth + change));
                SetDepth(Depth + change);
                pc += operands;
                return null;
        }
    }

    // What the interpreter's other instructions that only go on to the next one do to the stack.
    private static bool TryGetEffect(OpCode op, int[] code, int pc, out int operands, out int change)
    {
        (operands, change) = op switch
        {
            OpCode.Rot4 => (0, 0),
            OpCode.PushEnv => (1, 0),
            OpCode.CopyEnv => (0, 0),
            OpCode.TypeofGlobal => (1, 1),
            OpCode.ArrayAppend => (0, -1),
            OpCode.DefineComputed => (1, -2),
            OpCode.In or OpCode.Instanceof or OpCode.Exponent => (0, -1),
            OpCode.Typeof => (0, 0),
            OpCode.Closure => (1, 1),
            OpCode.EnterTry => (1, 0),
            OpCode.LeaveTry => (0, 0),
            _ => (-1, 0),
        };
        return operands >= 0;
    }

    private KeepEnding Keep(OpCode op, int target, int next)
    {
        SettleInPlace();
        return new KeepEnding(op, Depth - 1, new Edge(tree, target, Depth), new Edge(tree, next, Depth - 1));
    }

    private static int HeightOver(Entry a, Entry b) => Math.Max(a.Height, b.Height) + 1;

    // A constant or a register: reading it later gives the same unless a step writes the register.
    public bool HasHandlers { get; private set; }

    private bool IsPlain(Expr value) => value is ConstantExpr || value is SlotExpr slot && slot.Slot < t.RegisterCount;

    private void Push(JsValue value) => Push(new ConstantExpr(value), 1);

    private void Push(Expr value, int height)
    {
        _stack.Add(new Entry(value, height));
        if (height > MaxHeight)
            Settle();
    }

    // The value a step has just put into the place on top of the stack.
    private void PushPlace() => _stack.Add(new Entry(new SlotExpr(Depth), 1));

    private Entry Pop()
    {
        if (_stack.Count == 0)
            return new Entry(new SlotExpr(--_base), 1);
        Entry top = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);
        return top;
    }

    private void SetDepth(int depth)
    {
        _stack.Clear();
        _base = depth;
    }

    private void Discard(Entry entry)
    {
        if (entry.Value is ConstantExpr or SlotExpr or ThisExpr)
            return;
        Settle();
        _steps.Add(new DiscardStep(entry.Value));
    }

    // Runs what waits on the stack, but for constants and for registers that the next step does not write.
    private void Settle(int writes = -1)
    {
        for (int i = 0; i < _stack.Count; i++)
        {
            Expr value = _stack[i].Value;
            if (IsPlain(value) && !(value is SlotExpr slot && slot.Slot == writes))
                continue;
            Place(i);
        }
    }

    private void SettleTop(int needed)
    {
        while (_stack.Count < needed)
            _stack.Insert(0, new Entry(new SlotExpr(--_base), 1));
        Settle();
    }

    private void SettleInPlace()
    {
        for (int i = 0; i < _stack.Count; i++)
            Place(i);
        SetDepth(Depth);
    }

    private void Place(int i)
    {
        int place = _base + i;
        Expr value = _stack[i].Value;
        if (value is SlotExpr slot && slot.Slot == place)
            return;
        _steps.Add(value.GivesNumber ? new SetNumberStep(place, value) : new SetSlotStep(place, value));
        _stack[i] = new Entry(new SlotExpr(place), 1);
    }

    private void SetSlot(int slot, Entry value)
    {
        Settle(writes: slot);
        _steps.Add(value.Value.GivesNumber ? new SetNumberStep(slot, value.Value) : new SetSlotStep(slot, value.Value));
    }

    private bool SkipPop(ref int pc)
    {
        if ((OpCode)t.Code[pc] != OpCode.Pop)
            return false;
        pc++;
        return true;
    }

    private Expr Named(Entry target, int key, int pc, out int height)
    {
        height = target.Height + 1;
        return target.Value is SlotExpr slot
            ? new NamedExpr<SlotOperand>(t, new SlotOperand(slot.Slot), key, pc)
            : new NamedExpr<NodeOperand>(t, new NodeOperand(target.Value), key, pc);
    }

    private static Expr Element(Entry target, Entry key, int pc) =>
        target.Value is SlotExpr slot
            ? Element(new SlotOperand(slot.Slot), key.Value, pc)
            : Element(new NodeOperand(target.Value), key.Value, pc);

    private static Expr Element<TObject>(TObject target, Expr key, int pc)
        where TObject : struct, IOperand =>
        key is SlotExpr slot
            ? new ElementExpr<TObject, SlotOperand>(target, new SlotOperand(slot.Slot), pc)
            : new ElementExpr<TObject, NodeOperand>(target, new NodeOperand(key), pc);

    private static Expr Binary(OpCode op, Expr left, Expr right, int pc) =>
        left is SlotExpr slot ? Binary(op, new SlotOperand(slot.Slot), right, pc) : Binary(op, new NodeOperand(left), right, pc);

    private static Expr Binary<TLeft>(OpCode op, TLeft left, Expr right, int pc)
        where TLeft : struct, IOperand =>
        right switch
        {
            SlotExpr slot => Binary(op, left, new SlotOperand(slot.Slot), pc),
            ConstantExpr { Value: { IsNumber: true } value } => Binary(op, left, new NumberOperand(value.Number), pc),
            _ => Binary(op, left, new NodeOperand(right), pc),
        };

    private static Expr Binary<TLeft, TRight>(OpCode op, TLeft left, TRight right, int pc)
        where TLeft : struct, IOperand
        where TRight : struct, IOperand =>
        op switch
        {
            OpCode.Add => new AddExpr<TLeft, TRight>(left, right, pc),
            OpCode.Subtract => new ArithmeticExpr<Subtraction, TLeft, TRight>(left, right, pc),
            OpCode.Multiply => new ArithmeticExpr<Multiplication, TLeft, TRight>(left, right, pc),
            OpCode.Divide => new ArithmeticExpr<Division, TLeft, TRight>(left, right, pc),
            OpCode.Remainder => new ArithmeticExpr<Remaindering, TLeft, TRight>(left, right, pc),
            OpCode.ShiftLeft => new ArithmeticExpr<LeftShift, TLeft, TRight>(left, right, pc),
            OpCode.ShiftRight => new ArithmeticExpr<RightShift, TLeft, TRight>(left, right, pc),
            OpCode.UnsignedShiftRight => new ArithmeticExpr<UnsignedRightShift, TLeft, TRight>(left, right, pc),
            OpCode.BitwiseAnd => new ArithmeticExpr<Conjunction, TLeft, TRight>(left, right, pc),
            OpCode.BitwiseOr => new ArithmeticExpr<Disjunction, TLeft, TRight>(left, right, pc),
            OpCode.BitwiseXor => new ArithmeticExpr<ExclusiveDisjunction, TLeft, TRight>(left, right, pc),
            OpCode.StrictEqual => new StrictEqualityExpr<TLeft, TRight>(left, right, equal: true),
            OpCode.StrictNotEqual => new StrictEqualityExpr<TLeft, TRight>(left, right, equal: false),
            OpCode.Less => new ComparisonExpr<LessThan, TLeft, TRight>(left, right, pc),
            OpCode.Greater => new ComparisonExpr<GreaterThan, TLeft, TRight>(left, right, pc),
            OpCode.LessEqual => new ComparisonExpr<AtMost, TLeft, TRight>(left, right, pc),
            _ => new ComparisonExpr<AtLeast, TLeft, TRight>(left, right, pc),
        };
}
