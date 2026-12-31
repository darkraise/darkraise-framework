// Origin: https://gitlab.freedesktop.org/freetype/freetype/-/blob/VER-2-15-0/src/truetype/ttinterp.c
// Version: FreeType 2.15.0, ported to C#.
// Licence: FreeType Project License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Fonts.TrueType.Hinting;

// The instructions that move points.
internal sealed partial class HintInterpreter
{
    // Moves a point until it is `distance` further along the projection.
    private void Move(HintZone zone, int point, int distance)
    {
        switch (_movement)
        {
            case Movement.AlongX:
                if (_compatibility == 0)
                {
                    zone.X[point] += distance;
                }

                zone.Tags[point] |= HintZone.TouchedX;
                break;
            case Movement.AlongY:
                if (_compatibility != Settled)
                {
                    zone.Y[point] += distance;
                }

                zone.Tags[point] |= HintZone.TouchedY;
                break;
            default:
                MoveSlanted(zone, point, distance);
                break;
        }
    }

    private void MoveSlanted(HintZone zone, int point, int distance)
    {
        // FreeType moves across for Comic Sans MS, whose program measures along x and moves at a slant.
        if (_moveX != 0)
        {
            if (_compatibility == 0 || _state.ProjectionY == 0)
            {
                zone.X[point] += HintMath.MulFix(distance, _moveX);
            }

            zone.Tags[point] |= HintZone.TouchedX;
        }

        if (_moveY != 0)
        {
            if (_compatibility != Settled || _state.ProjectionY == 0)
            {
                zone.Y[point] += HintMath.MulFix(distance, _moveY);
            }

            zone.Tags[point] |= HintZone.TouchedY;
        }
    }

    // Moves a point of the third zone along the freedom vector.
    private void Shift(int point, int x, int y)
    {
        if (_state.FreedomX != 0)
        {
            if (_compatibility == 0)
            {
                _zone2.X[point] += x;
            }

            _zone2.Tags[point] |= HintZone.TouchedX;
        }

        if (_state.FreedomY != 0)
        {
            if (_compatibility != Settled)
            {
                _zone2.Y[point] += y;
            }

            _zone2.Tags[point] |= HintZone.TouchedY;
        }
    }

    // The points an instruction works on lie under its own arguments, as many as SLOOP asked for.
    private bool TryTakePoints(out ReadOnlySpan<int> points)
    {
        int count = _state.Loop;
        if (_newTop < count)
        {
            _state.Loop = 1;
            points = default;
            return false;
        }

        _work.Charge(count / 16);
        _newTop -= count;
        points = _stack.AsSpan(_args - count, count);
        return true;
    }

    // Whether the point lets itself be moved by an exception for one size while its glyph keeps to y.
    private bool TakesException(HintZone zone, int point) =>
        _compatibility != Settled && ((_isComposite && _state.FreedomY != 0) || (zone.Tags[point] & HintZone.TouchedY) != 0);

    private void SetCoordinate(int point, int coordinate)
    {
        if (point >= _zone2.Count)
        {
            return;
        }

        Move(_zone2, point, coordinate - Project(_zone2.X[point], _zone2.Y[point]));
        if (_zone2 == _twilight)
        {
            _zone2.ScaledX[point] = _zone2.X[point];
            _zone2.ScaledY[point] = _zone2.Y[point];
        }
    }

    private void Untouch(int point)
    {
        if (point >= _zone0.Count)
        {
            return;
        }

        int touched = (_state.FreedomX != 0 ? HintZone.TouchedX : 0) | (_state.FreedomY != 0 ? HintZone.TouchedY : 0);
        _zone0.Tags[point] &= (byte)~touched;
    }

    private void FlipPoints()
    {
        if (!TryTakePoints(out ReadOnlySpan<int> points))
        {
            return;
        }

        _state.Loop = 1;
        if (_compatibility == Settled)
        {
            return;
        }

        foreach (int value in points)
        {
            if ((ushort)value < _glyph.Count)
            {
                _glyph.Tags[(ushort)value] ^= HintZone.OnCurve;
            }
        }
    }

    private void FlipRange(int first, int last)
    {
        if (_compatibility == Settled || first >= _glyph.Count || last >= _glyph.Count)
        {
            return;
        }

        _work.Charge(_glyph.Count / 16);
        for (int i = first; i <= last; i++)
        {
            _glyph.Tags[i] = (byte)(_opcode == 0x81 ? _glyph.Tags[i] | HintZone.OnCurve : _glyph.Tags[i] & ~HintZone.OnCurve);
        }
    }

    // How far the reference point has moved, along the freedom vector.
    private bool TryGetShift(out HintZone zone, out int reference, out int x, out int y)
    {
        (zone, reference) = (_opcode & 1) != 0 ? (_zone0, _state.Reference1) : (_zone1, _state.Reference2);
        (x, y) = (0, 0);
        if (reference >= zone.Count)
        {
            return false;
        }

        int distance = Project(zone.X[reference] - zone.ScaledX[reference], zone.Y[reference] - zone.ScaledY[reference]);
        x = HintMath.MulFix(distance, _moveX);
        y = HintMath.MulFix(distance, _moveY);
        return true;
    }

    private void ShiftPoints()
    {
        if (!TryTakePoints(out ReadOnlySpan<int> points) || !TryGetShift(out _, out _, out int x, out int y))
        {
            return;
        }

        for (int i = points.Length - 1; i >= 0; i--)
        {
            if ((uint)points[i] < (uint)_zone2.Count)
            {
                Shift(points[i], x, y);
            }
        }

        _state.Loop = 1;
    }

    // The twilight zone counts as one contour.
    private void ShiftContour(int contour)
    {
        bool isTwilight = _zone2 == _twilight;
        if (
            contour >= (isTwilight ? 1 : _zone2.ContourCount)
            || !TryGetShift(out HintZone zone, out int reference, out int x, out int y)
        )
        {
            return;
        }

        int start = contour == 0 ? 0 : _zone2.ContourEnds[contour - 1] + 1;
        int end = isTwilight ? _zone2.Count : _zone2.ContourEnds[contour] + 1;
        _work.Charge(1 + ((end - start) / 16));
        for (int i = start; i < end; i++)
        {
            if (zone != _zone2 || i != reference)
            {
                Shift(i, x, y);
            }
        }
    }

    // The points are not marked as touched, and a glyph's phantom points stay.
    private void ShiftZone(int number)
    {
        if (FindZone(number) is not { } shifted || !TryGetShift(out HintZone zone, out int reference, out int x, out int y))
        {
            return;
        }

        int count = shifted == _glyph ? Math.Max(shifted.Count - PhantomPoints.Count, 0) : shifted.Count;
        int kept = zone == shifted ? reference : -1;
        _work.Charge(1 + (count / 16));
        if (x != 0 && _compatibility == 0)
        {
            Add(shifted.X, x);
        }

        if (y != 0 && _compatibility != Settled)
        {
            Add(shifted.Y, y);
        }

        void Add(int[] places, int distance)
        {
            for (int i = 0; i < count; i++)
            {
                if (i != kept)
                {
                    places[i] += distance;
                }
            }
        }
    }

    // A glyph that keeps to y takes such a move only where an exception for one size would be taken. The twilight zone
    // takes all of them: older fonts align points there and break without it.
    private void ShiftByPixels(int distance)
    {
        if (!TryTakePoints(out ReadOnlySpan<int> points))
        {
            return;
        }

        bool isInTwilight = _zone0 == _twilight || _zone1 == _twilight || _zone2 == _twilight;
        int x = HintMath.MulFix14(distance, _state.FreedomX);
        int y = HintMath.MulFix14(distance, _state.FreedomY);
        for (int i = points.Length - 1; i >= 0; i--)
        {
            int point = points[i];
            if ((uint)point >= (uint)_zone2.Count)
            {
                continue;
            }

            if (_compatibility == 0)
            {
                Shift(point, x, y);
            }
            else if (isInTwilight || TakesException(_zone2, point))
            {
                Shift(point, 0, y);
            }
        }

        _state.Loop = 1;
    }

    private void MoveStackRelative(int point, int distance)
    {
        int reference = _state.Reference0;
        if (point >= _zone1.Count || reference >= _zone0.Count)
        {
            return;
        }

        if (_zone1 == _twilight)
        {
            PlaceInTwilight(
                point,
                _zone0.ScaledX[reference] + HintMath.MulFix(distance, _moveX),
                _zone0.ScaledY[reference] + HintMath.MulFix(distance, _moveY)
            );
        }

        Move(_zone1, point, distance - Distance(_zone1, point, _zone0, reference));
        _state.Reference1 = reference;
        _state.Reference2 = point;
        if ((_opcode & 1) != 0)
        {
            _state.Reference0 = point;
        }
    }

    private void PlaceInTwilight(int point, int x, int y)
    {
        _twilight.ScaledX[point] = _twilight.X[point] = x;
        _twilight.ScaledY[point] = _twilight.Y[point] = y;
    }

    private void MoveDirectAbsolute(int point)
    {
        if (point >= _zone0.Count)
        {
            return;
        }

        int distance = 0;
        if ((_opcode & 1) != 0)
        {
            int place = Project(_zone0.X[point], _zone0.Y[point]);
            distance = RoundDistance(place) - place;
        }

        Move(_zone0, point, distance);
        _state.Reference0 = point;
        _state.Reference1 = point;
    }

    private void MoveIndirectAbsolute(int point, int entry)
    {
        if (point < _zone0.Count && (uint)entry < (uint)_values.Length)
        {
            int distance = _values[entry];
            if (_zone0 == _twilight)
            {
                PlaceInTwilight(
                    point,
                    HintMath.MulFix14(distance, _state.FreedomX),
                    HintMath.MulFix14(distance, _state.FreedomY)
                );
            }

            int place = Project(_zone0.X[point], _zone0.Y[point]);
            if ((_opcode & 1) != 0)
            {
                distance = RoundDistance(CutIn(distance, place));
            }

            Move(_zone0, point, distance - place);
        }

        _state.Reference0 = point;
        _state.Reference1 = point;
    }

    // The control value, or the glyph's own distance when that differs by too much.
    private int CutIn(int value, int own)
    {
        int cutIn = _isFineX ? _state.ControlValueCutIn >> 4 : _state.ControlValueCutIn;
        int difference = value - own;
        return (difference < 0 ? -difference : difference) > cutIn ? own : value;
    }

    private void MoveDirectRelative(int point)
    {
        int reference = _state.Reference0;
        if (point < _zone1.Count && reference < _zone0.Count)
        {
            int own =
                _zone0 == _twilight || _zone1 == _twilight
                    ? ScaledDistance(_zone1, point, _zone0, reference)
                    : HintMath.MulFix(UnitDistance(_zone1, point, _zone0, reference), _unitScale);
            int width = _state.SingleWidthValue;
            int cutIn = _state.SingleWidthCutIn;
            if (cutIn > 0 && own < width + cutIn && own > width - cutIn)
            {
                own = own >= 0 ? width : -width;
            }

            int distance = KeepApart((_opcode & 4) != 0 ? RoundDistance(own) : own, own);
            Move(_zone1, point, distance - Distance(_zone1, point, _zone0, reference));
        }

        FinishRelative(point);
    }

    private void MoveIndirectRelative(int point, int entry)
    {
        int reference = _state.Reference0;
        uint index = (uint)(entry + 1);

        // The entry -1 stands for 0.
        if (point < _zone1.Count && index <= (uint)_values.Length && reference < _zone0.Count)
        {
            int distance = index == 0 ? 0 : _values[entry];
            int width = _state.SingleWidthValue;
            int difference = distance - width;
            if ((difference < 0 ? -difference : difference) < _state.SingleWidthCutIn)
            {
                distance = distance >= 0 ? width : -width;
            }

            if (_zone1 == _twilight)
            {
                PlaceInTwilight(
                    point,
                    _zone0.ScaledX[reference] + HintMath.MulFix14(distance, _state.FreedomX),
                    _zone0.ScaledY[reference] + HintMath.MulFix14(distance, _state.FreedomY)
                );
            }

            int own = ScaledDistance(_zone1, point, _zone0, reference);
            int now = Distance(_zone1, point, _zone0, reference);
            if (_state.AutoFlip && (own ^ distance) < 0)
            {
                distance = -distance;
            }

            if ((_opcode & 4) != 0)
            {
                distance = RoundDistance(_zone0 == _zone1 ? CutIn(distance, own) : distance);
            }

            Move(_zone1, point, KeepApart(distance, own) - now);
        }

        FinishRelative(point);
    }

    // At least the minimum distance, when the instruction asks for it, on the side where the glyph has the point.
    private int KeepApart(int distance, int own)
    {
        if ((_opcode & 8) == 0)
        {
            return distance;
        }

        int least = _isFineX ? _state.MinimumDistance >> 1 : _state.MinimumDistance;
        return own >= 0 ? Math.Max(distance, least) : Math.Min(distance, -least);
    }

    private void FinishRelative(int point)
    {
        _state.Reference1 = _state.Reference0;
        _state.Reference2 = point;
        if ((_opcode & 16) != 0)
        {
            _state.Reference0 = point;
        }
    }

    private void AlignToReference()
    {
        if (!TryTakePoints(out ReadOnlySpan<int> points))
        {
            return;
        }

        _state.Loop = 1;
        int reference = _state.Reference0;
        if (reference >= _zone0.Count)
        {
            return;
        }

        for (int i = points.Length - 1; i >= 0; i--)
        {
            int point = (ushort)points[i];
            if (point < _zone1.Count)
            {
                Move(_zone1, point, -Distance(_zone1, point, _zone0, reference));
            }
        }
    }

    private void AlignPoints(int first, int second)
    {
        if (first >= _zone1.Count || second >= _zone0.Count)
        {
            return;
        }

        int distance = Distance(_zone0, second, _zone1, first) / 2;
        Move(_zone1, first, distance);
        Move(_zone0, second, -distance);
    }

    private void MoveToIntersection(ReadOnlySpan<int> args)
    {
        int point = (ushort)args[0];
        (int a0, int a1) = ((ushort)args[1], (ushort)args[2]);
        (int b0, int b1) = ((ushort)args[3], (ushort)args[4]);
        (HintZone a, HintZone b, HintZone target) = (_zone1, _zone0, _zone2);
        if (b0 >= b.Count || b1 >= b.Count || a0 >= a.Count || a1 >= a.Count || point >= target.Count)
        {
            return;
        }

        (int bx, int by) = (b.X[b1] - b.X[b0], b.Y[b1] - b.Y[b0]);
        (int ax, int ay) = (a.X[a1] - a.X[a0], a.Y[a1] - a.Y[a0]);
        (int dx, int dy) = (b.X[b0] - a.X[a0], b.Y[b0] - a.Y[a0]);
        int cross = HintMath.MulDiv(ax, -by, 64) + HintMath.MulDiv(ay, bx, 64);
        int dot = HintMath.MulDiv(ax, bx, 64) + HintMath.MulDiv(ay, by, 64);

        // Lines that meet at less than 3 degrees count as parallel: the point goes to the middle of their ends.
        if (19 * Math.Abs((long)cross) > Math.Abs((long)dot))
        {
            int along = HintMath.MulDiv(dx, -by, 64) + HintMath.MulDiv(dy, bx, 64);
            target.X[point] = a.X[a0] + HintMath.MulDiv(along, ax, cross);
            target.Y[point] = a.Y[a0] + HintMath.MulDiv(along, ay, cross);
        }
        else
        {
            target.X[point] = (a.X[a0] + a.X[a1] + b.X[b0] + b.X[b1]) / 4;
            target.Y[point] = (a.Y[a0] + a.Y[a1] + b.Y[b0] + b.Y[b1]) / 4;
        }

        target.Tags[point] |= HintZone.Touched;
    }

    // Keeps each point at the same share of the way between two reference points as in the glyph's own outline.
    private void InterpolatePoints()
    {
        if (!TryTakePoints(out ReadOnlySpan<int> points))
        {
            return;
        }

        _state.Loop = 1;
        int first = _state.Reference1;
        int second = _state.Reference2;
        if (first >= _zone0.Count)
        {
            return;
        }

        bool isInTwilight = _zone0 == _twilight || _zone1 == _twilight || _zone2 == _twilight;
        int oldRange = 0;
        int newRange = 0;
        if (second < _zone1.Count)
        {
            oldRange = Own(_zone1, second);
            newRange = Distance(_zone1, second, _zone0, first);
        }

        for (int i = points.Length - 1; i >= 0; i--)
        {
            int point = points[i];
            if ((uint)point >= (uint)_zone2.Count)
            {
                continue;
            }

            int own = Own(_zone2, point);
            int place = own != 0 && oldRange != 0 ? HintMath.MulDiv(own, newRange, oldRange) : own;
            Move(_zone2, (ushort)point, place - Distance(_zone2, point, _zone0, first));
        }

        // The twilight zone has no places in font units.
        int Own(HintZone zone, int point) =>
            isInTwilight ? ScaledDistance(zone, point, _zone0, first) : UnitDistance(zone, point, _zone0, first);
    }

    // Moves the points no instruction touched along with the touched ones next to them in their contour.
    private void InterpolateUntouched()
    {
        bool isX = (_opcode & 1) != 0;
        if (_compatibility == Settled)
        {
            return;
        }

        if (_compatibility != 0)
        {
            _compatibility |= isX ? 2 : 1;
        }

        _work.Charge(1 + ((_glyph.Count + _glyph.ContourCount) / 4));
        int touched = isX ? HintZone.TouchedX : HintZone.TouchedY;
        int[] now = isX ? _glyph.X : _glyph.Y;
        int[] scaled = isX ? _glyph.ScaledX : _glyph.ScaledY;
        int[] units = isX ? _glyph.UnitX : _glyph.UnitY;
        int start = 0;
        foreach (int last in _glyph.ContourEnds.AsSpan(0, _glyph.ContourCount))
        {
            int first = NextTouched(start, last);
            if (first <= last)
            {
                int before = first;
                for (int next = NextTouched(first + 1, last); next <= last; next = NextTouched(next + 1, last))
                {
                    Interpolate(before + 1, next - 1, before, next);
                    before = next;
                }

                if (before == first)
                {
                    int distance = now[first] - scaled[first];
                    for (int i = start; i <= last; i++)
                    {
                        now[i] += i == first ? 0 : distance;
                    }
                }
                else
                {
                    Interpolate(before + 1, last, before, first);
                    Interpolate(start, first - 1, before, first);
                }
            }

            start = Math.Max(start, last + 1);
        }

        int NextTouched(int from, int last)
        {
            while (from <= last && (_glyph.Tags[from] & touched) == 0)
            {
                from++;
            }

            return from;
        }

        void Interpolate(int from, int to, int a, int b)
        {
            if (from > to)
            {
                return;
            }

            if (units[a] > units[b])
            {
                (a, b) = (b, a);
            }

            int unitRange = units[b] - units[a];
            bool isFlat = now[a] == now[b] || units[a] == units[b];
            int scale = isFlat ? 0 : HintMath.DivFix(now[b] - now[a], unitRange);
            for (int i = from; i <= to; i++)
            {
                int place = scaled[i];
                now[i] =
                    place <= scaled[a] ? place + (now[a] - scaled[a])
                    : place >= scaled[b] ? place + (now[b] - scaled[b])
                    : isFlat ? now[a]
                    : now[a] + HintMath.MulFix(units[i] - units[a], scale);
            }
        }
    }

    private bool TryTakeSizes(int count, int ppemOffset, out ReadOnlySpan<int> pairs, out int size)
    {
        int most = _newTop / 2;
        count = count < 0 || count > most ? most : count;
        _work.Charge(count / 16);
        _newTop -= 2 * count;
        pairs = _stack.AsSpan(_args - (2 * count), 2 * count);
        size = _pixelsPerEm - _state.DeltaBase - ppemOffset;
        return size is >= 0 and <= 15;
    }

    // The step an exception asks for at this size, or null when it is for another one.
    private int? FindStep(int exception, int size)
    {
        if ((exception & 0xF0) != size << 4)
        {
            return null;
        }

        int steps = (exception & 0xF) - 8;
        return (steps >= 0 ? steps + 1 : steps) * (1 << (6 - _state.DeltaShift));
    }

    private void MovePointsAtSize(int count, int ppemOffset)
    {
        if (!TryTakeSizes(count, ppemOffset, out ReadOnlySpan<int> pairs, out int size))
        {
            return;
        }

        for (int i = pairs.Length - 2; i >= 0; i -= 2)
        {
            int point = (ushort)pairs[i + 1];
            if (
                point < _zone0.Count
                && FindStep(pairs[i], size) is { } step
                && (_compatibility == 0 || TakesException(_zone0, point))
            )
            {
                Move(_zone0, point, step);
            }
        }
    }

    private void MoveValuesAtSize(int count, int ppemOffset)
    {
        if (!TryTakeSizes(count, ppemOffset, out ReadOnlySpan<int> pairs, out int size))
        {
            return;
        }

        for (int i = pairs.Length - 2; i >= 0; i -= 2)
        {
            int entry = pairs[i + 1];
            if ((uint)entry < (uint)_values.Length && FindStep(pairs[i], size) is { } step)
            {
                Write(ref _values, ref _glyphValues, entry, _values[entry] + step);
            }
        }
    }
}
