using System.Runtime.CompilerServices;
using Darkraise.Scripting.Compiling;
using Darkraise.Scripting.Runtime.Trees;

namespace Darkraise.Scripting.Runtime;

/// <summary>What runs hot functions: their blocks, on the same frames as the instructions they were made from.</summary>
internal sealed partial class Interpreter
{
    // Fewer calls and repeated loops than this do not repay the making of blocks.
    private const int HotFrom = 64;

    // The value an expression gave in place of a number, until its caller takes it.
    private JsValue _other;
    private bool _hasOther;

    // The frame the running blocks return from, and what it returned.
    private Frame? _entry;
    private JsValue _result;
    private bool _returned;

    internal Realm Realm => _realm;

    // Values that nodes keep while they evaluate others, for the heap walk.
    private JsValue[] _held = new JsValue[16];
    private int _heldCount;

    internal int HeldCount => _heldCount;

    internal void Hold(in JsValue value)
    {
        if (_heldCount == _held.Length)
            Array.Resize(ref _held, 2 * _heldCount);
        JsValue.Copy(value, out _held[_heldCount++]);
    }

    internal void Release(int count = 1) => ReleaseTo(_heldCount - count);

    internal void ReleaseTo(int count)
    {
        while (_heldCount > count)
            _held[--_heldCount] = default;
    }

    // Holds two operands when an object is among them, whose conversion runs a script's code. Gives what to release to.
    internal int HoldConverted(in JsValue a, in JsValue b)
    {
        int count = _heldCount;
        if (a.Tag == JsTag.Object || b.Tag == JsTag.Object)
        {
            Hold(a);
            Hold(b);
        }
        return count;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal double NumberOf(in JsValue value)
    {
        if (value.Tag == JsTag.Number)
            return value.Number;
        SetOther(value);
        return double.NaN;
    }

    internal void SetOther(in JsValue value)
    {
        _other = value;
        _hasOther = true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool IsOther(double number) => double.IsNaN(number) && _hasOther;

    internal JsValue TakeOther()
    {
        _hasOther = false;
        return _other;
    }

    internal double ConvertOther(Frame f, int pc)
    {
        f.Pc = pc;
        return Operations.ToNumber(_realm, TakeOther());
    }

    // Whether a function runs as blocks, counting one more use of one that does not yet.
    private static bool IsHot(FunctionTemplate t) => t.Tree is not null || (++t.Heat >= HotFrom && MakeTree(t));

    // What waits in the middle of its code stays with the interpreter.
    private static bool MakeTree(FunctionTemplate t)
    {
        t.Heat = 0;
        if (t.IsAsync || t.IsGenerator)
            return false;
        t.Tree = new FunctionTree(t);
        return true;
    }

    // Runs blocks from where the current frame is, until the entry frame returns (true), or the current frame is one the
    // interpreter runs.
    private bool RunBlocks(Frame entry, out JsValue result)
    {
        _entry = entry;
        Block? block = BlockAt(_current!);
        while (block is not null)
            block = block.Run(this, _current!);
        result = _result;
        bool returned = _returned;
        _returned = false;
        return returned;
    }

    private static Block? BlockAt(Frame f)
    {
        if (f.Template.Tree is not { } tree)
            return null;
        if (f.Pc == 0)
            return tree.Start.Block;
        return f.Next is { } next && next.Pc == f.Pc && next.Depth == f.Sp ? next.Block : tree.At(f.Pc, f.Sp);
    }

    internal void Charge(Frame f, int cost, int pc)
    {
        if ((_budget -= cost) > 0)
            return;
        f.Pc = pc;
        Check();
    }

    // Calls a function that is one block from another's block. One that throws leaves its frame to Unwind, as any other.
    internal void Compute(Frame caller, Frame callee, Block whole, out JsValue result)
    {
        if (callee.Caller != caller)
            callee.Caller = caller;
        _current = callee;
        whole.Compute(this, callee, out result);
        _frames--;
        _current = caller;
        EndFrame(callee, caller);
    }

    // Calls such a function from a built-in: it has no handler, so nothing here has to look for one.
    private JsValue CallWhole(Frame frame, Block whole)
    {
        Frame? saved = _current;
        int savedFrames = _frames - 1;
        int savedHeld = _heldCount;
        if (_agent.Reentry >= MaxNativeReentry || !NativeStack.Has(0))
        {
            _frames = savedFrames;
            throw JsException.Range("Maximum call stack size exceeded");
        }
        _agent.Reentry++;
        Interpreter outer = _agent.Running;
        if (outer != this)
            _agent.Enter(_realm);
        frame.Caller = saved;
        _current = frame;
        JsValue result = default;
        JsException? thrown = null;
        try
        {
            whole.Compute(this, frame, out result);
        }
        catch (JsException exception)
        {
            Place(exception, frame);
            thrown = exception;
        }
        finally
        {
            frame.Caller = null;
            if (_other.Ref is not null)
                _other = default;
            _current = saved;
            _frames = savedFrames;
            ReleaseTo(savedHeld);
            if (outer != this)
                _agent.Exit(outer);
            _agent.Reentry--;
        }
        // Not in the catch block, as in Run.
        if (thrown is not null)
            throw thrown;
        EndFrame(frame, saved);
        return result;
    }

    internal Block? EnterFrame(Frame caller, Frame callee)
    {
        if (callee.Caller != caller)
            callee.Caller = caller;
        _current = callee;
        return IsHot(callee.Template) ? BlockAt(callee) : null;
    }

    internal Block? LeaveFrame(Frame f, in JsValue value)
    {
        JsValue result = f.IsConstruct && !value.IsObject ? f.This : value;
        if (f == _entry)
        {
            _result = result;
            _returned = true;
            return null;
        }
        _frames--;
        Frame caller = f.Caller!;
        _current = caller;
        caller.Slots[caller.Sp++] = result;
        EndFrame(f, caller);
        return BlockAt(caller);
    }

    internal static JsException DeadZone(Frame f, FunctionTemplate t, int key, int pc)
    {
        f.Pc = pc;
        return Realm.DeadZone(t.Keys[key].Name);
    }

    internal JsValue GetNamedOf(FunctionTemplate t, int key, JsValue target)
    {
        GetNamed(t, key, ref target);
        return target;
    }
}
