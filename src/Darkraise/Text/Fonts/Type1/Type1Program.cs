// Origin: https://github.com/fonttools/fonttools/blob/4.69.1/Lib/fontTools/misc/psCharStrings.py
// Version: fontTools 4.69.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Fonts.Type1;

// Runs the Type 1 charstring of one glyph. Hints are read past.
internal sealed class Type1Program
{
    private const int MaxOperands = 48;
    private const int FlexPoints = 7;

    private readonly Type1Font _font;
    private readonly GlyphWork _work;
    private readonly OutlineBuffer? _outline;
    private readonly bool _isAccentPart;

    // Where the glyph is drawn, kept apart from the point because some programs set the point itself.
    private readonly double _offsetX;
    private readonly double _offsetY;

    private readonly double[] _operands = new double[MaxOperands];
    private int _count;

    // What was passed to PostScript and can be popped again, the next one to pop last.
    private readonly double[] _passed = new double[MaxOperands];
    private int _passedCount;

    private readonly (double X, double Y)[] _flex = new (double, double)[FlexPoints];
    private int _flexCount;
    private bool _isFlex;

    private bool _hasMetrics;
    private double _advance;
    private double _bearing;
    private double _x;
    private double _y;
    private bool _isOpen;

    private Type1Program(
        Type1Font font,
        GlyphWork work,
        OutlineBuffer? outline,
        bool isAccentPart = false,
        double offsetX = 0,
        double offsetY = 0
    )
    {
        _font = font;
        _work = work;
        _outline = outline;
        _isAccentPart = isAccentPart;
        (_offsetX, _offsetY) = (offsetX, offsetY);
    }

    public static void Draw(Type1Font font, int glyphId, GlyphWork work, OutlineBuffer outline) =>
        new Type1Program(font, work, outline).Draw(glyphId);

    // Runs only as far as the operator that states them; a program without one has none.
    public static GlyphMetrics ReadMetrics(Type1Font font, int glyphId, GlyphWork work)
    {
        var program = new Type1Program(font, work, null);
        program.Run(font.Programs[glyphId].Span, 0);
        (float advance, float bearing) = ((float)program._advance, (float)program._bearing);
        return float.IsFinite(advance) && float.IsFinite(bearing) ? new GlyphMetrics(advance, bearing) : default;
    }

    // A program that stops without endchar ends its glyph too, as other interpreters let it.
    private void Draw(int glyphId)
    {
        Run(_font.Programs[glyphId].Span, 0);
        CloseContour();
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
                case >= 32 and <= 246:
                    Push(first - 139);
                    break;
                case >= 247 and <= 250:
                    Push(((first - 247) * 256) + reader.ReadByte() + 108);
                    break;
                case >= 251 and <= 254:
                    Push(((251 - first) * 256) - reader.ReadByte() - 108);
                    break;
                case Operator.Integer:
                    Push(reader.ReadInt32());
                    break;
                case Operator.CallSubr:
                    if (Call(depth))
                    {
                        return true;
                    }

                    break;
                case Operator.Return:
                    return false;
                case Operator.EndChar:
                    return true;
                case Operator.Escape:
                    int second = reader.ReadByte();
                    RunEscape(second);
                    if (second == EscapeOperator.Seac)
                    {
                        return true;
                    }

                    break;
                default:
                    RunPath(first);
                    break;
            }

            if (_outline is null && _hasMetrics)
            {
                return true;
            }
        }

        return false;
    }

    private bool Call(int depth)
    {
        if (depth == _work.Limits.MaxSubroutineDepth)
        {
            throw new LimitExceededException(
                $"The glyph nests subroutines more than {_work.Limits.MaxSubroutineDepth} levels deep."
            );
        }

        int number = PopInteger();
        return _font.Subroutines.TryGetValue(number, out ReadOnlyMemory<byte> subroutine)
            ? Run(subroutine.Span, depth + 1)
            : throw new MalformedFileException($"Its program calls the subroutine {number}, which the font does not hold.");
    }

    private void RunPath(int operation)
    {
        ReadOnlySpan<double> args;
        switch (operation)
        {
            case Operator.HStem or Operator.VStem or Operator.Obsolete:
                _count = 0;
                break;
            case Operator.HSbw:
                args = Take(2);
                SetMetrics(args[0], 0, args[1]);
                break;
            case Operator.RMoveTo:
                args = Take(2);
                Move(args[0], args[1]);
                break;
            case Operator.HMoveTo:
                Move(Take(1)[0], 0);
                break;
            case Operator.VMoveTo:
                Move(0, Take(1)[0]);
                break;
            case Operator.RLineTo:
                args = Take(2);
                Line(args[0], args[1]);
                break;
            case Operator.HLineTo:
                Line(Take(1)[0], 0);
                break;
            case Operator.VLineTo:
                Line(0, Take(1)[0]);
                break;
            case Operator.RRCurveTo:
                args = Take(6);
                Curve(args[0], args[1], args[2], args[3], args[4], args[5]);
                break;
            case Operator.VHCurveTo:
                args = Take(4);
                Curve(0, args[0], args[1], args[2], args[3], 0);
                break;
            case Operator.HVCurveTo:
                args = Take(4);
                Curve(args[0], 0, args[1], args[2], 0, args[3]);
                break;
            case Operator.ClosePath:
                _count = 0;
                CloseContour();
                break;
            default:
                throw new MalformedFileException($"Its program holds the reserved operator {operation}.");
        }
    }

    private void RunEscape(int operation)
    {
        ReadOnlySpan<double> args;
        switch (operation)
        {
            case EscapeOperator.DotSection or EscapeOperator.VStem3 or EscapeOperator.HStem3:
                _count = 0;
                break;
            case EscapeOperator.Seac:
                DrawAccented(Take(5));
                break;
            case EscapeOperator.Sbw:
                // The last operand is the advance of vertical text, which no font table of a Type1 font repeats.
                args = Take(4);
                SetMetrics(args[0], args[1], args[2]);
                break;
            case EscapeOperator.Div:
                double divisor = Pop();
                Push(Pop() / divisor);
                break;
            case EscapeOperator.CallOtherSubr:
                CallPostScript();
                break;
            case EscapeOperator.Pop:
                Require(_passedCount > 0);
                Push(_passed[--_passedCount]);
                break;
            case EscapeOperator.SetCurrentPoint:
                args = Take(2);
                (_x, _y) = (args[0], args[1]);
                break;
            default:
                throw new MalformedFileException($"Its program holds the reserved operator 12 {operation}.");
        }
    }

    // A call of one of the font's PostScript procedures (OtherSubrs). Every font has the same first four: 0 to 2 draw a
    // flex, and 3 gives back the number of the subroutine with the next hints. Any other gives back what it was passed.
    private void CallPostScript()
    {
        int procedure = PopInteger();
        int count = PopInteger();
        Require(count >= 0 && count <= _count);
        for (_passedCount = 0; _passedCount < count; _passedCount++)
        {
            _passed[_passedCount] = Pop();
        }

        switch (procedure, count)
        {
            case (0, 3):
                EndFlex();
                // The height below which to draw a line is for rendering; the end point stays to be popped.
                _passedCount--;
                break;
            case (1, 0):
                OpenContour();
                _isFlex = true;
                _flexCount = 0;
                break;
            case (2, 0):
                Require(_isFlex && _flexCount < FlexPoints);
                _flex[_flexCount++] = (_x, _y);
                break;
        }
    }

    // Two shallow curves. The first point is only the one the next is measured from.
    private void EndFlex()
    {
        Require(_isFlex && _flexCount == FlexPoints);
        if (!_isOpen)
        {
            throw new MalformedFileException("Its program closes a contour inside a flex.");
        }

        _isFlex = false;
        for (int i = 1; i < FlexPoints; i += 3)
        {
            ((double x1, double y1), (double x2, double y2), (double x3, double y3)) = (_flex[i], _flex[i + 1], _flex[i + 2]);
            SendCurve(x1, y1, x2, y2, x3, y3);
        }
    }

    private void SetMetrics(double bearingX, double bearingY, double advance)
    {
        (_x, _y) = (bearingX, bearingY);
        (_bearing, _advance) = (bearingX, advance);
        _hasMetrics = true;
    }

    // An accented letter: the accent's side bearing, where its origin lies before that is taken off, then the letter and
    // the accent as codes of the Standard Encoding.
    private void DrawAccented(ReadOnlySpan<double> args)
    {
        if (_outline is null)
        {
            return;
        }

        if (_isAccentPart)
        {
            throw new MalformedFileException("It is built from a glyph that is itself built from an accent and a letter.");
        }

        int letter = _font.FindStandardGlyph(args[3]);
        int accent = _font.FindStandardGlyph(args[4]);
        CloseContour();
        new Type1Program(_font, _work, _outline, isAccentPart: true).Draw(letter);
        new Type1Program(_font, _work, _outline, isAccentPart: true, args[1] + _bearing - args[0], args[2]).Draw(accent);
    }

    private void Move(double x, double y)
    {
        (_x, _y) = (_x + x, _y + y);

        // The points of a flex are written as moves.
        if (!_isFlex)
        {
            CloseContour();
            OpenContour();
        }
    }

    private void Line(double x, double y)
    {
        OpenContour();
        (_x, _y) = (_x + x, _y + y);
        _outline?.LineTo(_x + _offsetX, _y + _offsetY);
    }

    private void Curve(double x1, double y1, double x2, double y2, double x3, double y3)
    {
        OpenContour();
        (x1, y1) = (_x + x1, _y + y1);
        (x2, y2) = (x1 + x2, y1 + y2);
        (_x, _y) = (x2 + x3, y2 + y3);
        SendCurve(x1, y1, x2, y2, _x, _y);
    }

    private void SendCurve(double x1, double y1, double x2, double y2, double x3, double y3) =>
        _outline?.CubicTo(x1 + _offsetX, y1 + _offsetY, x2 + _offsetX, y2 + _offsetY, x3 + _offsetX, y3 + _offsetY);

    // A program may draw on after it closed a contour; the next one then starts at the point it reached.
    private void OpenContour()
    {
        if (!_isOpen)
        {
            _outline?.MoveTo(_x + _offsetX, _y + _offsetY);
        }

        _isOpen = true;
    }

    private void CloseContour()
    {
        if (_isOpen)
        {
            _outline?.Close();
        }

        _isOpen = false;
    }

    // The last operands; the operators that take some clear the rest.
    private ReadOnlySpan<double> Take(int count)
    {
        Require(_count >= count);
        ReadOnlySpan<double> args = _operands.AsSpan(_count - count, count);
        _count = 0;
        return args;
    }

    private void Push(double value)
    {
        if (_count == MaxOperands || !double.IsFinite(value))
        {
            throw new MalformedFileException(
                _count == MaxOperands
                    ? $"Its program stacks more than {MaxOperands} operands."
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

    private int PopInteger() => (int)Math.Clamp(Pop(), int.MinValue, int.MaxValue);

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
        public const int ClosePath = 9;
        public const int CallSubr = 10;
        public const int Return = 11;
        public const int Escape = 12;
        public const int HSbw = 13;
        public const int EndChar = 14;

        // Left out of the published format, yet in some old fonts, which do without its effect.
        public const int Obsolete = 15;
        public const int RMoveTo = 21;
        public const int HMoveTo = 22;
        public const int VHCurveTo = 30;
        public const int HVCurveTo = 31;
        public const int Integer = 255;
    }

    // The second byte of a two-byte operator.
    private static class EscapeOperator
    {
        public const int DotSection = 0;
        public const int VStem3 = 1;
        public const int HStem3 = 2;
        public const int Seac = 6;
        public const int Sbw = 7;
        public const int Div = 12;
        public const int CallOtherSubr = 16;
        public const int Pop = 17;
        public const int SetCurrentPoint = 33;
    }
}
