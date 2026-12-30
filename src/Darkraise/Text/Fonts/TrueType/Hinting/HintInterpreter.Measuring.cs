// Origin: https://gitlab.freedesktop.org/freetype/freetype/-/blob/VER-2-15-0/src/truetype/ttinterp.c
// Version: FreeType 2.15.0, ported to C#.
// Licence: FreeType Project License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Fonts.TrueType.Hinting;

// The directions a program measures and moves in, how it rounds, and what it measures.
internal sealed partial class HintInterpreter
{
    private enum Movement
    {
        AlongX,
        AlongY,
        Slanted,
    }

    private Movement _movement;

    // How far a point goes along the freedom vector for each unit along the projection, with 16 fraction bits.
    private int _moveX;
    private int _moveY;

    // Whether x is moved as a ClearType font expects it: hardly rounded, since ClearType has many places across a pixel.
    private bool _isFineX;

    private HintRounding _rounding;
    private int _period;
    private int _phase;
    private int _threshold;

    private void SetVectorsToAxis()
    {
        int x = (_opcode & 1) << 14;
        int y = x ^ 0x4000;
        if (_opcode < 4)
        {
            (_state.ProjectionX, _state.ProjectionY) = (x, y);
            (_state.DualX, _state.DualY) = (x, y);
        }

        if ((_opcode & 2) == 0)
        {
            (_state.FreedomX, _state.FreedomY) = (x, y);
        }

        FollowVectors();
    }

    private void SetProjection(int x, int y)
    {
        if (x != 0 || y != 0)
        {
            (_state.ProjectionX, _state.ProjectionY) = HintMath.Normalize(x, y);
        }

        (_state.DualX, _state.DualY) = (_state.ProjectionX, _state.ProjectionY);
        FollowVectors();
    }

    private void SetFreedom(int x, int y)
    {
        if (x != 0 || y != 0)
        {
            (_state.FreedomX, _state.FreedomY) = HintMath.Normalize(x, y);
        }

        FollowVectors();
    }

    private void SetDualProjection(int first, int second)
    {
        (int p1, int p2) = ((ushort)first, (ushort)second);
        if (p2 >= _zone1.Count || p1 >= _zone2.Count)
        {
            return;
        }

        bool turns = (_opcode & 1) != 0;
        (int x, int y) = Turn(_zone1.ScaledX[p2] - _zone2.ScaledX[p1], _zone1.ScaledY[p2] - _zone2.ScaledY[p1], ref turns);
        (_state.DualX, _state.DualY) = HintMath.Normalize(x, y);
        (x, y) = Turn(_zone1.X[p2] - _zone2.X[p1], _zone1.Y[p2] - _zone2.Y[p1], ref turns);
        (_state.ProjectionX, _state.ProjectionY) = HintMath.Normalize(x, y);
        FollowVectors();
    }

    private bool TryGetLine(int first, int second, out int x, out int y)
    {
        (int p1, int p2) = ((ushort)first, (ushort)second);
        (x, y) = (0, 0);
        if (p1 >= _zone2.Count || p2 >= _zone1.Count)
        {
            return false;
        }

        bool turns = (_opcode & 1) != 0;
        (x, y) = Turn(_zone1.X[p2] - _zone2.X[p1], _zone1.Y[p2] - _zone2.Y[p1], ref turns);
        return true;
    }

    // The direction at a right angle, when asked for. Two points in one place give the x axis, and are not turned.
    private static (int X, int Y) Turn(int x, int y, ref bool turns)
    {
        if (x == 0 && y == 0)
        {
            turns = false;
            return (0x4000, 0);
        }

        return turns ? (-y, x) : (x, y);
    }

    private void FollowVectors()
    {
        int along = ((_state.ProjectionX * _state.FreedomX) + (_state.ProjectionY * _state.FreedomY) + 0x2000) >> 14;
        bool isSame = along >= 0x3FFE;
        if (isSame)
        {
            _moveX = _state.FreedomX * 4;
            _moveY = _state.FreedomY * 4;
        }
        else if (along is > -0x1555 and < 0x1555)
        {
            // The vectors are close to a right angle, where any move would be a huge one.
            _moveX = 0;
            _moveY = 0;
        }
        else
        {
            _moveX = _state.FreedomX * 0x10000 / along;
            _moveY = _state.FreedomY * 0x10000 / along;
        }

        _movement =
            isSame && _state.FreedomX == 0x4000 ? Movement.AlongX
            : isSame && _state.FreedomY == 0x4000 ? Movement.AlongY
            : Movement.Slanted;
        _isFineX =
            _compatibility == 0
            && _state.ProjectionY == 0
            && _state.FreedomY == 0
            && _program == HintRange.Glyph
            && !_programs.NeedsHinting;
    }

    private int Project(int x, int y) =>
        _state.ProjectionX == 0x4000 ? x
        : _state.ProjectionY == 0x4000 ? y
        : HintMath.DotFix14(x, y, _state.ProjectionX, _state.ProjectionY);

    private int ProjectDual(int x, int y) =>
        _state.DualX == 0x4000 ? x
        : _state.DualY == 0x4000 ? y
        : HintMath.DotFix14(x, y, _state.DualX, _state.DualY);

    // How far point a is from point b, now.
    private int Distance(HintZone zoneA, int a, HintZone zoneB, int b) =>
        Project(zoneA.X[a] - zoneB.X[b], zoneA.Y[a] - zoneB.Y[b]);

    // The same where the points were scaled to.
    private int ScaledDistance(HintZone zoneA, int a, HintZone zoneB, int b) =>
        ProjectDual(zoneA.ScaledX[a] - zoneB.ScaledX[b], zoneA.ScaledY[a] - zoneB.ScaledY[b]);

    // The same in font units.
    private int UnitDistance(HintZone zoneA, int a, HintZone zoneB, int b) =>
        ProjectDual(zoneA.UnitX[a] - zoneB.UnitX[b], zoneA.UnitY[a] - zoneB.UnitY[b]);

    private int GetCoordinate(int point)
    {
        if ((uint)point >= (uint)_zone2.Count)
        {
            return 0;
        }

        return (_opcode & 1) != 0
            ? ProjectDual(_zone2.ScaledX[point], _zone2.ScaledY[point])
            : Project(_zone2.X[point], _zone2.Y[point]);
    }

    private int Measure(int a, int b)
    {
        if (a >= _zone0.Count || b >= _zone1.Count)
        {
            return 0;
        }

        if ((_opcode & 1) != 0)
        {
            return Distance(_zone0, a, _zone1, b);
        }

        return _zone0 == _twilight || _zone1 == _twilight
            ? ScaledDistance(_zone0, a, _zone1, b)
            : HintMath.MulFix(UnitDistance(_zone0, a, _zone1, b), _unitScale);
    }

    // The distance as the program rounds it, unless ClearType's fine places make that needless.
    private int RoundDistance(int distance) => _isFineX ? distance : Round(distance);

    private int Round(int distance)
    {
        if (_rounding == HintRounding.Off)
        {
            return distance;
        }

        // What a sum that wrapped around falls back to.
        int least = _rounding switch
        {
            HintRounding.HalfGrid => 32,
            HintRounding.Super or HintRounding.Super45 => _phase,
            _ => 0,
        };
        int rounded = RoundMagnitude(distance >= 0 ? distance : -distance);
        return distance >= 0 ? (rounded < 0 ? least : rounded) : (-rounded > 0 ? -least : -rounded);
    }

    private int RoundMagnitude(int distance) =>
        _rounding switch
        {
            HintRounding.HalfGrid => HintMath.Floor(distance) + 32,
            HintRounding.DoubleGrid => (distance + 16) & -32,
            HintRounding.DownToGrid => HintMath.Floor(distance),
            HintRounding.UpToGrid => HintMath.Ceiling(distance),
            HintRounding.Super => ((distance + _threshold - _phase) & -_period) + _phase,
            HintRounding.Super45 => ((distance + _threshold - _phase) / _period * _period) + _phase,
            _ => HintMath.Round(distance),
        };

    private void SetSuperRounding(int grid, int selector)
    {
        int period = (selector & 0xC0) switch
        {
            0x00 => grid / 2,
            0x80 => grid * 2,
            _ => grid,
        };
        int phase = (selector & 0x30) switch
        {
            0x00 => 0,
            0x10 => period / 4,
            0x20 => period / 2,
            _ => period * 3 / 4,
        };
        int threshold = (selector & 0x0F) == 0 ? period - 1 : ((selector & 0x0F) - 4) * period / 8;
        _period = period >> 8;
        _phase = phase >> 8;
        _threshold = threshold >> 8;
    }
}
