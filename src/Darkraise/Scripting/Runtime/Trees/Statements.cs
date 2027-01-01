using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Darkraise.Scripting.Compiling;

namespace Darkraise.Scripting.Runtime.Trees;

/// <summary>A step of a block, run for what it does.</summary>
internal abstract class Step
{
    // The step after it in its block.
    public Step? Next;

    public abstract void Run(Interpreter vm, Frame f, JsValue[] s);
}

internal sealed class SetSlotStep(int slot, Expr value) : Step
{
    public override void Run(Interpreter vm, Frame f, JsValue[] s) => value.Eval(vm, f, s, out s[slot]);
}

internal sealed class SetNumberStep(int slot, Expr value) : Step
{
    public override void Run(Interpreter vm, Frame f, JsValue[] s)
    {
        double number = value.Number(vm, f, s);
        if (vm.IsOther(number))
            s[slot] = vm.TakeOther();
        else
            JsValue.Write(out s[slot], number);
    }
}

internal sealed class SetCheckedSlotStep(FunctionTemplate t, int slot, int key, Expr value, int pc) : Step
{
    public override void Run(Interpreter vm, Frame f, JsValue[] s)
    {
        value.Eval(vm, f, s, out JsValue result);
        if (s[slot].IsEmpty)
            throw Interpreter.DeadZone(f, t, key, pc);
        JsValue.Copy(result, out s[slot]);
    }
}

internal sealed class SetCapturedStep(FunctionTemplate t, int hops, int slot, int key, Expr value, int pc) : Step
{
    public override void Run(Interpreter vm, Frame f, JsValue[] s)
    {
        value.Eval(vm, f, s, out JsValue result);
        ref JsValue place = ref Interpreter.EnvironmentAt(f, hops).Slots[slot];
        if (key >= 0 && place.IsEmpty)
            throw Interpreter.DeadZone(f, t, key, pc);
        JsValue.Copy(result, out place);
    }
}

internal sealed class CountStep(FunctionTemplate t, int slot, int key, int step, int pc) : Step
{
    public override void Run(Interpreter vm, Frame f, JsValue[] s)
    {
        ref JsValue value = ref s[slot];
        if (value.Tag == JsTag.Number)
        {
            JsValue.Write(out value, value.Number + step);
            return;
        }
        f.Pc = pc;
        vm.StepSlow(t, ref value, key, step);
    }
}

internal sealed class DiscardStep(Expr value) : Step
{
    public override void Run(Interpreter vm, Frame f, JsValue[] s) => value.Eval(vm, f, s, out _);
}

/// <summary>Assigns a property; the value is left in a slot when the code goes on with it.</summary>
internal sealed class SetNamedStep(FunctionTemplate t, Expr target, int key, Expr value, int resultSlot, int pc) : Step
{
    private readonly bool _holds = Expr.HidesAny([target, value]);

    public override void Run(Interpreter vm, Frame f, JsValue[] s)
    {
        target.Eval(vm, f, s, out JsValue to);
        if (_holds)
            vm.Hold(to);
        value.Eval(vm, f, s, out JsValue result);
        if (_holds)
            vm.Release();
        f.Pc = pc;
        // Before a setter runs, so that it is seen.
        if (resultSlot >= 0)
            JsValue.Copy(result, out s[resultSlot]);
        vm.SetNamed(t, key, to, result);
    }
}

/// <summary>Gives an object being made a property, whatever its prototypes have.</summary>
internal sealed class DefineFieldStep(FunctionTemplate t, Expr target, int key, Expr value, int pc) : Step
{
    public override void Run(Interpreter vm, Frame f, JsValue[] s)
    {
        value.Eval(vm, f, s, out JsValue result);
        target.Eval(vm, f, s, out JsValue to);
        f.Pc = pc;
        Interpreter.DefineField(to.AsObject, t.Keys[key], result);
    }
}

internal sealed class SetElementStep(Expr target, Expr key, Expr value, bool strict, int resultSlot, int pc) : Step
{
    private readonly bool _holds = Expr.HidesAny([target, key, value]);

    public override void Run(Interpreter vm, Frame f, JsValue[] s)
    {
        target.Eval(vm, f, s, out JsValue to);
        if (_holds)
            vm.Hold(to);
        key.Eval(vm, f, s, out JsValue name);
        if (_holds)
            vm.Hold(name);
        value.Eval(vm, f, s, out JsValue result);
        if (_holds)
            vm.Release(2);
        f.Pc = pc;
        if (resultSlot >= 0)
            JsValue.Copy(result, out s[resultSlot]);
        if (name.Tag == JsTag.Number && to.Ref is JsArray array)
        {
            ref JsValue element = ref array.FindWritable(name.Number);
            if (!Unsafe.IsNullRef(ref element))
                JsValue.Copy(result, out element);
            else
                vm.SetElement(to, name, result, strict);
        }
        else if (name.Tag == JsTag.Object)
        {
            vm.Hold(to);
            vm.Hold(result);
            vm.SetElement(to, name, result, strict);
            vm.Release(2);
        }
        else
            vm.SetElement(to, name, result, strict);
    }
}

/// <summary>An instruction the interpreter runs as it is, its operands on the stack; it neither jumps nor calls.</summary>
internal sealed class InstructionStep(int pc, int depth, int after) : Step
{
    public override void Run(Interpreter vm, Frame f, JsValue[] s)
    {
        f.Pc = pc;
        int sp = depth;
        vm.ExecuteCold(f, pc, ref sp, out Frame? callee);
        Debug.Assert(callee is null && sp == after, "An instruction with another effect on the stack.");
    }
}

internal sealed class SetGlobalStep(FunctionTemplate t, int key, Expr value, int pc) : Step
{
    public override void Run(Interpreter vm, Frame f, JsValue[] s)
    {
        value.Eval(vm, f, s, out JsValue result);
        f.Pc = pc;
        vm.Realm.SetGlobal(t.Keys[key].Name, result, t.Strict, t.Source.Scope);
    }
}

internal sealed class PopEnvironmentStep : Step
{
    public override void Run(Interpreter vm, Frame f, JsValue[] s) => f.Environment = f.Environment!.Parent;
}

/// <summary>Puts o[key] and o where o and key were, for a call of the method.</summary>
internal sealed class MethodElementStep(int slot, int pc) : Step
{
    public override void Run(Interpreter vm, Frame f, JsValue[] s)
    {
        f.Pc = pc;
        JsValue target = s[slot];
        vm.Hold(target);
        vm.ReadElement(out s[slot], target, s[slot + 1]);
        vm.Release();
        s[slot + 1] = target;
    }
}

internal sealed class ConcatenateStep(int slot, int count, int pc) : Step
{
    public override void Run(Interpreter vm, Frame f, JsValue[] s)
    {
        f.Pc = pc;
        vm.ConcatenateTo(ref s[slot], s.AsSpan(slot, count));
    }
}

/// <summary>Reorders the values on top of the stack.</summary>
internal sealed class ShuffleStep(OpCode op, int sp) : Step
{
    public override void Run(Interpreter vm, Frame f, JsValue[] s)
    {
        JsValue top = s[sp - 1];
        s[sp - 1] = s[sp - 2];
        if (op == OpCode.Swap)
        {
            s[sp - 2] = top;
            return;
        }
        s[sp - 2] = s[sp - 3];
        s[sp - 3] = top;
    }
}

/// <summary>A place in the code that a block goes on at, and the block there once it was needed.</summary>
internal sealed class Edge(FunctionTree tree, int pc, int depth)
{
    private Block? _block;

    public int Pc => pc;

    public int Depth => depth;

    public Block Block => _block ?? Make();

    private Block Make() => _block = tree.At(pc, depth);
}

/// <summary>What a block does last. It gives the block to go on with, or null to leave the trees.</summary>
internal abstract class Ending
{
    public abstract Block? Run(Interpreter vm, Frame f, JsValue[] s);
}

internal sealed class JumpEnding(Edge to) : Ending
{
    public override Block? Run(Interpreter vm, Frame f, JsValue[] s) => to.Block;
}

internal sealed class TestEnding(Expr test, Edge holds, Edge fails) : Ending
{
    public override Block? Run(Interpreter vm, Frame f, JsValue[] s) => test.Test(vm, f, s) ? holds.Block : fails.Block;

    // Whether one way leads to a place, with when it does and the other way.
    public bool TryGetRepeat(int pc, int depth, [NotNullWhen(true)] out Expr? condition, [NotNullWhen(true)] out Edge? exit)
    {
        bool whenHolds = holds.Pc == pc && holds.Depth == depth;
        condition = null;
        exit = null;
        if (!whenHolds && (fails.Pc != pc || fails.Depth != depth))
            return false;
        condition = whenHolds ? test : new NotExpr(test);
        exit = whenHolds ? fails : holds;
        return true;
    }
}

/// <summary>Tests the value on top of the stack, which the jump keeps and the code after it does not.</summary>
internal sealed class KeepEnding(OpCode op, int slot, Edge jump, Edge next) : Ending
{
    public override Block? Run(Interpreter vm, Frame f, JsValue[] s)
    {
        ref JsValue value = ref s[slot];
        bool jumps = op switch
        {
            OpCode.JumpIfFalseKeep => !Operations.ToBoolean(value),
            OpCode.JumpIfTrueKeep => Operations.ToBoolean(value),
            OpCode.JumpIfNotNullishKeep => !value.IsNullish,
            _ => !value.IsUndefined,
        };
        return jumps ? jump.Block : next.Block;
    }
}

internal sealed class ReturnEnding(Expr? value) : Ending
{
    public override Block? Run(Interpreter vm, Frame f, JsValue[] s)
    {
        Eval(vm, f, s, out JsValue result);
        return vm.LeaveFrame(f, result);
    }

    public void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result)
    {
        if (value is null)
            result = default;
        else
            value.Eval(vm, f, s, out result);
    }
}

internal sealed class CallEnding(
    FunctionTemplate t,
    Expr function,
    Expr self,
    Expr[] arguments,
    int slot,
    int text,
    int pc,
    Edge next
) : Ending
{
    private readonly bool _holds = Expr.HidesAny([function, self]);

    public override Block? Run(Interpreter vm, Frame f, JsValue[] s)
    {
        function.Eval(vm, f, s, out JsValue called);
        if (_holds)
            vm.Hold(called);
        self.Eval(vm, f, s, out JsValue receiver);
        if (_holds)
            vm.Release();
        if (called.Ref is ScriptFunction script && script.Template.IsPlain && script.Realm == vm.Realm)
        {
            Frame callee = vm.PrepareFrame(script, receiver);
            // The heap walk finds it there while its arguments are evaluated.
            if (f.Idle != callee)
                vm.SetIdle(f, callee);
            JsValue[] parameters = callee.Slots;
            int count = script.Template.ParameterCount;
            for (int i = 0; i < arguments.Length; i++)
            {
                if (i < count)
                    arguments[i].Eval(vm, f, s, out parameters[i]);
                else
                    arguments[i].Eval(vm, f, s, out _);
            }
            f.Pc = pc;
            vm.PushFrameCount();
            f.Pc = next.Pc;
            f.Sp = slot;
            if (script.Template.Tree?.Whole is { } whole)
            {
                vm.Compute(f, callee, whole, out s[slot]);
                f.Sp = slot + 1;
                return next.Block;
            }
            if (f.Next != next)
                f.Next = next;
            return vm.EnterFrame(f, callee);
        }
        JsValue.Copy(called, out s[slot]);
        JsValue.Copy(receiver, out s[slot + 1]);
        for (int i = 0; i < arguments.Length; i++)
            arguments[i].Eval(vm, f, s, out s[slot + 2 + i]);
        f.Pc = pc;
        Frame? forwarded = null;
        ReadOnlySpan<JsValue> given = s.AsSpan(slot + 2, arguments.Length);
        if (called.Ref is NativeFunction { Direct: { } direct } native && native.Realm == vm.Realm)
        {
            s[slot] = vm.CallNative(direct, receiver, given);
            vm.Step();
        }
        else if (called.Ref is ScriptFunction other && other.Realm == vm.Realm)
            forwarded = vm.NewFrame(other, receiver, given, null);
        else
            forwarded = vm.CallOther(called, receiver, given, t, text, out s[slot]);
        if (forwarded is null)
            return next.Block;
        f.Pc = next.Pc;
        f.Sp = slot;
        if (f.Next != next)
            f.Next = next;
        return vm.EnterFrame(f, forwarded);
    }
}

internal sealed class NewEnding(FunctionTemplate t, Expr constructor, Expr[] arguments, int slot, int text, int pc, Edge next)
    : Ending
{
    public override Block? Run(Interpreter vm, Frame f, JsValue[] s)
    {
        constructor.Eval(vm, f, s, out JsValue called);
        JsValue.Copy(called, out s[slot]);
        for (int i = 0; i < arguments.Length; i++)
            arguments[i].Eval(vm, f, s, out s[slot + 1 + i]);
        f.Pc = pc;
        if (vm.Construct(called, s.AsSpan(slot + 1, arguments.Length), t, text, out s[slot]) is not { } callee)
            return next.Block;
        f.Pc = next.Pc;
        f.Sp = slot;
        if (f.Next != next)
            f.Next = next;
        return vm.EnterFrame(f, callee);
    }
}

/// <summary>The next value of a loop over an iterable; a generator's comes from the interpreter, which resumes it.</summary>
internal sealed class IteratorNextEnding(Ending generators, int register, int slot, int pc, Edge next, Edge exit) : Ending
{
    public override Block? Run(Interpreter vm, Frame f, JsValue[] s)
    {
        IteratorRecord iterator = Interpreter.IteratorAt(s, register);
        if (iterator.Generator is not null)
            return generators.Run(vm, f, s);
        f.Pc = pc;
        return iterator.MoveNext(out s[slot]) ? next.Block : exit.Block;
    }
}

/// <summary>An instruction the interpreter runs as it is and that may jump or call.</summary>
internal sealed class InstructionEnding(FunctionTree tree, int pc, int depth) : Ending
{
    private Edge? _first;
    private Edge? _second;

    public override Block? Run(Interpreter vm, Frame f, JsValue[] s)
    {
        f.Pc = pc;
        int sp = depth;
        int next = vm.ExecuteCold(f, pc, ref sp, out Frame? callee);
        if (callee is null)
            return EdgeTo(next, sp).Block;
        f.Pc = next;
        f.Sp = sp;
        // The result lands on the stack.
        f.Next = EdgeTo(next, sp + 1);
        return vm.EnterFrame(f, callee);
    }

    private Edge EdgeTo(int to, int at)
    {
        if (_first is null || _first.Pc == to && _first.Depth == at)
            return _first ??= new Edge(tree, to, at);
        if (_second is null || _second.Pc != to || _second.Depth != at)
            _second = new Edge(tree, to, at);
        return _second;
    }
}

/// <summary>
/// Code that runs from its start to its end, as steps and what follows them. A loop whose end leads back to its own start
/// is one block, which repeats while its test holds.
/// </summary>
internal sealed class Block(int pc, int cost, Step? first, Expr? repeats, Ending ending)
{
    public Block? Run(Interpreter vm, Frame f)
    {
        JsValue[] s = f.Slots;
        do
        {
            vm.Charge(f, cost, pc);
            for (Step? step = first; step is not null; step = step.Next)
                step.Run(vm, f, s);
        } while (repeats is not null && repeats.Test(vm, f, s));
        return ending.Run(vm, f, s);
    }

    // Whether the function is this block alone: it computes and returns.
    public bool IsWhole => repeats is null && ending is ReturnEnding;

    // Runs such a function on its own frame, which the caller enters and leaves.
    public void Compute(Interpreter vm, Frame f, out JsValue result)
    {
        JsValue[] s = f.Slots;
        vm.Charge(f, cost, pc);
        for (Step? step = first; step is not null; step = step.Next)
            step.Run(vm, f, s);
        Unsafe.As<ReturnEnding>(ending).Eval(vm, f, s, out result);
    }
}
