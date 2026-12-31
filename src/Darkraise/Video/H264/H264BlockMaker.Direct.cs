using Darkraise.Imaging;

namespace Darkraise.Video.H264;

/// <content>Finds motion that is not told, from that beside a macroblock or from that of another picture (ITU-T H.264, 8.4.1.2).</content>
internal abstract partial class H264BlockMaker
{
    // For both lists the motion of the 16 blocks and the references of the quarters.
    private readonly Vector[][] _directVectors = [new Vector[16], new Vector[16]];
    private readonly int[][] _directIndexes = [new int[4], new int[4]];

    // References as macroblocks of frames, or of the picture that is a field, name them; and in pairs those of the two fields.
    private H264Reference?[][] _references =
    [
        [],
        [],
    ];
    private readonly H264Reference?[][][] _ofFields =
    [
        [
            [],
            [],
        ],
        [
            [],
            [],
        ],
    ];
    private H264Reference _current;

    private void Prepare(H264Reference?[][] references)
    {
        _references = references;
        _current = new H264Reference(_picture.Frame, _picture.Fields);
        if (!_isAdaptive)
            return;
        for (int side = 0; side < 2; side++)
        {
            int own = side + 1;
            for (int list = 0; list < 2; list++)
            {
                var fields = new H264Reference?[references[list].Length * 2];
                for (int i = 0; i < references[list].Length; i++)
                    (fields[i * 2], fields[i * 2 + 1]) = (
                        references[list][i]?.FieldOf(own),
                        references[list][i]?.FieldOf(H264Frame.Both - own)
                    );
                _ofFields[side][list] = fields;
            }
        }
    }

    private H264Reference?[] ReferencesOf(int list) => _isAdaptive && _isField ? _ofFields[_row & 1][list] : _references[list];

    private H264Reference ReferenceOf(int list, int index)
    {
        H264Reference?[] references = ReferencesOf(list);
        return index < references.Length && references[index] is { Frame.Samples: not null } reference
            ? reference
            : throw new MalformedFileException("A macroblock of H.264 comes from a picture that is not there.");
    }

    // The picture as the macroblock sees it: one of a field belongs to that field.
    private H264Reference Current => _isAdaptive && _isField ? _current.FieldOf((_row & 1) + 1) : _current;

    private protected void PredictDirect(int parts)
    {
        CountDirect(parts);
        for (int list = 0; list < 2; list++)
        {
            for (int part = 0; part < 4; part++)
                PlaceDirect(list, part);
        }
    }

    private protected void PlaceDirect(int list, int part)
    {
        int at = CacheStart + (part >> 1) * 2 * CacheRow + (part & 1) * 2,
            from = (part >> 1) * 8 + (part & 1) * 2;
        for (int y = 0; y < 2; y++, at += CacheRow, from += 4)
        {
            _indexes[list].AsSpan(at, 2).Fill((sbyte)_directIndexes[list][part]);
            _directVectors[list].AsSpan(from, 2).CopyTo(_vectors[list].AsSpan(at));
        }
    }

    private protected void CountDirect(int parts)
    {
        H264Reference other = ReferenceOf(1, 0);
        if (_slice.IsDirectSpatial)
            CountSpatial(parts, other);
        else
            CountTemporal(parts, other);
    }

    private void CountSpatial(int parts, in H264Reference other)
    {
        Span<int> indexes = stackalloc int[2];
        Span<Vector> vectors = stackalloc Vector[2];
        for (int list = 0; list < 2; list++)
        {
            (int corner, _) = Diagonal(list, CacheStart, 4);
            int index = Least(_indexes[list][CacheStart - 1], Least(_indexes[list][CacheStart - CacheRow], corner));
            indexes[list] = Math.Max(index, NotThere);
            vectors[list] = index < 0 ? default : Expect(list, CacheStart, 4, index);
        }

        if (indexes[0] < 0 && indexes[1] < 0)
            indexes.Clear();
        bool isNear = !other.IsLongTerm;
        for (int part = 0; part < 4; part++)
        {
            if ((parts >> part & 1) == 0)
                continue;
            (_directIndexes[0][part], _directIndexes[1][part]) = (indexes[0], indexes[1]);
            for (int i = 0; i < 4; i++)
            {
                (int x, int y) = PlaceOf(part, i);
                bool isStill = false;
                // Without a vector of its own the block asks no other.
                if (isNear && (indexes[0] == 0 || indexes[1] == 0))
                {
                    (int index, _, Vector vector, _) = Beneath(other, x, y);
                    isStill = index == 0 && vector.X is >= -1 and <= 1 && vector.Y is >= -1 and <= 1;
                }

                for (int list = 0; list < 2; list++)
                {
                    Vector vector = isStill && indexes[list] == 0 ? default : vectors[list];
                    _directVectors[list][((part >> 1) * 2 + (i >> 1)) * 4 + (part & 1) * 2 + (i & 1)] = vector;
                }
            }
        }

        // The least that is not below 0.
        static int Least(int a, int b) => a >= 0 && b >= 0 ? Math.Min(a, b) : Math.Max(a, b);
    }

    // Which block of the other picture a block asks: with coarse motion that at the corner of the macroblock.
    private (int X, int Y) PlaceOf(int part, int i) =>
        _picture.Sequence.HasCoarseDirect
            ? ((part & 1) * 3, (part >> 1) * 3)
            : ((part & 1) * 2 + (i & 1), (part >> 1) * 2 + (i >> 1));

    /// <summary>What the other picture has in the same place (8.4.1.2.1).</summary>
    private (int Index, int Picture, Vector Vector, bool IsOfField) Beneath(in H264Reference other, int x, int y)
    {
        H264Motion motion = other.Frame.Motion;
        int columns = _picture.Columns,
            pair = (_row & ~1) * columns + _column,
            asked = _isField && other.Fields == H264Frame.Bottom ? pair + columns
            : _isField ? pair
            : _block;
        bool isOfField = (motion.Kinds[asked] & H264BlockKind.Field) != 0;
        int block = _block;
        if (_isField && isOfField)
        {
            if (_slice.IsField && other.Frame.IsOfFields)
                block = asked;
        }
        else if (_isField)
        {
            block = pair + (y >> 1) * columns;
            y = 2 * y & 3;
        }
        else if (isOfField)
        {
            long now = _current.Order,
                upper = Math.Abs(other.Frame.OrderOf(H264Frame.Top) - now),
                lower = Math.Abs(other.Frame.OrderOf(H264Frame.Bottom) - now);
            block = pair + (upper < lower ? 0 : columns);
            y = (_row & 1) * 2 + (y >> 1);
        }

        int place = block * 16 + y * 4 + x,
            quarter = block * 4 + QuarterOf(place);
        for (int list = 0; list < 2; list++)
        {
            int index = motion.Indexes[list][quarter];
            if (index >= 0)
                return (index, motion.Pictures[list][quarter], motion.Vectors[list][place], isOfField);
        }

        return (NotThere, NotThere, default, isOfField);
    }

    private void CountTemporal(int parts, in H264Reference other)
    {
        for (int part = 0; part < 4; part++)
        {
            if ((parts >> part & 1) == 0)
                continue;
            for (int i = 0; i < 4; i++)
            {
                (int x, int y) = PlaceOf(part, i);
                (int index, int picture, Vector vector, bool isOfField) = Beneath(other, x, y);
                int first = index < 0 ? 0 : Find(picture, isOfField);
                if (isOfField != _isField)
                    vector = vector with { Y = (short)(_isField ? vector.Y / 2 : vector.Y * 2) };
                H264Reference before = ReferenceOf(0, first);
                (_directIndexes[0][part], _directIndexes[1][part]) = (first, 0);
                int at = ((part >> 1) * 2 + (i >> 1)) * 4 + (part & 1) * 2 + (i & 1);
                if (before.IsLongTerm || ScaleOf(before, other) is not { } scale)
                {
                    (_directVectors[0][at], _directVectors[1][at]) = (vector, default);
                    continue;
                }

                var scaled = new Vector((short)(scale * vector.X + 128 >> 8), (short)(scale * vector.Y + 128 >> 8));
                _directVectors[0][at] = scaled;
                _directVectors[1][at] = new Vector((short)(scaled.X - vector.X), (short)(scaled.Y - vector.Y));
            }
        }
    }

    // Where in the first list the picture is that the other one was made from.
    private int Find(int picture, bool isOfField)
    {
        int fields = !_isField ? H264Frame.Both
            : isOfField ? picture & 3
            : Current.Fields,
            wanted = picture >> 2 << 2 | fields;
        int found = Array.FindIndex(ReferencesOf(0), reference => reference?.Id == wanted);
        return found >= 0
            ? found
            : throw new MalformedFileException("A macroblock of H.264 comes from a picture that is not there.");
    }

    /// <summary>How far a picture lies between two others, in parts of 256; null when those are shown at the same time.</summary>
    private int? ScaleOf(in H264Reference before, in H264Reference after)
    {
        int whole = Math.Clamp(after.Order - before.Order, -128, 127);
        if (whole == 0)
            return null;
        int part = Math.Clamp(Current.Order - before.Order, -128, 127),
            inverse = (16384 + Math.Abs(whole / 2)) / whole;
        return Math.Clamp(part * inverse + 32 >> 6, -1024, 1023);
    }
}
