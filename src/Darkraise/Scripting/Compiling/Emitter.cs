using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting.Compiling;

/// <summary>
/// Builds a function's instruction stream: operands, jump labels, the operand stack's depth (to size the frame) and the
/// source position of each instruction.
/// </summary>
internal sealed class Emitter
{
    private readonly List<int> _code = [];
    private readonly List<int> _positionPcs = [];
    private readonly List<int> _positionOffsets = [];
    private int _position = -1;

    public int Depth { get; set; }

    public int MaxDepth { get; private set; }

    public int Pc => _code.Count;

    public sealed class Label
    {
        public int Target = -1;
        public int Depth = -1;

        // The jumps to it, most often one.
        private int _patch = -1;
        private List<int>? _more;

        public void Patch(int at)
        {
            if (_patch < 0)
                _patch = at;
            else
                (_more ??= []).Add(at);
        }

        public void Point(List<int> code)
        {
            if (_patch >= 0)
                code[_patch] = Target;
            foreach (int at in _more ?? [])
                code[at] = Target;
        }
    }

    // The source offset of the instructions that follow.
    public void At(int offset)
    {
        if (offset == _position)
            return;
        _position = offset;
        if (_positionPcs.Count > 0 && _positionPcs[^1] == _code.Count)
        {
            _positionOffsets[^1] = offset;
            return;
        }
        _positionPcs.Add(_code.Count);
        _positionOffsets.Add(offset);
    }

    public void Emit(OpCode op, int stackDelta)
    {
        _code.Add((int)op);
        Adjust(stackDelta);
    }

    public void Emit(OpCode op, int stackDelta, int a)
    {
        _code.Add((int)op);
        _code.Add(a);
        Adjust(stackDelta);
    }

    public void Emit(OpCode op, int stackDelta, int a, int b)
    {
        _code.Add((int)op);
        _code.Add(a);
        _code.Add(b);
        Adjust(stackDelta);
    }

    public void Emit(OpCode op, int stackDelta, int a, int b, int c)
    {
        _code.Add((int)op);
        _code.Add(a);
        _code.Add(b);
        _code.Add(c);
        Adjust(stackDelta);
    }

    // A jump instruction whose first operand is the label; the depth after the instruction is the label's.
    public void Jump(OpCode op, int stackDelta, Label label, int jumpDepthDelta = 0, params ReadOnlySpan<int> more)
    {
        _code.Add((int)op);
        label.Patch(_code.Count);
        _code.Add(label.Target);
        foreach (int operand in more)
            _code.Add(operand);
        int jumpDepth = Depth + jumpDepthDelta;
        if (label.Depth < 0)
            label.Depth = jumpDepth;
        Adjust(stackDelta);
    }

    public void Mark(Label label)
    {
        label.Target = _code.Count;
        label.Point(_code);
        if (label.Depth >= 0)
            Depth = label.Depth;
        else
            label.Depth = Depth;
    }

    // Takes out a value that is pushed and stored, by a jump to what follows.
    public void Skip(int pc, OpCode push, OpCode store)
    {
        if ((OpCode)_code[pc] != push || (OpCode)_code[pc + 1] != store)
            throw new InvalidOperationException($"No {push} and {store} at {pc}.");
        _code[pc] = (int)OpCode.Jump;
        _code[pc + 1] = pc + 3;
        _code[pc + 2] = (int)OpCode.Nop;
    }

    public void Clear()
    {
        _code.Clear();
        _positionPcs.Clear();
        _positionOffsets.Clear();
        _position = -1;
        Depth = MaxDepth = 0;
    }

    public int[] ToCode() => [.. _code];

    public int[] PositionPcs => [.. _positionPcs];

    public int[] PositionOffsets => [.. _positionOffsets];

    // About what an instruction takes with its operands and its position.
    private const int InstructionBytes = 24;

    private void Adjust(int delta)
    {
        Heap.Step();
        Heap.Allocate(InstructionBytes);
        Depth += delta;
        if (Depth > MaxDepth)
            MaxDepth = Depth;
    }
}
