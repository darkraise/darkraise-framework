using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Video.H264;

/// <summary>Shares the macroblocks of a picture out among groups of slices (ITU-T H.264, 8.2.2).</summary>
internal sealed class H264Groups
{
    private const int Interleaved = 0;
    private const int Dispersed = 1;
    private const int Rectangles = 2;
    private const int BoxOut = 3;
    private const int Raster = 4;
    private const int Wipe = 5;

    private int _kind;
    private int _count;
    private int[] _first = [];
    private int[] _last = [];
    private int _direction;
    private long _rate;
    private byte[] _told = [];

    private byte[]? _shared;
    private (int Columns, int Rows, uint Cycle) _sharedFor;

    internal static H264Groups Read(H264Bits bits, int count)
    {
        // A unit is a macroblock, or two of a frame that may be coded in fields.
        const int MostUnits = 1 << 20;
        var groups = new H264Groups { _count = count, _kind = bits.ReadUnsigned(6) };
        switch (groups._kind)
        {
            case Interleaved:
                groups._last = new int[count];
                for (int i = 0; i < count; i++)
                    groups._last[i] = bits.ReadUnsigned(MostUnits) + 1;
                break;
            case Rectangles:
                (groups._first, groups._last) = (new int[count - 1], new int[count - 1]);
                for (int i = 0; i < count - 1; i++)
                    (groups._first[i], groups._last[i]) = (bits.ReadUnsigned(MostUnits), bits.ReadUnsigned(MostUnits));
                break;
            case BoxOut or Raster or Wipe:
                if (count != 2)
                    throw new MalformedFileException("H.264 has another number of groups of slices than their kind has.");
                groups._direction = (int)bits.Read(1);
                groups._rate = bits.ReadUnsigned(MostUnits) + 1;
                break;
            case > Wipe:
                groups._told = new byte[bits.ReadUnsigned(MostUnits) + 1];
                int length = BitOperations.Log2((uint)count - 1) + 1;
                for (int i = 0; i < groups._told.Length; i++)
                    groups._told[i] = (byte)Math.Min((int)bits.Read(length), count - 1);
                break;
        }

        return groups;
    }

    /// <summary>How many bits a slice has that tells how far the groups have changed.</summary>
    internal int CycleBits(int units)
    {
        if (_kind is not (BoxOut or Raster or Wipe))
            return 0;
        long steps = (units + _rate - 1) / _rate;
        return BitOperations.Log2((ulong)steps) + 1;
    }

    /// <summary>Tells the group of each unit.</summary>
    internal byte[] Share(int columns, int rows, uint cycle)
    {
        // All slices of a picture ask for the same.
        (int, int, uint) wanted = (columns, rows, cycle);
        if (_shared is null || _sharedFor != wanted)
            (_shared, _sharedFor) = (Count(columns, rows, cycle), wanted);
        return _shared;
    }

    private byte[] Count(int columns, int rows, uint cycle)
    {
        int size = columns * rows,
            ofFirst = (int)Math.Min(cycle * _rate, size),
            ofUpper = _direction == 1 ? size - ofFirst : ofFirst;
        var units = new byte[size];
        switch (_kind)
        {
            case Interleaved:
                for (int at = 0, group = 0; at < size; at += _last[group], group = (group + 1) % _count)
                    units.AsSpan(at, Math.Min(_last[group], size - at)).Fill((byte)group);
                break;
            case Dispersed:
                for (int i = 0; i < size; i++)
                    units[i] = (byte)((i % columns + i / columns * _count / 2) % _count);
                break;
            case Rectangles:
                units.AsSpan().Fill((byte)(_count - 1));
                for (int group = _count - 2; group >= 0; group--)
                {
                    int last = Math.Min(_last[group], size - 1);
                    for (int y = _first[group] / columns; y <= last / columns; y++)
                    {
                        for (int x = _first[group] % columns; x <= last % columns; x++)
                            units[y * columns + x] = (byte)group;
                    }
                }

                break;
            case BoxOut:
                GrowFromMiddle(units, columns, rows, ofFirst);
                break;
            case Raster:
                units.AsSpan(0, ofUpper).Fill((byte)_direction);
                units.AsSpan(ofUpper).Fill((byte)(1 - _direction));
                break;
            case Wipe:
                for (int i = 0; i < size; i++)
                    units[i % rows * columns + i / rows] = (byte)(i < ofUpper ? _direction : 1 - _direction);
                break;
            default:
                _told.AsSpan(0, Math.Min(_told.Length, size)).CopyTo(units);
                break;
        }

        return units;
    }

    private void GrowFromMiddle(byte[] units, int columns, int rows, int count)
    {
        units.AsSpan().Fill(1);
        int x = (columns - _direction) / 2,
            y = (rows - _direction) / 2,
            left = x,
            right = x,
            top = y,
            bottom = y,
            stepX = _direction - 1,
            stepY = _direction;
        while (count > 0)
        {
            if (units[y * columns + x] == 1)
            {
                units[y * columns + x] = 0;
                count--;
            }

            if (stepX == -1 && x == left)
            {
                x = left = Math.Max(left - 1, 0);
                (stepX, stepY) = (0, 2 * _direction - 1);
            }
            else if (stepX == 1 && x == right)
            {
                x = right = Math.Min(right + 1, columns - 1);
                (stepX, stepY) = (0, 1 - 2 * _direction);
            }
            else if (stepY == -1 && y == top)
            {
                y = top = Math.Max(top - 1, 0);
                (stepX, stepY) = (1 - 2 * _direction, 0);
            }
            else if (stepY == 1 && y == bottom)
            {
                y = bottom = Math.Min(bottom + 1, rows - 1);
                (stepX, stepY) = (2 * _direction - 1, 0);
            }
            else
                (x, y) = (x + stepX, y + stepY);
        }
    }
}
