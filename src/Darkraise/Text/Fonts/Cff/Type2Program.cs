// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/cff/charstring.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Cff;

// Runs the Type 2 charstring of one glyph. Hints are read only to find where they end. A program of CFF version 2 gives
// no width, ends with its data, calculates nothing and may blend its operands for the instance's location.
internal sealed class Type2Program
{
    private const int MaxOperands = 48;
    private const int MaxOperandsOfVersion2 = 513;
    private const int TransientValues = 32;

    private readonly CffFont _font;
    private readonly CffFontPart _part;
    private readonly GlyphWork _work;
    private readonly OutlineBuffer? _outline;
    private readonly bool _isAccentPart;
    private readonly ReadOnlyMemory<float> _scales;
    private readonly double[] _operands;
    private int _count;
    private double[]? _transient;
    private bool _pastWidth;
    private double? _width;
    private int _stems;
    private double _x;
    private double _y;
    private bool _isOpen;
    private int _variationList;
    private bool _hasVariationList;

    private Type2Program(
        CffFont font,
        int glyphId,
        ReadOnlyMemory<float> scales,
        GlyphWork work,
        OutlineBuffer? outline,
        bool isAccentPart = false,
        double x = 0,
        double y = 0
    )
    {
        _font = font;
        _part = font.PartOf(glyphId);
        _work = work;
        _outline = outline;
        _isAccentPart = isAccentPart;
        _scales = scales;
        _operands = new double[font.IsVersion2 ? MaxOperandsOfVersion2 : MaxOperands];
        _pastWidth = font.IsVersion2;
        _variationList = _part.Private.VariationList;
        (_x, _y) = (x, y);
    }

    public static void Draw(CffFont font, int glyphId, ReadOnlyMemory<float> scales, GlyphWork work, OutlineBuffer outline) =>
        new Type2Program(font, glyphId, scales, work, outline).Run(font.CharStrings[glyphId]);

    // Runs only as far as the width, which the first operator that takes the whole stack finds below its operands.
    public static double ReadWidth(CffFont font, int glyphId, GlyphWork work)
    {
        var program = new Type2Program(font, glyphId, default, work, outline: null);
        program.Run(font.CharStrings[glyphId]);
        CffPrivateDict dict = program._part.Private;
        return program._width is { } difference ? dict.NominalWidth + difference : dict.DefaultWidth;
    }

    private void Run(ReadOnlyMemory<byte> program)
    {
        bool hasEnded = Run(program.Span, 0);
        if (_font.IsVersion2)
        {
            CloseContour();
        }
        else if (!hasEnded)
        {
            throw new MalformedFileException("Its program stops without ending the glyph.");
        }
    }

    // True once the glyph has ended, which a subroutine may do too.
    private bool Run(ReadOnlySpan<byte> program, int depth)
    {
        var reader = new FontReader(program, "charstring");
        while (reader.Remaining > 0)
        {
            _work.Charge(1);
            int first = reader.ReadByte();
            switch (first)
            {
                case Operator.ShortInteger:
                    Push(reader.ReadInt16());
                    break;
                case >= 32 and <= 246:
                    Push(first - 139);
                    break;
                case >= 247 and <= 250:
                    Push(((first - 247) * 256) + reader.ReadByte() + 108);
                    break;
                case >= 251 and <= 254:
                    Push(((251 - first) * 256) - reader.ReadByte() - 108);
                    break;
                case Operator.Fixed:
                    Push(reader.ReadInt32() / 65_536.0);
                    break;
                case Operator.CallSubr:
                    if (Call(_part.Subroutines, depth))
                    {
                        return true;
                    }

                    break;
                case Operator.CallGSubr:
                    if (Call(_font.GlobalSubroutines, depth))
                    {
                        return true;
                    }

                    break;
                case Operator.Return when !_font.IsVersion2:
                    return false;
                case Operator.EndChar when !_font.IsVersion2:
                    End();
                    return true;
                case Operator.HStem or Operator.VStem or Operator.HStemHm or Operator.VStemHm:
                    CountStems();
                    break;
                case Operator.HintMask or Operator.CntrMask:
                    // The last vertical stems may come without their operator.
                    CountStems();
                    reader.Skip((_stems + 7) / 8);
                    break;
                case Operator.Escape:
                    RunEscape(reader.ReadByte());
                    break;
                case Operator.VsIndex when _font.IsVersion2:
                    SelectVariations();
                    break;
                case Operator.Blend when _font.IsVersion2:
                    Blend();
                    break;
                default:
                    RunPath(first);
                    break;
            }

            if (_outline is null && _pastWidth)
            {
                return true;
            }
        }

        return false;
    }

    private bool Call(CffIndex subroutines, int depth)
    {
        if (depth == _work.Limits.MaxSubroutineDepth)
        {
            throw new ImageLimitExceededException(
                $"The glyph nests subroutines more than {_work.Limits.MaxSubroutineDepth} levels deep."
            );
        }

        int bias = subroutines.Count switch
        {
            < 1_240 => 107,
            < 33_900 => 1_131,
            _ => 32_768,
        };
        return Run(subroutines[PopInteger() + bias].Span, depth + 1);
    }

    private void RunPath(int operation)
    {
        ReadOnlySpan<double> args = _operands.AsSpan(0, _count);
        _count = 0;
        switch (operation)
        {
            case Operator.RMoveTo:
                args = AfterWidth(args, 2);
                Move(args[0], args[1]);
                break;
            case Operator.HMoveTo:
                args = AfterWidth(args, 1);
                Move(args[0], 0);
                break;
            case Operator.VMoveTo:
                args = AfterWidth(args, 1);
                Move(0, args[0]);
                break;
            case Operator.RLineTo:
                Require(args.Length % 2 == 0);
                Lines(args);
                break;
            case Operator.HLineTo or Operator.VLineTo:
                bool isHorizontal = operation == Operator.HLineTo;
                foreach (double step in args)
                {
                    Line(isHorizontal ? step : 0, isHorizontal ? 0 : step);
                    isHorizontal = !isHorizontal;
                }

                break;
            case Operator.RRCurveTo:
                Require(args.Length % 6 == 0);
                Curves(args);
                break;
            case Operator.RCurveLine:
                Require(args.Length >= 8 && args.Length % 6 == 2);
                Curves(args[..^2]);
                Lines(args[^2..]);
                break;
            case Operator.RLineCurve:
                Require(args.Length >= 8 && args.Length % 2 == 0);
                Lines(args[..^6]);
                Curves(args[^6..]);
                break;
            case Operator.VVCurveTo or Operator.HHCurveTo:
                FlatCurves(args, isHorizontal: operation == Operator.HHCurveTo);
                break;
            case Operator.VHCurveTo or Operator.HVCurveTo:
                AlternatingCurves(args, isHorizontal: operation == Operator.HVCurveTo);
                break;
            default:
                throw new MalformedFileException($"Its program holds the reserved operator {operation}.");
        }
    }

    private void RunEscape(int operation)
    {
        if (_font.IsVersion2 && operation is < EscapeOperator.HFlex or > EscapeOperator.Flex1)
        {
            throw new MalformedFileException($"Its program holds the operator 12 {operation}, which CFF2 does not have.");
        }

        switch (operation)
        {
            case EscapeOperator.DotSection:
                // An obsolete hint.
                _count = 0;
                break;
            case EscapeOperator.And:
                (double left, double right) = PopPair();
                Push(left != 0 && right != 0);
                break;
            case EscapeOperator.Or:
                (left, right) = PopPair();
                Push(left != 0 || right != 0);
                break;
            case EscapeOperator.Not:
                Push(Pop() == 0);
                break;
            case EscapeOperator.Abs:
                Push(Math.Abs(Pop()));
                break;
            case EscapeOperator.Add:
                (left, right) = PopPair();
                Push(left + right);
                break;
            case EscapeOperator.Sub:
                (left, right) = PopPair();
                Push(left - right);
                break;
            case EscapeOperator.Div:
                (left, right) = PopPair();
                Push(left / right);
                break;
            case EscapeOperator.Neg:
                Push(-Pop());
                break;
            case EscapeOperator.Eq:
                (left, right) = PopPair();
                Push(left == right);
                break;
            case EscapeOperator.Drop:
                Pop();
                break;
            case EscapeOperator.Put:
                int index = PopTransientIndex();
                double stored = Pop();
                (_transient ??= new double[TransientValues])[index] = stored;
                break;
            case EscapeOperator.Get:
                index = PopTransientIndex();
                Push(_transient is null ? 0 : _transient[index]);
                break;
            case EscapeOperator.IfElse:
                (double low, double high) = PopPair();
                (left, right) = PopPair();
                Push(low <= high ? left : right);
                break;
            case EscapeOperator.Random:
                // Any number above 0 and at most 1 will do, and a fixed one draws a glyph alike each time.
                Push(0.5);
                break;
            case EscapeOperator.Mul:
                (left, right) = PopPair();
                Push(left * right);
                break;
            case EscapeOperator.Sqrt:
                Push(Math.Sqrt(Pop()));
                break;
            case EscapeOperator.Dup:
                double top = Pop();
                Push(top);
                Push(top);
                break;
            case EscapeOperator.Exch:
                (left, right) = PopPair();
                Push(right);
                Push(left);
                break;
            case EscapeOperator.Index:
                // A negative index asks for the topmost one.
                index = Math.Max(PopInteger(), 0);
                Require(index < _count);
                Push(_operands[_count - 1 - index]);
                break;
            case EscapeOperator.Roll:
                Roll();
                break;
            case >= EscapeOperator.HFlex and <= EscapeOperator.Flex1:
                ReadOnlySpan<double> args = _operands.AsSpan(0, _count);
                _count = 0;
                Flex(operation, args);
                break;
            default:
                throw new MalformedFileException($"Its program holds the reserved operator 12 {operation}.");
        }
    }

    private void CountStems()
    {
        TakeWidth(_count % 2 == 1);
        _stems += _count / 2;
        _count = 0;
    }

    // The operands of an operator that takes `count` of them, without the width that may come first.
    private ReadOnlySpan<double> AfterWidth(ReadOnlySpan<double> args, int count)
    {
        Require(args.Length == count || (args.Length == count + 1 && !_font.IsVersion2));
        TakeWidth(args.Length > count);
        return args[^count..];
    }

    private void TakeWidth(bool isPresent)
    {
        if (!_pastWidth && isPresent)
        {
            _width = _operands[0];
        }

        _pastWidth = true;
    }

    private void End()
    {
        int own = _count is 1 or 5 && !_pastWidth ? _count - 1 : _count;
        TakeWidth(own < _count);
        CloseContour();
        if (own == 4 && _outline is not null)
        {
            DrawAccented(_operands.AsSpan(_count - 4, 4));
        }
    }

    // An old way to write an accented letter: where the accent lies, then the letter and the accent as codes of the
    // Standard Encoding.
    private void DrawAccented(ReadOnlySpan<double> args)
    {
        if (_isAccentPart)
        {
            throw new MalformedFileException("It is built from a glyph that is itself built from an accent and a letter.");
        }

        int letter = _font.FindStandardGlyph(args[2]);
        int accent = _font.FindStandardGlyph(args[3]);
        new Type2Program(_font, letter, default, _work, _outline, isAccentPart: true).Run(_font.CharStrings[letter]);
        new Type2Program(_font, accent, default, _work, _outline, isAccentPart: true, args[0], args[1]).Run(
            _font.CharStrings[accent]
        );
    }

    private void Move(double x, double y)
    {
        CloseContour();
        _isOpen = true;
        (_x, _y) = (_x + x, _y + y);
        _outline?.MoveTo(_x, _y);
    }

    private void CloseContour()
    {
        if (_isOpen)
        {
            _outline?.Close();
        }

        _isOpen = false;
    }

    private void Lines(ReadOnlySpan<double> args)
    {
        for (; args.Length > 0; args = args[2..])
        {
            Line(args[0], args[1]);
        }
    }

    private void Curves(ReadOnlySpan<double> args)
    {
        for (; args.Length > 0; args = args[6..])
        {
            Curve(args[0], args[1], args[2], args[3], args[4], args[5]);
        }
    }

    // Curves that start and end along one axis; only the first may start off it.
    private void FlatCurves(ReadOnlySpan<double> args, bool isHorizontal)
    {
        Require(args.Length % 4 <= 1);
        double across = args.Length % 4 == 1 ? args[0] : 0;
        for (args = args[(args.Length % 4)..]; args.Length > 0; args = args[4..])
        {
            if (isHorizontal)
            {
                Curve(args[0], across, args[1], args[2], args[3], 0);
            }
            else
            {
                Curve(across, args[0], args[1], args[2], 0, args[3]);
            }

            across = 0;
        }
    }

    // Curves that start along one axis and end along the other, by turns; only the last may end off it.
    private void AlternatingCurves(ReadOnlySpan<double> args, bool isHorizontal)
    {
        Require(args.Length >= 4 && args.Length % 4 <= 1);
        for (; args.Length >= 4; args = args[4..])
        {
            double across = args.Length == 5 ? args[4] : 0;
            if (isHorizontal)
            {
                Curve(args[0], 0, args[1], args[2], across, args[3]);
            }
            else
            {
                Curve(0, args[0], args[1], args[2], args[3], across);
            }

            isHorizontal = !isHorizontal;
        }
    }

    private void Flex(int operation, ReadOnlySpan<double> args)
    {
        switch (operation)
        {
            case EscapeOperator.HFlex:
                Require(args.Length == 7);
                Curve(args[0], 0, args[1], args[2], args[3], 0);
                Curve(args[4], 0, args[5], -args[2], args[6], 0);
                break;
            case EscapeOperator.Flex:
                // The last operand says when to draw the flex as a line, which only rendering can tell.
                Require(args.Length == 13);
                Curves(args[..12]);
                break;
            case EscapeOperator.HFlex1:
                Require(args.Length == 9);
                Curve(args[0], args[1], args[2], args[3], args[4], 0);
                Curve(args[5], 0, args[6], args[7], args[8], -(args[1] + args[3] + args[7]));
                break;
            default:
                Require(args.Length == 11);
                double x = args[0] + args[2] + args[4] + args[6] + args[8];
                double y = args[1] + args[3] + args[5] + args[7] + args[9];
                bool isWide = Math.Abs(x) > Math.Abs(y);
                Curves(args[..6]);
                Curve(args[6], args[7], args[8], args[9], isWide ? args[10] : -x, isWide ? -y : args[10]);
                break;
        }
    }

    private void Line(double x, double y)
    {
        RequireContour();
        (_x, _y) = (_x + x, _y + y);
        _outline?.LineTo(_x, _y);
    }

    private void Curve(double x1, double y1, double x2, double y2, double x3, double y3)
    {
        RequireContour();
        (x1, y1) = (_x + x1, _y + y1);
        (x2, y2) = (x1 + x2, y1 + y2);
        (_x, _y) = (x2 + x3, y2 + y3);
        _outline?.CubicTo(x1, y1, x2, y2, _x, _y);
    }

    private void RequireContour()
    {
        if (!_isOpen)
        {
            throw new MalformedFileException("Its program draws before it moves to a first point.");
        }
    }

    // The list to blend with, which a program may name once, before its first blend.
    private void SelectVariations()
    {
        Require(_count == 1 && !_hasVariationList);
        _variationList = PopInteger();
        _hasVariationList = true;
    }

    // Replaces values and the deltas of each, all of the first value's before the second's, by the values at the location.
    private void Blend()
    {
        _hasVariationList = true;
        int values = PopInteger();
        if (_font.Variations?.GetRegionCount(_variationList) is not { } regions)
        {
            throw new MalformedFileException($"Its program blends with the list {_variationList}, which the font does not hold.");
        }

        Require(values >= 0 && values * (regions + 1L) <= _count);
        int deltas = values * regions;
        _work.Charge(values + deltas);
        Span<double> operands = _operands.AsSpan(_count - values - deltas, values + deltas);
        for (int i = 0; i < values; i++)
        {
            operands[i] += _font.Variations.GetDelta(
                _variationList,
                operands.Slice(values + (i * regions), regions),
                _scales.Span
            );
        }

        _count -= deltas;
    }

    // Turns the topmost values round, towards the top for a positive count of places.
    private void Roll()
    {
        int places = PopInteger();
        int length = PopInteger();
        Require(length >= 0 && length <= _count);
        if (length == 0)
        {
            return;
        }

        _work.Charge(length);
        Span<double> values = _operands.AsSpan(_count - length, length);
        places = ((places % length) + length) % length;
        values.Reverse();
        values[..places].Reverse();
        values[places..].Reverse();
    }

    private void Push(bool value) => Push(value ? 1 : 0);

    private void Push(double value)
    {
        if (_count == _operands.Length || !double.IsFinite(value))
        {
            throw new MalformedFileException(
                _count == _operands.Length
                    ? $"Its program stacks more than {_operands.Length} operands."
                    : "Its program calculates a number that does not exist."
            );
        }

        _operands[_count++] = value;
    }

    private double Pop()
    {
        Require(_count > 0);
        return _operands[--_count];
    }

    private (double First, double Second) PopPair()
    {
        double second = Pop();
        return (Pop(), second);
    }

    // Kept within 16 bits, the range of the format's own integers.
    private int PopInteger() => (int)Math.Clamp(Pop(), short.MinValue, ushort.MaxValue);

    private int PopTransientIndex()
    {
        int index = PopInteger();
        Require(index is >= 0 and < TransientValues);
        return index;
    }

    private static void Require(bool holds)
    {
        if (!holds)
        {
            throw new MalformedFileException("Its program gives an operator the wrong operands.");
        }
    }

    private static class Operator
    {
        public const int HStem = 1;
        public const int VStem = 3;
        public const int VMoveTo = 4;
        public const int RLineTo = 5;
        public const int HLineTo = 6;
        public const int VLineTo = 7;
        public const int RRCurveTo = 8;
        public const int CallSubr = 10;
        public const int Return = 11;
        public const int Escape = 12;
        public const int EndChar = 14;
        public const int VsIndex = 15;
        public const int Blend = 16;
        public const int HStemHm = 18;
        public const int HintMask = 19;
        public const int CntrMask = 20;
        public const int RMoveTo = 21;
        public const int HMoveTo = 22;
        public const int VStemHm = 23;
        public const int RCurveLine = 24;
        public const int RLineCurve = 25;
        public const int VVCurveTo = 26;
        public const int HHCurveTo = 27;
        public const int ShortInteger = 28;
        public const int CallGSubr = 29;
        public const int VHCurveTo = 30;
        public const int HVCurveTo = 31;
        public const int Fixed = 255;
    }

    // The second byte of a two-byte operator.
    private static class EscapeOperator
    {
        public const int DotSection = 0;
        public const int And = 3;
        public const int Or = 4;
        public const int Not = 5;
        public const int Abs = 9;
        public const int Add = 10;
        public const int Sub = 11;
        public const int Div = 12;
        public const int Neg = 14;
        public const int Eq = 15;
        public const int Drop = 18;
        public const int Put = 20;
        public const int Get = 21;
        public const int IfElse = 22;
        public const int Random = 23;
        public const int Mul = 24;
        public const int Sqrt = 26;
        public const int Dup = 27;
        public const int Exch = 28;
        public const int Index = 29;
        public const int Roll = 30;
        public const int HFlex = 34;
        public const int Flex = 35;
        public const int HFlex1 = 36;
        public const int Flex1 = 37;
    }
}
