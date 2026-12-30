// Origin: https://gitlab.freedesktop.org/freetype/freetype/-/blob/VER-2-15-0/src/truetype/ttinterp.c
// Version: FreeType 2.15.0, ported to C#.
// Licence: FreeType Project License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Fonts.TrueType.Hinting;

// Jumps, conditions, and the functions and instructions a font defines for itself.
internal sealed partial class HintInterpreter
{
    private readonly Dictionary<int, Definition> _functions = [];
    private readonly Dictionary<int, Definition> _instructions = [];
    private readonly CallRecord[] _calls = new CallRecord[MaxCalls];
    private int _callCount;
    private byte[] _glyphCode = [];
    private int _glyphCodeSize;

    // The code after a definition's opcode; End is where its last instruction stands.
    private sealed record Definition(HintRange Range, int Start, int End);

    private record struct CallRecord(Definition Definition, HintRange CallerRange, int CallerPosition, int Left);

    private void GoTo(HintRange range, int position)
    {
        (_code, _codeSize) = range switch
        {
            HintRange.Font => (_programs.Font, _programs.Font.Length),
            HintRange.ControlValues => (_programs.ControlValueProgram, _programs.ControlValueProgram.Length),
            _ => (_glyphCode, _glyphCodeSize),
        };
        if (position > _codeSize)
        {
            Fail();
            return;
        }

        _range = range;
        _position = position;
        _length = 0;
    }

    private void Jump(int distance)
    {
        long target = (long)_position + distance;
        if (
            (distance == 0 && _args == 0)
            || target is < 0 or > int.MaxValue
            || (_callCount > 0 && target > _calls[_callCount - 1].Definition.End)
        )
        {
            Fail();
            return;
        }

        _position = (int)target;
        _length = 0;
        if (distance < 0 && ++_backwardJumps > _maxLoops)
        {
            Fail();
        }
    }

    // Steps over one instruction without running it.
    private bool Skip()
    {
        _work.Charge(1);
        _position += _length;
        if (_position < _codeSize)
        {
            _opcode = _code[_position];
            _length = _opcode switch
            {
                0x40 or 0x41 => _position + 1 < _codeSize ? 2 + ((_opcode - 0x3F) * _code[_position + 1]) : 0,
                >= 0xB0 and <= 0xB7 => _opcode - 0xB0 + 2,
                >= 0xB8 and <= 0xBF => (2 * (_opcode - 0xB8)) + 3,
                _ => 1,
            };
            if (_length > 0)
            {
                return true;
            }
        }

        Fail();
        return false;
    }

    private void SkipIf()
    {
        for (int depth = 1; Skip(); )
        {
            if (_opcode == 0x58)
            {
                depth++;
            }
            else if ((_opcode == 0x1B && depth == 1) || (_opcode == 0x59 && --depth == 0))
            {
                return;
            }
        }
    }

    private void SkipElse()
    {
        for (int depth = 1; Skip(); )
        {
            if (_opcode == 0x58)
            {
                depth++;
            }
            else if (_opcode == 0x59 && --depth == 0)
            {
                return;
            }
        }
    }

    private void Define(Dictionary<int, Definition> definitions, int number, int last, int most)
    {
        bool isTooMany = !definitions.ContainsKey(number) && definitions.Count >= most;
        if (_program == HintRange.Glyph || isTooMany || number < 0 || number > last)
        {
            Fail();
            return;
        }

        int start = _position + 1;
        while (Skip())
        {
            if (_opcode is 0x2C or 0x89)
            {
                Fail();
                return;
            }

            if (_opcode == 0x2D)
            {
                definitions[number] = new Definition(_range, start, _position);
                return;
            }
        }
    }

    private void Call(int number, int count, bool isLoop)
    {
        if (!_functions.TryGetValue(number, out Definition? function) || _callCount >= MaxCalls)
        {
            Fail();
            return;
        }

        if (count <= 0)
        {
            return;
        }

        Enter(function, count);
        if (isLoop)
        {
            _loops += count;
            if (_loops > _maxLoops)
            {
                Fail();
            }
        }
    }

    // An opcode with no meaning of its own runs what the font defined for it.
    private void CallInstruction()
    {
        if (!_instructions.TryGetValue(_opcode, out Definition? instruction) || _callCount >= MaxCalls)
        {
            Fail();
            return;
        }

        Enter(instruction, 1);
    }

    private void Enter(Definition definition, int count)
    {
        _calls[_callCount++] = new CallRecord(definition, _range, _position + 1, count);
        GoTo(definition.Range, definition.Start);
    }

    private void Return()
    {
        if (_callCount == 0)
        {
            Fail();
            return;
        }

        ref CallRecord call = ref _calls[_callCount - 1];
        if (--call.Left > 0)
        {
            _position = call.Definition.Start;
            _length = 0;
            return;
        }

        _callCount--;
        GoTo(call.CallerRange, call.CallerPosition);
    }
}
