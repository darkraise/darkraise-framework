// Origin: https://github.com/typst/subsetter
// Version: subsetter 0.2.6, ported to C#; what differs is in the README of Darkraise.Text.Fonts.
// Licence: MIT or Apache-2.0, taken under MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts.Cff;

namespace Darkraise.Text.Fonts.Subsetting;

// Copies a glyph's program with its subroutines put in, hints and all.
internal sealed class Type2Inliner
{
    private const int HStem = 1;
    private const int VStem = 3;
    private const int CallSubr = 10;
    private const int Return = 11;
    private const int Escape = 12;
    private const int EndChar = 14;
    private const int HStemHm = 18;
    private const int HintMask = 19;
    private const int CntrMask = 20;
    private const int VStemHm = 23;
    private const int ShortInteger = 28;
    private const int CallGSubr = 29;
    private const int Fixed = 255;
    private const int HFlex = 34;
    private const int Flex1 = 37;

    private readonly CffFont _font;
    private readonly CffIndex _local;
    private readonly GlyphWork _work;
    private readonly SubsetWriter _target;

    // Where each number waiting for its operator was written, and what it is.
    private readonly List<(int Place, double Value)> _operands = [];
    private int _stems;

    private Type2Inliner(CffFont font, int glyphId, GlyphWork work, SubsetWriter target)
    {
        _font = font;
        _local = font.PartOf(glyphId).Subroutines;
        _work = work;
        _target = target;
    }

    private enum Outcome
    {
        Returned,
        Ended,
        NotCopied,
    }

    // False for a program that calculates, or that is built of two other glyphs.
    public static bool TryInline(CffFont font, int glyphId, GlyphWork work, SubsetWriter target)
    {
        var inliner = new Type2Inliner(font, glyphId, work, target);
        Outcome outcome = inliner.Copy(font.CharStrings[glyphId].Span, 0);
        if (outcome == Outcome.Returned)
            target.WriteByte(EndChar);
        return outcome != Outcome.NotCopied;
    }

    private Outcome Copy(ReadOnlySpan<byte> program, int depth)
    {
        if (depth > _work.Limits.MaxSubroutineDepth)
        {
            throw new LimitExceededException(
                $"The glyph nests subroutines more than {_work.Limits.MaxSubroutineDepth} levels deep."
            );
        }

        _work.Charge(1);
        var reader = new FontReader(program, "glyph program");
        while (reader.Remaining > 0)
        {
            _work.Charge(1);
            int start = reader.Position;
            int code = reader.ReadByte();
            if (code is ShortInteger or >= 32)
            {
                _operands.Add((_target.Length, ReadNumber(code, ref reader)));
                _target.Write(program[start..reader.Position]);
                continue;
            }

            switch (code)
            {
                case Return:
                    return Outcome.Returned;
                case CallSubr or CallGSubr:
                    Outcome outcome = Call(code == CallSubr ? _local : _font.GlobalSubroutines, depth);
                    if (outcome != Outcome.Returned)
                        return outcome;
                    continue;
                case HStem or VStem or HStemHm or VStemHm:
                    _stems += _operands.Count / 2;
                    break;
                case HintMask or CntrMask:
                    // The stems before the first mask may leave out their operator.
                    _stems += _operands.Count / 2;
                    reader.Skip((_stems + 7) / 8);
                    break;
                case EndChar when _operands.Count >= 4:
                    return Outcome.NotCopied;
                case EndChar:
                    _target.WriteByte(EndChar);
                    return Outcome.Ended;
                case Escape when reader.ReadByte() is not (>= HFlex and <= Flex1):
                    return Outcome.NotCopied;
            }

            _operands.Clear();
            _target.Write(program[start..reader.Position]);
        }

        return Outcome.Returned;
    }

    private Outcome Call(CffIndex subroutines, int depth)
    {
        if (_operands.Count == 0)
            throw new MalformedFileException("The program calls a subroutine without saying which.");
        (int place, double number) = _operands[^1];
        // The number goes, and nothing was written after it.
        _operands.RemoveAt(_operands.Count - 1);
        _target.Truncate(place);
        int bias = subroutines.Count switch
        {
            < 1_240 => 107,
            < 33_900 => 1_131,
            _ => 32_768,
        };
        return Copy(subroutines[(int)number + bias].Span, depth + 1);
    }

    private static double ReadNumber(int code, ref FontReader reader) =>
        code switch
        {
            ShortInteger => reader.ReadInt16(),
            <= 246 => code - 139,
            <= 250 => ((code - 247) * 256) + reader.ReadByte() + 108,
            < Fixed => ((251 - code) * 256) - reader.ReadByte() - 108,
            _ => reader.ReadInt32() / 65536.0,
        };
}
