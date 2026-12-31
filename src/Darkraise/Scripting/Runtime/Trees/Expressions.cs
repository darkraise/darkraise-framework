using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Scripting.Compiling;

namespace Darkraise.Scripting.Runtime.Trees;

/// <summary>
/// A part of a hot function's code that gives a value. Its result is written last, so it may take the place of something
/// it reads, and what may throw or run other code sets the frame's place in the code first.
/// </summary>
internal abstract class Expr
{
    // Whether it mostly gives numbers, which Number hands over without storing them.
    public virtual bool GivesNumber => false;

    // Whether giving it may run a script's code: a getter, or the conversion of an object.
    public virtual bool RunsScript => true;

    // Whether the heap walk finds the value anyway, in the frame, or it is none that takes memory. Any other is the
    // evaluating node's alone, which has the interpreter hold it while something that runs a script's code is evaluated.
    public virtual bool IsSeen => false;

    // Whether one of the values is not seen while a later one is evaluated.
    public static bool HidesAny(ReadOnlySpan<Expr> values)
    {
        bool hidden = false;
        foreach (Expr value in values)
        {
            if (hidden && value.RunsScript)
                return true;
            hidden |= !value.IsSeen;
        }
        return false;
    }

    public abstract void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result);

    // The value when it is a number. Any other is left in the interpreter's Other, and the result is a NaN: only
    // Interpreter.IsOther tells it from a number that is NaN, and the caller asks before anything else runs.
    public virtual double Number(Interpreter vm, Frame f, JsValue[] s)
    {
        Eval(vm, f, s, out JsValue value);
        return vm.NumberOf(value);
    }

    public virtual bool Test(Interpreter vm, Frame f, JsValue[] s)
    {
        Eval(vm, f, s, out JsValue value);
        return Operations.ToBoolean(value);
    }
}

/// <summary>An operand as a type of its own, so that a node reads a slot or a constant without a virtual call.</summary>
internal interface IOperand
{
    // The value where it is, or put into `place`.
    ref JsValue Get(Interpreter vm, Frame f, JsValue[] s, ref JsValue place);

    double Number(Interpreter vm, Frame f, JsValue[] s);

    // Whether it is a node, whose value is not seen and which may run a script's code.
    static abstract bool IsNode { get; }
}

internal readonly struct SlotOperand(int slot) : IOperand
{
    public static bool IsNode => false;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref JsValue Get(Interpreter vm, Frame f, JsValue[] s, ref JsValue place) => ref s[slot];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public double Number(Interpreter vm, Frame f, JsValue[] s) => vm.NumberOf(s[slot]);
}

internal readonly struct NumberOperand(double value) : IOperand
{
    public static bool IsNode => false;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref JsValue Get(Interpreter vm, Frame f, JsValue[] s, ref JsValue place)
    {
        place = value;
        return ref place;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public double Number(Interpreter vm, Frame f, JsValue[] s) => value;
}

internal readonly struct NodeOperand(Expr node) : IOperand
{
    public static bool IsNode => true;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref JsValue Get(Interpreter vm, Frame f, JsValue[] s, ref JsValue place)
    {
        node.Eval(vm, f, s, out place);
        return ref place;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public double Number(Interpreter vm, Frame f, JsValue[] s) => node.Number(vm, f, s);
}

internal sealed class ConstantExpr(JsValue value) : Expr
{
    public JsValue Value => value;

    public override bool RunsScript => false;

    public override bool IsSeen => true;

    public override bool GivesNumber => value.Tag == JsTag.Number;

    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result) => JsValue.Copy(value, out result);
}

/// <summary>A register, or a place of the operand stack.</summary>
internal sealed class SlotExpr(int slot) : Expr
{
    public int Slot => slot;

    public override bool RunsScript => false;

    public override bool IsSeen => true;

    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result) => JsValue.Copy(s[slot], out result);

    public override double Number(Interpreter vm, Frame f, JsValue[] s) => vm.NumberOf(s[slot]);

    public override bool Test(Interpreter vm, Frame f, JsValue[] s) => Operations.ToBoolean(s[slot]);
}

internal sealed class CheckedSlotExpr(FunctionTemplate t, int slot, int key, int pc) : Expr
{
    public override bool RunsScript => false;

    public override bool IsSeen => true;

    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result)
    {
        ref JsValue value = ref s[slot];
        if (value.IsEmpty)
            throw Interpreter.DeadZone(f, t, key, pc);
        JsValue.Copy(value, out result);
    }
}

/// <summary>A captured binding; a key of -1 is one that needs no dead-zone check.</summary>
internal sealed class CapturedExpr(FunctionTemplate t, int hops, int slot, int key, int pc) : Expr
{
    public override bool RunsScript => false;

    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result)
    {
        ref JsValue value = ref Interpreter.EnvironmentAt(f, hops).Slots[slot];
        if (key >= 0 && value.IsEmpty)
            throw Interpreter.DeadZone(f, t, key, pc);
        JsValue.Copy(value, out result);
    }

    public override double Number(Interpreter vm, Frame f, JsValue[] s)
    {
        ref JsValue value = ref Interpreter.EnvironmentAt(f, hops).Slots[slot];
        if (key >= 0 && value.IsEmpty)
            throw Interpreter.DeadZone(f, t, key, pc);
        return vm.NumberOf(value);
    }
}

internal sealed class ImportExpr(FunctionTemplate t, int import, int key, int pc) : Expr
{
    public override bool RunsScript => false;

    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result)
    {
        f.Pc = pc;
        t.Source.Imports!.Load(import, t, key, out result);
    }
}

internal sealed class GlobalExpr(FunctionTemplate t, int key, int pc) : Expr
{
    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result)
    {
        f.Pc = pc;
        vm.LoadGlobal(t, key, out result);
    }
}

internal sealed class ThisExpr : Expr
{
    public override bool RunsScript => false;

    public override bool IsSeen => true;

    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result) => result = f.This;
}

internal sealed class NamedExpr<TObject>(FunctionTemplate t, TObject target, int key, int pc) : Expr
    where TObject : struct, IOperand
{
    private readonly bool _isLength = t.Keys[key].Reference is "length";

    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result)
    {
        JsValue place = default;
        ref JsValue from = ref target.Get(vm, f, s, ref place);
        if (from.Tag == JsTag.Object && !_isLength)
        {
            ref JsValue found = ref from.AsObject.FindData(ref t.Keys[key], ref t.KeySites[key]);
            if (!Unsafe.IsNullRef(ref found))
            {
                JsValue.Copy(found, out result);
                return;
            }
        }
        f.Pc = pc;
        result = vm.GetNamedOf(t, key, from);
    }

    public override double Number(Interpreter vm, Frame f, JsValue[] s)
    {
        JsValue place = default;
        ref JsValue from = ref target.Get(vm, f, s, ref place);
        if (from.Tag == JsTag.Object)
        {
            if (_isLength)
            {
                if (from.Ref is JsArray array)
                    return array.Length;
            }
            else
            {
                ref JsValue found = ref from.AsObject.FindData(ref t.Keys[key], ref t.KeySites[key]);
                if (!Unsafe.IsNullRef(ref found))
                    return vm.NumberOf(found);
            }
        }
        f.Pc = pc;
        return vm.NumberOf(vm.GetNamedOf(t, key, from));
    }
}

internal sealed class ElementExpr<TObject, TKey>(TObject target, TKey key, int pc) : Expr
    where TObject : struct, IOperand
    where TKey : struct, IOperand
{
    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result)
    {
        JsValue place = default;
        ref JsValue from = ref target.Get(vm, f, s, ref place);
        double number;
        if (TObject.IsNode && TKey.IsNode)
        {
            vm.Hold(from);
            number = key.Number(vm, f, s);
            vm.Release();
        }
        else
            number = key.Number(vm, f, s);
        if (!vm.IsOther(number))
        {
            if (from.Ref is JsArray array)
            {
                ref JsValue element = ref array.FindDense(number);
                if (!Unsafe.IsNullRef(ref element))
                {
                    JsValue.Copy(element, out result);
                    return;
                }
            }
            f.Pc = pc;
            vm.ReadElement(out result, from, number);
            return;
        }
        JsValue name = vm.TakeOther();
        f.Pc = pc;
        int held = name.Tag == JsTag.Object ? vm.HoldConverted(from, name) : -1;
        vm.ReadElement(out result, from, name);
        if (held >= 0)
            vm.ReleaseTo(held);
    }

    public override double Number(Interpreter vm, Frame f, JsValue[] s)
    {
        JsValue place = default;
        ref JsValue from = ref target.Get(vm, f, s, ref place);
        JsValue name;
        double index;
        if (TObject.IsNode && TKey.IsNode)
        {
            vm.Hold(from);
            index = key.Number(vm, f, s);
            vm.Release();
        }
        else
            index = key.Number(vm, f, s);
        if (!vm.IsOther(index))
        {
            if (from.Ref is JsArray array)
            {
                ref JsValue element = ref array.FindDense(index);
                if (!Unsafe.IsNullRef(ref element))
                    return vm.NumberOf(element);
            }
            name = index;
        }
        else
            name = vm.TakeOther();
        f.Pc = pc;
        int held = name.Tag == JsTag.Object ? vm.HoldConverted(from, name) : -1;
        vm.ReadElement(out JsValue value, from, name);
        if (held >= 0)
            vm.ReleaseTo(held);
        return vm.NumberOf(value);
    }
}

internal sealed class AddExpr<TLeft, TRight>(TLeft left, TRight right, int pc) : Expr
    where TLeft : struct, IOperand
    where TRight : struct, IOperand
{
    public override bool GivesNumber => true;

    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result)
    {
        double number = Number(vm, f, s);
        if (vm.IsOther(number))
            result = vm.TakeOther();
        else
            JsValue.Write(out result, number);
    }

    public override double Number(Interpreter vm, Frame f, JsValue[] s)
    {
        double x = left.Number(vm, f, s);
        if (vm.IsOther(x))
            return AfterLeft(vm, f, s);
        double y = right.Number(vm, f, s);
        return vm.IsOther(y) ? Slow(vm, f, x, vm.TakeOther()) : x + y;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private double AfterLeft(Interpreter vm, Frame f, JsValue[] s)
    {
        JsValue a = vm.TakeOther();
        JsValue place = default;
        if (!TRight.IsNode)
            return Slow(vm, f, a, right.Get(vm, f, s, ref place));
        vm.Hold(a);
        right.Get(vm, f, s, ref place);
        vm.Release();
        return Slow(vm, f, a, place);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private double Slow(Interpreter vm, Frame f, JsValue a, JsValue b)
    {
        f.Pc = pc;
        int held = vm.HoldConverted(a, b);
        vm.AddSlow(out JsValue sum, a, b);
        vm.ReleaseTo(held);
        return vm.NumberOf(sum);
    }
}

internal interface IArithmetic
{
    static abstract OpCode Code { get; }

    static abstract double Apply(double x, double y);
}

internal sealed class ArithmeticExpr<TOperator, TLeft, TRight>(TLeft left, TRight right, int pc) : Expr
    where TOperator : struct, IArithmetic
    where TLeft : struct, IOperand
    where TRight : struct, IOperand
{
    public override bool GivesNumber => true;

    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result)
    {
        double number = Number(vm, f, s);
        if (vm.IsOther(number))
            result = vm.TakeOther();
        else
            JsValue.Write(out result, number);
    }

    public override double Number(Interpreter vm, Frame f, JsValue[] s)
    {
        double x = left.Number(vm, f, s);
        if (vm.IsOther(x))
            return AfterLeft(vm, f, s);
        double y = right.Number(vm, f, s);
        return vm.IsOther(y) ? Slow(vm, f, x, vm.TakeOther()) : TOperator.Apply(x, y);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private double AfterLeft(Interpreter vm, Frame f, JsValue[] s)
    {
        JsValue a = vm.TakeOther();
        JsValue place = default;
        if (!TRight.IsNode)
            return Slow(vm, f, a, right.Get(vm, f, s, ref place));
        vm.Hold(a);
        right.Get(vm, f, s, ref place);
        vm.Release();
        return Slow(vm, f, a, place);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private double Slow(Interpreter vm, Frame f, JsValue a, JsValue b)
    {
        f.Pc = pc;
        int held = vm.HoldConverted(a, b);
        vm.Arithmetic(TOperator.Code, a, b, out JsValue result);
        vm.ReleaseTo(held);
        return vm.NumberOf(result);
    }
}

internal interface IComparison
{
    static abstract OpCode Code { get; }

    static abstract bool Holds(double x, double y);
}

internal sealed class ComparisonExpr<TOperator, TLeft, TRight>(TLeft left, TRight right, int pc) : Expr
    where TOperator : struct, IComparison
    where TLeft : struct, IOperand
    where TRight : struct, IOperand
{
    public override bool IsSeen => true;

    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result) =>
        JsValue.Write(out result, Test(vm, f, s));

    public override bool Test(Interpreter vm, Frame f, JsValue[] s)
    {
        double x = left.Number(vm, f, s);
        if (vm.IsOther(x))
            return AfterLeft(vm, f, s);
        double y = right.Number(vm, f, s);
        return vm.IsOther(y) ? Slow(vm, f, x, vm.TakeOther()) : TOperator.Holds(x, y);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool AfterLeft(Interpreter vm, Frame f, JsValue[] s)
    {
        JsValue a = vm.TakeOther();
        JsValue place = default;
        if (!TRight.IsNode)
            return Slow(vm, f, a, right.Get(vm, f, s, ref place));
        vm.Hold(a);
        right.Get(vm, f, s, ref place);
        vm.Release();
        return Slow(vm, f, a, place);
    }

    private bool Slow(Interpreter vm, Frame f, JsValue a, JsValue b)
    {
        f.Pc = pc;
        int held = vm.HoldConverted(a, b);
        bool holds = vm.Compare(a, b, TOperator.Code);
        vm.ReleaseTo(held);
        return holds;
    }
}

internal sealed class StrictEqualityExpr<TLeft, TRight>(TLeft left, TRight right, bool equal) : Expr
    where TLeft : struct, IOperand
    where TRight : struct, IOperand
{
    public override bool IsSeen => true;

    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result) =>
        JsValue.Write(out result, Test(vm, f, s));

    public override bool Test(Interpreter vm, Frame f, JsValue[] s)
    {
        JsValue a = default;
        JsValue b = default;
        ref JsValue x = ref left.Get(vm, f, s, ref a);
        if (!TLeft.IsNode || !TRight.IsNode)
            return Operations.StrictEquals(x, right.Get(vm, f, s, ref b)) == equal;
        vm.Hold(x);
        right.Get(vm, f, s, ref b);
        vm.Release();
        return Operations.StrictEquals(x, b) == equal;
    }
}

internal sealed class LooseEqualityExpr(Expr left, Expr right, bool equal, int pc) : Expr
{
    public override bool IsSeen => true;

    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result) =>
        JsValue.Write(out result, Test(vm, f, s));

    public override bool Test(Interpreter vm, Frame f, JsValue[] s)
    {
        left.Eval(vm, f, s, out JsValue a);
        vm.Hold(a);
        right.Eval(vm, f, s, out JsValue b);
        vm.Release();
        f.Pc = pc;
        int held = vm.HoldConverted(a, b);
        bool equals = Operations.LooseEquals(vm.Realm, a, b);
        vm.ReleaseTo(held);
        return equals == equal;
    }
}

/// <summary>An object literal's plain properties: with distinct names, the object is made with all of them at once.</summary>
internal sealed class ObjectExpr(FunctionTemplate t, int pc) : Expr
{
    private readonly List<Expr> _values = [];
    private readonly List<int> _keys = [];
    private bool _holds;

    // The realm's own Object.prototype keeps it, and counts it.
    private ObjectLayout? _layout;

    public bool TryAdd(int key, Expr value)
    {
        if (_keys.Count == ObjectLayout.MaxCount || !ObjectLayout.Takes(t.Keys[key]) || _keys.Contains(key))
            return false;
        _keys.Add(key);
        _values.Add(value);
        _holds = HidesAny(CollectionsMarshal.AsSpan(_values));
        return true;
    }

    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result)
    {
        JsObject prototype = vm.Realm.ObjectPrototype;
        f.Pc = pc;
        int count = _values.Count;
        if (count == 0 || (_layout ??= FindLayout(prototype)) is not { } layout)
        {
            result = Fill(vm, f, s, JsObject.Create(prototype)).AsValue();
            return;
        }
        Heap.Allocate(Heap.HeaderBytes + (long)count * Heap.ValueBytes);
        var values = new JsValue[count];
        var made = new JsObject(prototype, layout, values);
        if (_holds)
            vm.Hold(made.AsValue());
        for (int i = 0; i < values.Length; i++)
            _values[i].Eval(vm, f, s, out values[i]);
        if (_holds)
            vm.Release();
        result = made.AsValue();
    }

    private JsObject Fill(Interpreter vm, Frame f, JsValue[] s, JsObject made)
    {
        vm.Hold(made.AsValue());
        for (int i = 0; i < _values.Count; i++)
        {
            _values[i].Eval(vm, f, s, out JsValue value);
            made.Add(t.Keys[_keys[i]], value);
        }
        vm.Release();
        return made;
    }

    private ObjectLayout? FindLayout(JsObject prototype)
    {
        ObjectLayout? layout = prototype.EmptyLayout;
        foreach (int key in _keys)
            layout = layout?.With(t.Keys[key]);
        return layout;
    }
}

internal sealed class ArrayExpr(Expr[] elements, int pc) : Expr
{
    private readonly bool _holds = HidesAny(elements);

    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result)
    {
        f.Pc = pc;
        JsValue[] values = elements.Length == 0 ? [] : new JsValue[elements.Length];
        var made = new JsArray(vm.Realm.ArrayPrototype, values);
        if (_holds)
            vm.Hold(made.AsValue());
        for (int i = 0; i < elements.Length; i++)
            elements[i].Eval(vm, f, s, out values[i]);
        if (_holds)
            vm.Release();
        result = made.AsValue();
    }
}

internal sealed class NotExpr(Expr operand) : Expr
{
    public override bool IsSeen => true;

    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result) =>
        JsValue.Write(out result, !operand.Test(vm, f, s));

    public override bool Test(Interpreter vm, Frame f, JsValue[] s) => !operand.Test(vm, f, s);
}

internal sealed class ToNumberExpr(Expr operand, int pc) : Expr
{
    public override bool IsSeen => true;

    public override bool GivesNumber => true;

    // Its result always is a number.
    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result) =>
        JsValue.Write(out result, Number(vm, f, s));

    public override double Number(Interpreter vm, Frame f, JsValue[] s)
    {
        double number = operand.Number(vm, f, s);
        return vm.IsOther(number) ? vm.ConvertOther(f, pc) : number;
    }
}

/// <summary>A number or a BigInt, and one more or less: ++x, or x++ with a step of 0 for the old value.</summary>
internal sealed class StepExpr(Expr operand, int step, int pc) : Expr
{
    public override bool GivesNumber => true;

    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result)
    {
        double number = Number(vm, f, s);
        if (vm.IsOther(number))
            result = vm.TakeOther();
        else
            JsValue.Write(out result, number);
    }

    public override double Number(Interpreter vm, Frame f, JsValue[] s)
    {
        double number = operand.Number(vm, f, s);
        if (!vm.IsOther(number))
            return step == 0 ? number : number + step;
        f.Pc = pc;
        JsValue numeric = Operations.ToNumeric(vm.Realm, vm.TakeOther());
        return numeric.Tag == JsTag.Number ? numeric.Number + step
            : step == 0 ? vm.NumberOf(numeric)
            : vm.NumberOf(JsBigInt.From(numeric.AsBigInt + step));
    }
}

/// <summary>-x or ~x.</summary>
internal sealed class SignExpr(Expr operand, bool negates, int pc) : Expr
{
    public override bool GivesNumber => true;

    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result)
    {
        double number = Number(vm, f, s);
        if (vm.IsOther(number))
            result = vm.TakeOther();
        else
            JsValue.Write(out result, number);
    }

    public override double Number(Interpreter vm, Frame f, JsValue[] s)
    {
        double number = operand.Number(vm, f, s);
        if (vm.IsOther(number))
        {
            f.Pc = pc;
            return vm.NumberOf(Operations.Sign(Operations.ToNumeric(vm.Realm, vm.TakeOther()), negates));
        }
        return negates ? -number : ~Operations.ToInt32(number);
    }
}

internal sealed class ToTextExpr(Expr operand, int pc) : Expr
{
    public override void Eval(Interpreter vm, Frame f, JsValue[] s, out JsValue result)
    {
        operand.Eval(vm, f, s, out JsValue value);
        f.Pc = pc;
        result = value.Tag == JsTag.String ? value : Operations.ToStringValue(vm.Realm, value);
    }
}

internal readonly struct Subtraction : IArithmetic
{
    public static OpCode Code => OpCode.Subtract;

    public static double Apply(double x, double y) => x - y;
}

internal readonly struct Multiplication : IArithmetic
{
    public static OpCode Code => OpCode.Multiply;

    public static double Apply(double x, double y) => x * y;
}

internal readonly struct Division : IArithmetic
{
    public static OpCode Code => OpCode.Divide;

    public static double Apply(double x, double y) => x / y;
}

internal readonly struct Remaindering : IArithmetic
{
    public static OpCode Code => OpCode.Remainder;

    public static double Apply(double x, double y) => Operations.Remainder(x, y);
}

internal readonly struct LeftShift : IArithmetic
{
    public static OpCode Code => OpCode.ShiftLeft;

    public static double Apply(double x, double y) => Operations.ToInt32(x) << (Operations.ToInt32(y) & 31);
}

internal readonly struct RightShift : IArithmetic
{
    public static OpCode Code => OpCode.ShiftRight;

    public static double Apply(double x, double y) => Operations.ToInt32(x) >> (Operations.ToInt32(y) & 31);
}

internal readonly struct UnsignedRightShift : IArithmetic
{
    public static OpCode Code => OpCode.UnsignedShiftRight;

    public static double Apply(double x, double y) => (uint)Operations.ToInt32(x) >> (Operations.ToInt32(y) & 31);
}

internal readonly struct Conjunction : IArithmetic
{
    public static OpCode Code => OpCode.BitwiseAnd;

    public static double Apply(double x, double y) => Operations.ToInt32(x) & Operations.ToInt32(y);
}

internal readonly struct Disjunction : IArithmetic
{
    public static OpCode Code => OpCode.BitwiseOr;

    public static double Apply(double x, double y) => Operations.ToInt32(x) | Operations.ToInt32(y);
}

internal readonly struct ExclusiveDisjunction : IArithmetic
{
    public static OpCode Code => OpCode.BitwiseXor;

    public static double Apply(double x, double y) => Operations.ToInt32(x) ^ Operations.ToInt32(y);
}

internal readonly struct LessThan : IComparison
{
    public static OpCode Code => OpCode.Less;

    public static bool Holds(double x, double y) => x < y;
}

internal readonly struct GreaterThan : IComparison
{
    public static OpCode Code => OpCode.Greater;

    public static bool Holds(double x, double y) => x > y;
}

internal readonly struct AtMost : IComparison
{
    public static OpCode Code => OpCode.LessEqual;

    public static bool Holds(double x, double y) => x <= y;
}

internal readonly struct AtLeast : IComparison
{
    public static OpCode Code => OpCode.GreaterEqual;

    public static bool Holds(double x, double y) => x >= y;
}
