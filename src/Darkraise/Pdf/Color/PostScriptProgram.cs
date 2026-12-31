// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_psengine.cpp, cpdf_psfunc.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Globalization;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Color;

/// <summary>The program of a function. It has no loops, so a call takes no more steps than it has words.</summary>
internal sealed class PostScriptProgram
{
    private const int MaxDepth = 128;
    private const int BytesPerStep = 16;

    private static readonly Dictionary<string, Operator>.AlternateLookup<ReadOnlySpan<char>> Operators =
        Enum.GetValues<Operator>()
            .Where(value => value > Operator.Procedure)
            .ToDictionary(value => value.ToString().ToLowerInvariant())
            .GetAlternateLookup<ReadOnlySpan<char>>();

    // Every procedure stands before its operator, so running one is a matter of what is jumped over: a procedure's step
    // holds where it ends, and what stands after it decides whether it runs.
    private readonly List<Step> _steps = [];

    private PostScriptProgram() { }

    private enum Operator : byte
    {
        Constant,
        Procedure,
        If,
        IfElse,
        Abs,
        Add,
        And,
        Atan,
        Bitshift,
        Ceiling,
        Copy,
        Cos,
        Cvi,
        Cvr,
        Div,
        Dup,
        Eq,
        Exch,
        Exp,
        Floor,
        Ge,
        Gt,
        Idiv,
        Index,
        Le,
        Ln,
        Log,
        Lt,
        Mod,
        Mul,
        Ne,
        Neg,
        Not,
        Or,
        Pop,
        Roll,
        Round,
        Sin,
        Sqrt,
        Sub,
        Truncate,
        Xor,
    }

    internal int Length => _steps.Count;

    /// <summary>Reads a program; null when its braces do not match.</summary>
    internal static PostScriptProgram? Read(ReadOnlySpan<byte> source, PdfWork work)
    {
        var program = new PostScriptProgram();
        var words = new Words(source);
        if (words.Next() is not [(byte)'{'])
            return null;
        var open = new Stack<int>();
        while (true)
        {
            ReadOnlySpan<byte> word = words.Next();
            if (word.IsEmpty)
                return null;
            work.Charge(BytesPerStep);
            if (word is [(byte)'{'])
            {
                if (open.Count == MaxDepth)
                    return null;
                open.Push(program._steps.Count);
                program._steps.Add(new Step(Operator.Procedure, 0, 0));
            }
            else if (word is [(byte)'}'])
            {
                if (!open.TryPop(out int start))
                    return program;
                program._steps[start] = new Step(Operator.Procedure, 0, program._steps.Count);
            }
            else
            {
                program._steps.Add(ReadStep(word));
            }
        }
    }

    /// <summary>Runs the program.</summary>
    /// <returns>Whether it leaves as many numbers as were asked for.</returns>
    internal bool Run(ReadOnlySpan<float> inputs, Span<float> outputs)
    {
        var stack = new Numbers(stackalloc float[Numbers.Room]);
        foreach (float input in inputs)
            stack.Push(input);
        Run(0, _steps.Count, ref stack);
        if (stack.Count < outputs.Length)
            return false;
        for (int i = outputs.Length - 1; i >= 0; i--)
            outputs[i] = stack.Pop();
        return true;
    }

    private static Step ReadStep(ReadOnlySpan<byte> word)
    {
        Span<char> text = stackalloc char[Math.Min(word.Length, 32)];
        System.Text.Encoding.Latin1.GetChars(word[..text.Length], text);
        switch (text)
        {
            case "true":
                return new Step(Operator.Constant, 1);
            case "false":
                return new Step(Operator.Constant, 0);
        }

        if (word.Length <= text.Length && Operators.TryGetValue(text, out Operator name))
            return new Step(name);

        // A word that is unknown is a number, and 0 when it is not one.
        return new Step(
            Operator.Constant,
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ? value : 0
        );
    }

    private void Run(int from, int to, ref Numbers stack)
    {
        // The last two procedures that were jumped over, with nothing after them yet.
        int before = -1,
            last = -1;
        for (int i = from; i < to; i++)
        {
            Step step = _steps[i];
            if (step.Operator == Operator.Procedure)
            {
                (before, last) = (last, i);
                i = step.End - 1;
                continue;
            }

            if (step.Operator is Operator.If or Operator.IfElse)
            {
                if (last < 0 || (step.Operator == Operator.IfElse && before < 0))
                    return;
                bool isTrue = stack.PopInteger() != 0;
                int chosen = step.Operator == Operator.If ? (isTrue ? last : -1) : (isTrue ? before : last);
                if (chosen >= 0)
                    Run(chosen + 1, _steps[chosen].End, ref stack);
            }
            else
            {
                Do(step, ref stack);
            }

            before = last = -1;
        }
    }

    private static void Do(Step step, ref Numbers stack)
    {
        switch (step.Operator)
        {
            case Operator.Constant:
                stack.Push(step.Value);
                break;
            case Operator.Pop:
                stack.Pop();
                break;
            case Operator.Cvr:
                break;
            case Operator.Dup:
                float top = stack.Pop();
                stack.Push(top);
                stack.Push(top);
                break;
            case Operator.Exch:
                float second = stack.Pop(),
                    first = stack.Pop();
                stack.Push(second);
                stack.Push(first);
                break;
            case Operator.Copy:
                stack.Copy(stack.PopInteger());
                break;
            case Operator.Index:
                stack.Repeat(stack.PopInteger());
                break;
            case Operator.Roll:
                int by = stack.PopInteger();
                stack.Roll(stack.PopInteger(), by);
                break;
            case Operator.And or Operator.Or or Operator.Xor or Operator.Idiv or Operator.Mod or Operator.Bitshift:
                int right = stack.PopInteger(),
                    left = stack.PopInteger();
                stack.Push(Calculate(step.Operator, left, right));
                break;
            case Operator.Not:
                stack.Push(stack.PopInteger() == 0 ? 1 : 0);
                break;
            case Operator.Cvi or Operator.Truncate:
                stack.Push(stack.PopInteger());
                break;
            case >= Operator.Abs and var name when IsOfOne(name):
                stack.Push(Calculate(name, stack.Pop()));
                break;
            default:
                float b = stack.Pop(),
                    a = stack.Pop();
                stack.Push(Calculate(step.Operator, a, b));
                break;
        }
    }

    private static bool IsOfOne(Operator name) =>
        name
            is Operator.Abs
                or Operator.Neg
                or Operator.Ceiling
                or Operator.Floor
                or Operator.Round
                or Operator.Sqrt
                or Operator.Sin
                or Operator.Cos
                or Operator.Ln
                or Operator.Log;

    private static float Calculate(Operator name, float value) =>
        name switch
        {
            Operator.Abs => MathF.Abs(value),
            Operator.Neg => -value,
            Operator.Ceiling => MathF.Ceiling(value),
            Operator.Floor => MathF.Floor(value),
            Operator.Round => float.IsNaN(value) ? 0 : MathF.Floor(value + 0.5f),
            Operator.Sqrt => MathF.Sqrt(value),
            Operator.Sin => MathF.Sin(value * MathF.PI / 180),
            Operator.Cos => MathF.Cos(value * MathF.PI / 180),
            Operator.Ln => MathF.Log(value),
            _ => MathF.Log10(value),
        };

    private static float Calculate(Operator name, float a, float b)
    {
        switch (name)
        {
            case Operator.Add:
                return a + b;
            case Operator.Sub:
                return a - b;
            case Operator.Mul:
                return a * b;
            case Operator.Div:
                return b == 0 ? 0 : a / b;
            case Operator.Exp:
                return MathF.Pow(a, b);
            case Operator.Atan:
                float degrees = (float)(MathF.Atan2(a, b) * 180.0 / MathF.PI);
                return degrees < 0 ? degrees + 360 : degrees;
        }

        bool holds = name switch
        {
            Operator.Eq => a == b,
            Operator.Ne => a != b,
            Operator.Gt => a > b,
            Operator.Ge => a >= b,
            Operator.Lt => a < b,
            _ => a <= b,
        };
        return holds ? 1 : 0;
    }

    // What an int cannot hold is 0.
    private static int Calculate(Operator name, int a, int b)
    {
        switch (name)
        {
            case Operator.And:
                return a & b;
            case Operator.Or:
                return a | b;
            case Operator.Xor:
                return a ^ b;
            case Operator.Idiv:
                return b == 0 || (a == int.MinValue && b == -1) ? 0 : a / b;
            case Operator.Mod:
                return b is 0 or -1 ? 0 : a % b;
        }

        if (b <= 0)
            return b <= -32 ? 0 : a >> -b;
        return b < 31 && a >= 0 && (long)a << b <= int.MaxValue ? a << b : 0;
    }

    // End: where a procedure ends.
    private readonly record struct Step(Operator Operator, float Value = 0, int End = 0);

    private ref struct Numbers(Span<float> room)
    {
        internal const int Room = 100;

        private readonly Span<float> _room = room;

        internal int Count { get; private set; }

        internal void Push(float value)
        {
            if (Count < Room)
                _room[Count++] = value;
        }

        internal float Pop() => Count > 0 ? _room[--Count] : 0;

        // What is not a number is 0, and what an int cannot hold is the nearest it can.
        internal int PopInteger() => (int)Pop();

        internal void Copy(int count)
        {
            if (count < 0 || count > Count || Count + count > Room)
                return;
            _room.Slice(Count - count, count).CopyTo(_room[Count..]);
            Count += count;
        }

        internal void Repeat(int below)
        {
            if (below >= 0 && below < Count)
                Push(_room[Count - below - 1]);
        }

        internal readonly void Roll(int count, int by)
        {
            if (count <= 0 || count > Count)
                return;
            by %= count;
            if (by < 0)
                by += count;
            // Turning a part around thrice moves its end to its beginning.
            Span<float> part = _room.Slice(Count - count, count);
            part.Reverse();
            part[..by].Reverse();
            part[by..].Reverse();
        }
    }

    // The words of the program: braces, and what stands between blanks and them.
    private ref struct Words(ReadOnlySpan<byte> source)
    {
        private ReadOnlySpan<byte> _rest = source;

        internal ReadOnlySpan<byte> Next()
        {
            while (!_rest.IsEmpty && (PdfReader.IsBlank(_rest[0]) || _rest[0] == '%'))
            {
                int skipped = 1;
                if (_rest[0] == '%')
                    skipped = _rest.IndexOfAny((byte)'\r', (byte)'\n') is var end and >= 0 ? end : _rest.Length;
                _rest = _rest[skipped..];
            }

            int length = _rest.IsEmpty ? 0 : 1;
            while (length > 0 && length < _rest.Length && PdfReader.IsRegular(_rest[0]) && PdfReader.IsRegular(_rest[length]))
                length++;
            ReadOnlySpan<byte> word = _rest[..length];
            _rest = _rest[length..];
            return word;
        }
    }
}
