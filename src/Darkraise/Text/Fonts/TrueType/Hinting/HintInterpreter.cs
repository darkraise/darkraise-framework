// Origin: https://gitlab.freedesktop.org/freetype/freetype/-/blob/VER-2-15-0/src/truetype/ttinterp.c
// Version: FreeType 2.15.0, ported to C#.
// Licence: FreeType Project License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO;

namespace Darkraise.Text.Fonts.TrueType.Hinting;

internal enum HintRange
{
    Font,
    ControlValues,
    Glyph,
}

// Runs a font's hinting programs at one size, by the rules of FreeType's interpreter version 40: a glyph moves up and down
// only, unless its font declares that it was made for ClearType. A damaged program stops where it is and keeps what it did.
internal sealed partial class HintInterpreter
{
    private const int MaxCalls = 32;
    private const int InterpreterVersion = 40;

    // The bits of `_compatibility`: that x stays as it is, and which axes IUP has settled. With all three nothing moves.
    private const int KeepsX = 4;
    private const int Settled = 7;

    // For each instruction how many values it takes off the stack, in the high half, and how many it puts back.
    // csharpier-ignore
    private static ReadOnlySpan<byte> StackEffects =>
    [
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x02, 0x02, 0x00, 0x50, // 00
        0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x00, 0x00, 0x10, 0x00, 0x10, 0x10, 0x10, 0x10, // 10
        0x12, 0x10, 0x00, 0x22, 0x01, 0x11, 0x10, 0x20, 0x00, 0x10, 0x20, 0x10, 0x10, 0x00, 0x10, 0x10, // 20
        0x00, 0x00, 0x00, 0x00, 0x10, 0x10, 0x10, 0x10, 0x10, 0x00, 0x20, 0x20, 0x00, 0x00, 0x20, 0x20, // 30
        0x00, 0x00, 0x20, 0x11, 0x20, 0x11, 0x11, 0x11, 0x20, 0x21, 0x21, 0x01, 0x01, 0x00, 0x00, 0x10, // 40
        0x21, 0x21, 0x21, 0x21, 0x21, 0x21, 0x11, 0x11, 0x10, 0x00, 0x21, 0x21, 0x11, 0x10, 0x10, 0x10, // 50
        0x21, 0x21, 0x21, 0x21, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, // 60
        0x20, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x20, 0x20, 0x00, 0x00, 0x00, 0x00, 0x10, 0x10, // 70
        0x00, 0x20, 0x20, 0x00, 0x00, 0x10, 0x20, 0x20, 0x11, 0x10, 0x33, 0x21, 0x21, 0x10, 0x20, 0x00, // 80
        0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, // 90
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, // A0
        0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, // B0
        0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, // C0
        0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, // D0
        0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, // E0
        0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, // F0
    ];

    private readonly HintPrograms _programs;
    private readonly int _pixelsPerEm;
    private readonly int _scale;

    private readonly int[] _stack;
    private readonly int _stackSize;

    // What the program of the control values left, and the copies a glyph writes to.
    private readonly int[] _preparedValues;
    private readonly int[] _preparedStorage;
    private readonly HintZone _preparedTwilight = new();
    private readonly HintZone _twilight = new();
    private int[] _values;
    private int[] _storage;
    private int[] _glyphValues = [];
    private int[] _glyphStorage = [];
    private HintState _prepared = HintState.Default;

    private GlyphWork _work;
    private HintState _state;
    private HintZone _glyph = new();
    private HintZone _zone0;
    private HintZone _zone1;
    private HintZone _zone2;
    private int _unitScale;
    private bool _isComposite;
    private int _compatibility;

    private HintRange _program;
    private HintRange _range;
    private byte[] _code = [];
    private int _codeSize;
    private int _position;
    private int _length;
    private byte _opcode;
    private int _top;
    private int _args;
    private int _newTop;
    private bool _hasFailed;
    private long _loops;
    private long _backwardJumps;
    private long _maxLoops;

    private HintInterpreter(HintPrograms programs, int pixelsPerEm, int scale, GlyphWork work)
    {
        _programs = programs;
        _pixelsPerEm = pixelsPerEm;
        _scale = scale;
        _unitScale = scale;
        _work = work;

        // Some fonts push more than they declare.
        _stackSize = programs.MaxStack + Math.Max(programs.MaxStack / 2, 128);
        _stack = AllocationHook.Allocate<int>(_stackSize);
        _preparedStorage = AllocationHook.Allocate<int>(programs.MaxStorage);
        _preparedValues = AllocationHook.Allocate<int>(programs.ControlValues.Length);
        _values = _preparedValues;
        _storage = _preparedStorage;
        _preparedTwilight.Reserve(programs.MaxTwilightPoints + PhantomPoints.Count, 0);
        _zone0 = _zone1 = _zone2 = _glyph;
    }

    // Whether the font's own program asks for its glyphs to be left as they are.
    public bool IsSwitchedOff => (_prepared.InstructControl & 1) != 0;

    // Whether the glyph being hinted keeps its width: the places its program gives the phantom points are not used.
    public bool KeepsWidth => _compatibility != 0;

    // Null when the font's programs are damaged, which leaves nothing to hint its glyphs by.
    public static HintInterpreter? Create(HintPrograms programs, int pixelsPerEm, int scale, GlyphWork work)
    {
        var interpreter = new HintInterpreter(programs, pixelsPerEm, scale, work);
        return interpreter.Prepare() ? interpreter : null;
    }

    // Starts a glyph, whose components are hinted one after the other.
    public void Begin(GlyphWork work)
    {
        _work = work;
        _values = _preparedValues;
        _storage = _preparedStorage;
        _twilight.CopyTwilight(_preparedTwilight);
        _compatibility = _programs.NeedsHinting ? 0 : (_prepared.InstructControl & KeepsX) ^ KeepsX;
    }

    // Moves the points of a simple glyph, or of a composite one whose components are in place.
    public void Hint(HintZone glyph, byte[] code, int length, bool isComposite)
    {
        _glyph = glyph;
        _isComposite = isComposite;
        _unitScale = isComposite ? 0x10000 : _scale;
        _glyphCode = code;
        _glyphCodeSize = length;
        Run(HintRange.Glyph);
    }

    private bool Prepare()
    {
        _twilight.CopyTwilight(_preparedTwilight);
        if (_programs.Font.Length > 0 && !Run(HintRange.Font))
        {
            return false;
        }

        _twilight.CopyTwilight(_preparedTwilight);
        Array.Clear(_storage);
        for (int i = 0; i < _values.Length; i++)
        {
            _values[i] = HintMath.MulFix(_programs.ControlValues[i], _scale);
        }

        if (_programs.ControlValueProgram.Length > 0)
        {
            if (!Run(HintRange.ControlValues))
            {
                return false;
            }

            _prepared = _state.Kept;
            int count = _preparedTwilight.Count;
            _preparedTwilight.CopyTwilight(_twilight);
            _preparedTwilight.Count = count;
        }

        if ((_prepared.InstructControl & 2) != 0)
        {
            _prepared = HintState.Default with { InstructControl = _prepared.InstructControl & 1 };
        }

        return true;
    }

    private bool Run(HintRange program)
    {
        _program = program;
        _zone0 = _zone1 = _zone2 = _glyph;
        _twilight.Count = Math.Min(_twilight.Count, Math.Max(30, 2 * (_glyph.Count + _values.Length)));
        _maxLoops = Math.Min(
            100L * _programs.GlyphCount,
            _glyph.Count > 0 ? Math.Max(50, 10L * _glyph.Count) + Math.Max(50, _values.Length / 10) : 300 + (22L * _values.Length)
        );
        _loops = 0;
        _backwardJumps = 0;
        _state = _prepared;
        _rounding = HintRounding.Grid;
        _compatibility &= KeepsX;
        _top = 0;
        _callCount = 0;
        _hasFailed = false;
        FollowVectors();
        GoTo(program, 0);
        while (_position < _codeSize)
        {
            _work.Charge(1);
            if (!Step())
            {
                return false;
            }
        }

        return true;
    }

    // Whether the program goes on, which one that ends inside a function does not.
    private bool Step()
    {
        _opcode = _code[_position];
        _length = 1;
        int effect = StackEffects[_opcode];
        int taken = effect >> 4;
        _args = _top - taken;
        if (_args < 0)
        {
            _stack.AsSpan(0, taken).Clear();
            _args = 0;
        }

        _newTop = _args + (effect & 15);
        if (_newTop > _stackSize)
        {
            return false;
        }

        Execute();
        _top = _newTop;
        _position += _length;
        return !_hasFailed && (_position < _codeSize || _callCount == 0);
    }

    private void Fail() => _hasFailed = true;

    private void Execute()
    {
        Span<int> args = _stack.AsSpan(_args);
        switch (_opcode)
        {
            case <= 0x05:
                SetVectorsToAxis();
                break;
            case 0x06 or 0x07:
                if (TryGetLine(args[1], args[0], out int lineX, out int lineY))
                {
                    SetProjection(lineX, lineY);
                }

                break;
            case 0x08 or 0x09:
                if (TryGetLine(args[1], args[0], out int freedomX, out int freedomY))
                {
                    SetFreedom(freedomX, freedomY);
                }

                break;
            case 0x0A:
                SetProjection((short)args[0], (short)args[1]);
                break;
            case 0x0B:
                SetFreedom((short)args[0], (short)args[1]);
                break;
            case 0x0C:
                (args[0], args[1]) = (_state.ProjectionX, _state.ProjectionY);
                break;
            case 0x0D:
                (args[0], args[1]) = (_state.FreedomX, _state.FreedomY);
                break;
            case 0x0E:
                (_state.FreedomX, _state.FreedomY) = (_state.ProjectionX, _state.ProjectionY);
                FollowVectors();
                break;
            case 0x0F:
                MoveToIntersection(args);
                break;
            case 0x10:
                _state.Reference0 = (ushort)args[0];
                break;
            case 0x11:
                _state.Reference1 = (ushort)args[0];
                break;
            case 0x12:
                _state.Reference2 = (ushort)args[0];
                break;
            case 0x13:
                _zone0 = FindZone(args[0]) ?? _zone0;
                break;
            case 0x14:
                _zone1 = FindZone(args[0]) ?? _zone1;
                break;
            case 0x15:
                _zone2 = FindZone(args[0]) ?? _zone2;
                break;
            case 0x16:
                if (FindZone(args[0]) is { } zone)
                {
                    _zone0 = _zone1 = _zone2 = zone;
                }

                break;
            case 0x17:
                SetLoop(args[0]);
                break;
            case 0x18:
                _rounding = HintRounding.Grid;
                break;
            case 0x19:
                _rounding = HintRounding.HalfGrid;
                break;
            case 0x1A:
                _state.MinimumDistance = args[0];
                break;
            case 0x1B:
                SkipElse();
                break;
            case 0x1C:
                Jump(args[0]);
                break;
            case 0x1D:
                _state.ControlValueCutIn = args[0];
                break;
            case 0x1E:
                _state.SingleWidthCutIn = args[0];
                break;
            case 0x1F:
                _state.SingleWidthValue = HintMath.MulFix(args[0], _scale);
                break;
            case 0x20:
                args[1] = args[0];
                break;
            case 0x22:
                _newTop = 0;
                break;
            case 0x23:
                (args[0], args[1]) = (args[1], args[0]);
                break;
            case 0x24:
                args[0] = _top;
                break;
            case 0x25:
                args[0] = args[0] > 0 && args[0] <= _args ? _stack[_args - args[0]] : 0;
                break;
            case 0x26:
                MoveToTop(args[0]);
                break;
            case 0x27:
                AlignPoints((ushort)args[0], (ushort)args[1]);
                break;
            case 0x29:
                Untouch((ushort)args[0]);
                break;
            case 0x2A:
                Call(args[1], args[0], isLoop: true);
                break;
            case 0x2B:
                Call(args[0], 1, isLoop: false);
                break;
            case 0x2C:
                Define(_functions, args[0], ushort.MaxValue, _programs.MaxFunctions);
                break;
            case 0x2D:
                Return();
                break;
            case 0x2E or 0x2F:
                MoveDirectAbsolute((ushort)args[0]);
                break;
            case 0x30 or 0x31:
                InterpolateUntouched();
                break;
            case 0x32 or 0x33:
                ShiftPoints();
                break;
            case 0x34 or 0x35:
                ShiftContour((ushort)args[0]);
                break;
            case 0x36 or 0x37:
                ShiftZone(args[0]);
                break;
            case 0x38:
                ShiftByPixels(args[0]);
                break;
            case 0x39:
                InterpolatePoints();
                break;
            case 0x3A or 0x3B:
                MoveStackRelative((ushort)args[0], args[1]);
                break;
            case 0x3C:
                AlignToReference();
                break;
            case 0x3D:
                _rounding = HintRounding.DoubleGrid;
                break;
            case 0x3E or 0x3F:
                MoveIndirectAbsolute((ushort)args[0], args[1]);
                break;
            case 0x42:
                Write(ref _storage, ref _glyphStorage, args[0], args[1]);
                break;
            case 0x43:
                args[0] = Read(_storage, args[0]);
                break;
            case 0x44:
                Write(ref _values, ref _glyphValues, args[0], args[1]);
                break;
            case 0x45:
                args[0] = Read(_values, args[0]);
                break;
            case 0x46 or 0x47:
                args[0] = GetCoordinate(args[0]);
                break;
            case 0x48:
                SetCoordinate((ushort)args[0], args[1]);
                break;
            case 0x49 or 0x4A:
                args[0] = Measure((ushort)args[0], (ushort)args[1]);
                break;
            case 0x4B:
                args[0] = _pixelsPerEm;
                break;
            case 0x4C:
                args[0] = 64 * _pixelsPerEm;
                break;
            case 0x4D:
                _state.AutoFlip = true;
                break;
            case 0x4E:
                _state.AutoFlip = false;
                break;
            case 0x4F:
                Fail();
                break;
            case 0x50:
                args[0] = args[0] < args[1] ? 1 : 0;
                break;
            case 0x51:
                args[0] = args[0] <= args[1] ? 1 : 0;
                break;
            case 0x52:
                args[0] = args[0] > args[1] ? 1 : 0;
                break;
            case 0x53:
                args[0] = args[0] >= args[1] ? 1 : 0;
                break;
            case 0x54:
                args[0] = args[0] == args[1] ? 1 : 0;
                break;
            case 0x55:
                args[0] = args[0] != args[1] ? 1 : 0;
                break;
            case 0x56:
                args[0] = (Round(args[0]) & 64) != 0 ? 1 : 0;
                break;
            case 0x57:
                args[0] = (Round(args[0]) & 64) == 0 ? 1 : 0;
                break;
            case 0x58:
                if (args[0] == 0)
                {
                    SkipIf();
                }

                break;
            case 0x5A:
                args[0] = args[0] != 0 && args[1] != 0 ? 1 : 0;
                break;
            case 0x5B:
                args[0] = args[0] != 0 || args[1] != 0 ? 1 : 0;
                break;
            case 0x5C:
                args[0] = args[0] == 0 ? 1 : 0;
                break;
            case 0x5D:
                MovePointsAtSize(args[0], 0);
                break;
            case 0x5E:
                _state.DeltaBase = (ushort)args[0];
                break;
            case 0x5F:
                SetDeltaShift(args[0]);
                break;
            case 0x60:
                args[0] += args[1];
                break;
            case 0x61:
                args[0] -= args[1];
                break;
            case 0x62:
                Divide(args);
                break;
            case 0x63:
                args[0] = HintMath.MulDiv(args[0], args[1], 64);
                break;
            case 0x64:
                args[0] = args[0] < 0 ? -args[0] : args[0];
                break;
            case 0x65:
                args[0] = -args[0];
                break;
            case 0x66:
                args[0] = HintMath.Floor(args[0]);
                break;
            case 0x67:
                args[0] = HintMath.Ceiling(args[0]);
                break;
            case >= 0x68 and <= 0x6B:
                args[0] = RoundDistance(args[0]);
                break;
            case 0x70:
                Write(ref _values, ref _glyphValues, args[0], HintMath.MulFix(args[1], _scale));
                break;
            case 0x71:
                MovePointsAtSize(args[0], 16);
                break;
            case 0x72:
                MovePointsAtSize(args[0], 32);
                break;
            case 0x73:
                MoveValuesAtSize(args[0], 0);
                break;
            case 0x74:
                MoveValuesAtSize(args[0], 16);
                break;
            case 0x75:
                MoveValuesAtSize(args[0], 32);
                break;
            case 0x76:
                SetSuperRounding(0x4000, args[0]);
                _rounding = HintRounding.Super;
                break;
            case 0x77:
                SetSuperRounding(0x2D41, args[0]);
                _rounding = HintRounding.Super45;
                break;
            case 0x78:
                if (args[1] != 0)
                {
                    Jump(args[0]);
                }

                break;
            case 0x79:
                if (args[1] == 0)
                {
                    Jump(args[0]);
                }

                break;
            case 0x7A:
                _rounding = HintRounding.Off;
                break;
            case 0x7C:
                _rounding = HintRounding.UpToGrid;
                break;
            case 0x7D:
                _rounding = HintRounding.DownToGrid;
                break;
            case 0x80:
                FlipPoints();
                break;
            case 0x81 or 0x82:
                FlipRange((ushort)args[0], (ushort)args[1]);
                break;
            case 0x86 or 0x87:
                SetDualProjection(args[1], args[0]);
                break;
            case 0x88:
                args[0] = Describe(args[0]);
                break;
            case 0x89:
                Define(_instructions, args[0], byte.MaxValue, _programs.MaxInstructionDefinitions);
                break;
            case 0x8A:
                (args[0], args[1], args[2]) = (args[1], args[2], args[0]);
                break;
            case 0x8B:
                args[0] = Math.Max(args[0], args[1]);
                break;
            case 0x8C:
                args[0] = Math.Min(args[0], args[1]);
                break;
            case 0x8E:
                Control(args[1], args[0]);
                break;
            case 0x91 when _programs.IsVariable:
                PushLocation();
                break;
            case 0x92 when _programs.IsVariable:
                args[0] = 17;
                break;
            case 0x92:
                // A font may define the instruction itself, which then finds what lay on the stack.
                args[0] = 0;
                CallInstruction();
                break;
            case 0x40:
                PushCounted(isWord: false);
                break;
            case 0x41:
                PushCounted(isWord: true);
                break;
            case >= 0xB0 and <= 0xB7:
                Push(_opcode - 0xB0 + 1, isWord: false);
                break;
            case >= 0xB8 and <= 0xBF:
                Push(_opcode - 0xB8 + 1, isWord: true);
                break;
            case >= 0xC0 and <= 0xDF:
                MoveDirectRelative((ushort)args[0]);
                break;
            case >= 0xE0:
                MoveIndirectRelative((ushort)args[0], args[1]);
                break;

            // POP, EIF, NROUND, SANGW, AA, SCANCTRL and SCANTYPE have nothing left to do here.
            case 0x21
            or 0x59
            or (>= 0x6C and <= 0x6F)
            or 0x7E
            or 0x7F
            or 0x85
            or 0x8D:
                break;
            default:
                CallInstruction();
                break;
        }
    }

    private HintZone? FindZone(int number) =>
        number switch
        {
            0 => _twilight,
            1 => _glyph,
            _ => null,
        };

    private static int Read(int[] values, int index) => (uint)index < (uint)values.Length ? values[index] : 0;

    // What a glyph writes is gone with it, so it writes to a copy.
    private void Write(ref int[] values, ref int[] copy, int index, int value)
    {
        if ((uint)index >= (uint)values.Length)
        {
            return;
        }

        if (_program == HintRange.Glyph && values != copy)
        {
            _work.Charge(1 + (values.Length / 64));
            if (copy.Length != values.Length)
            {
                copy = AllocationHook.Allocate<int>(values.Length);
            }

            values.CopyTo(copy, 0);
            values = copy;
        }

        values[index] = value;
    }

    private void MoveToTop(int depth)
    {
        if (depth <= 0 || depth > _args)
        {
            return;
        }

        _work.Charge(depth / 64);
        int start = _args - depth;
        int value = _stack[start];
        _stack.AsSpan(start + 1, depth - 1).CopyTo(_stack.AsSpan(start));
        _stack[_args - 1] = value;
    }

    private void Divide(Span<int> args)
    {
        if (args[1] == 0)
        {
            Fail();
            return;
        }

        args[0] = HintMath.MulDivTruncated(args[0], 64, args[1]);
    }

    private void SetLoop(int count)
    {
        if (count < 0)
        {
            Fail();
            return;
        }

        _state.Loop = Math.Min(count, 0xFFFF);
    }

    private void SetDeltaShift(int shift)
    {
        if (shift is < 0 or > 6)
        {
            Fail();
            return;
        }

        _state.DeltaShift = shift;
    }

    // What the program may know of who draws its glyphs: smooth, in subpixel places, and across in ClearType's way.
    private int Describe(int asked)
    {
        int answer = (asked & 1) != 0 ? InterpreterVersion : 0;
        if ((asked & (1 << 3)) != 0 && _programs.IsVariable)
        {
            answer |= 1 << 10;
        }

        if ((asked & (1 << 6)) != 0)
        {
            answer |= 1 << 13;
        }

        if ((asked & (1 << 10)) != 0)
        {
            answer |= 1 << 17;
        }

        if ((asked & (1 << 11)) != 0 && _programs.SmoothsBothWays(_pixelsPerEm))
        {
            answer |= 1 << 18;
        }

        return (asked & (1 << 12)) != 0 ? answer | (1 << 19) : answer;
    }

    // The program of the control values sets how all glyphs are hinted; a glyph may only take leave to move across.
    private void Control(int selector, int value)
    {
        if (selector is < 1 or > 3)
        {
            return;
        }

        int flag = 1 << (selector - 1);
        if (value != 0 && value != flag)
        {
            return;
        }

        if (_program == HintRange.ControlValues)
        {
            _state.InstructControl = (_state.InstructControl & ~flag) | value;
        }
        else if (_program == HintRange.Glyph && selector == 3)
        {
            _compatibility = value ^ KeepsX;
            FollowVectors();
        }
    }

    private void PushLocation()
    {
        ReadOnlySpan<short> location = _programs.Location;
        if (location.Length > _stackSize - _top)
        {
            Fail();
            return;
        }

        for (int i = 0; i < location.Length; i++)
        {
            _stack[_args + i] = location[i];
        }

        _newTop += location.Length;
    }

    private void PushCounted(bool isWord)
    {
        if (++_position >= _codeSize)
        {
            Fail();
            return;
        }

        int count = _code[_position];
        _newTop += count;
        Push(count, isWord);
    }

    // The numbers follow the last byte read.
    private void Push(int count, bool isWord)
    {
        if (_position + (isWord ? 2 * count : count) >= _codeSize || count > _stackSize - _args)
        {
            Fail();
            return;
        }

        for (int i = 0; i < count; i++)
        {
            int value = _code[++_position];
            _stack[_args + i] = isWord ? (short)((value << 8) | _code[++_position]) : value;
        }
    }
}
