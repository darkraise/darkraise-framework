using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Video.H264;

/// <content>Reads the coefficients of a macroblock (ITU-T H.264, 7.3.5.3 and 9.2).</content>
internal sealed partial class H264SliceDecoder
{
    // Kinds of blocks as the contexts count them (table 9-42); those of the colours of 4:4:4 come behind.
    private const int WholeFirst = 0;
    private const int WholeRest = 1;
    private const int Small = 2;
    private const int ColorFirst = 3;
    private const int ColorRest = 4;
    private const int Large = 5;

    // Where in the flags of a macroblock those stand that belong to no block.
    private const int FirstOfPlanes = 48;

    // For each plane 16 blocks of 16 coefficients in the order of the stream, or 4 of 64. Those of colours that are smaller than
    // the brightness stand row by row.
    private readonly int[] _coefficients = new int[3 * 256];

    // Which blocks have coefficients; of 64 only the first of four.
    private ulong _filled;

    private readonly int[] _colorQuantizers = new int[2];
    private bool _isPlain;

    // The factors of the planes: of the first two dimensions the plane is told by three lists of intra and three of inter ones.
    private int[][] _scales4 = [];
    private int[][] _scales8 = [];

    private void BeginResidual()
    {
        _filled = 0;
        int finer = 6 * (_picture.Sequence.Depth - 8);
        for (int color = 0; color < 2; color++)
            _colorQuantizers[color] = ColorQuantizer(_quantizer, _slice.Set.ColorOffsets[color], finer) + finer;
        _isPlain = _picture.Sequence.CanBypass && _quantizer + finer == 0;
    }

    /// <summary>The quantizer of a colour for that of the brightness (8.5.8).</summary>
    internal static int ColorQuantizer(int quantizer, int offset, int finer)
    {
        int index = Math.Clamp(quantizer + offset, -finer, 51);
        return index < 0 ? index : H264Tables.ColorQuantizers[index];
    }

    private void ReadResidual(int pattern)
    {
        int finer = 6 * (_picture.Sequence.Depth - 8),
            chroma = _picture.Sequence.Chroma;
        ReadPlane(0, pattern, _quantizer + finer);
        if (chroma == 3)
        {
            ReadPlane(1, pattern, _colorQuantizers[0]);
            ReadPlane(2, pattern, _colorQuantizers[1]);
        }
        else if (chroma != 0 && pattern >> 4 != 0)
        {
            int blocks = chroma == 1 ? 4 : 8;
            ReadColorFirsts(1, blocks);
            ReadColorFirsts(2, blocks);
            if (pattern >> 4 != 2)
                return;
            for (int plane = 1; plane <= 2; plane++)
            {
                for (int i = 0; i < blocks; i++)
                    ReadBlock(ColorRest, plane, i, i & 1, i >> 1, 15, _colorQuantizers[plane - 1]);
            }
        }
    }

    private int ListOf(int plane) => (_kind & H264BlockKind.Intra) != 0 ? plane : plane + 3;

    // Reads the brightness, or a colour that is coded like it.
    private void ReadPlane(int plane, int pattern, int quantizer)
    {
        // The kinds of the three planes lie 0, 6 and 10 apart, except those of the large blocks.
        int kinds = plane == 0 ? 0 : 2 + 4 * plane;
        bool isWhole = (_kind & H264BlockKind.Intra16) != 0;
        if (isWhole)
            ReadFirsts(plane, kinds + WholeFirst, quantizer);
        for (int part = 0; part < 4; part++)
        {
            if ((pattern >> part & 1) == 0)
                continue;
            if ((_kind & H264BlockKind.Large) != 0)
            {
                ReadLargeBlock(plane, part, Large + 4 * plane, quantizer);
                continue;
            }

            for (int i = part * 4; i < part * 4 + 4; i++)
            {
                int place = H264Blocks.Places[i];
                ReadBlock(kinds + (isWhole ? WholeRest : Small), plane, i, place & 3, place >> 2, isWhole ? 15 : 16, quantizer);
            }
        }
    }

    private void ReadFirsts(int plane, int kind, int quantizer)
    {
        Span<int> places = stackalloc int[16],
            values = stackalloc int[16],
            firsts = stackalloc int[16];
        firsts.Clear();
        int found = Read(kind, plane, 0, 0, 16, places, values, FirstOfPlanes + plane);
        if (found == 0)
            return;
        ReadOnlySpan<byte> scan = _isField ? H264Tables.Field4 : H264Tables.ZigZag4;
        for (int n = 0; n < found; n++)
            firsts[scan[places[n]]] = values[n];
        if (!_isPlain)
            H264Transform.TurnFirst(firsts, _scales4[ListOf(plane)][quantizer * 16]);
        for (int i = 0; i < 16; i++)
            SetFirst(plane, i, firsts[H264Blocks.Places[i]]);
    }

    private void SetFirst(int plane, int block, int value)
    {
        if (value == 0)
            return;
        _coefficients[plane * 256 + block * 16] = value;
        _filled |= 1UL << plane * 16 + block;
    }

    private void ReadColorFirsts(int plane, int blocks)
    {
        // How the coefficients stand in two columns, by the order of the stream.
        ReadOnlySpan<byte> placesOf8 = [0, 2, 1, 4, 6, 3, 5, 7];
        Span<int> places = stackalloc int[8],
            values = stackalloc int[8],
            firsts = stackalloc int[8];
        firsts.Clear();
        int found = Read(ColorFirst, plane, 0, 0, blocks, places, values, FirstOfPlanes + plane);
        if (found == 0)
            return;
        for (int n = 0; n < found; n++)
            firsts[blocks == 4 ? places[n] : placesOf8[places[n]]] = values[n];
        if (!_isPlain)
        {
            int[] scales = _scales4[ListOf(plane)];
            int quantizer = _colorQuantizers[plane - 1];
            if (blocks == 4)
                H264Transform.TurnFour(firsts, scales[quantizer * 16]);
            else
                H264Transform.TurnEight(firsts, scales[(quantizer + 3) * 16]);
        }

        for (int i = 0; i < blocks; i++)
            SetFirst(plane, i, firsts[i]);
    }

    private void ReadBlock(int kind, int plane, int block, int x, int y, int count, int quantizer)
    {
        Span<int> places = stackalloc int[16],
            values = stackalloc int[16];
        int found = Read(kind, plane, x, y, count, places, values, -1);
        if (found == 0)
            return;
        int bit = plane * 16 + y * 4 + x;
        _picture.Coded[_block] |= 1UL << bit;
        if (plane == 0)
            _picture.Filled[_block] |= (ushort)(1 << bit);
        _filled |= 1UL << plane * 16 + block;
        ReadOnlySpan<byte> scan = _isField ? H264Tables.Field4 : H264Tables.ZigZag4;
        ReadOnlySpan<int> scales = _scales4[ListOf(plane)].AsSpan(quantizer * 16, 16);
        Span<int> target = _coefficients.AsSpan(plane * 256 + block * 16, 16);
        // Without its first one a block has 15.
        int first = 16 - count;
        for (int n = 0; n < found; n++)
        {
            int place = scan[places[n] + first];
            target[place] = _isPlain ? values[n] : values[n] * scales[place] + 8 >> 4;
        }
    }

    private void ReadLargeBlock(int plane, int part, int kind, int quantizer)
    {
        Span<int> places = stackalloc int[64],
            values = stackalloc int[64];
        ReadOnlySpan<byte> scan = _isField ? H264Tables.Field8 : H264Tables.ZigZag8;
        int[] list = _scales8[plane * 2 + ((_kind & H264BlockKind.Intra) != 0 ? 0 : 1)];
        ReadOnlySpan<int> scales = list.AsSpan(quantizer * 64, 64);
        Span<int> target = _coefficients.AsSpan(plane * 256 + part * 64, 64);
        int x = (part & 1) * 2,
            y = (part >> 1) * 2,
            all = 0;
        // Codes tell every fourth coefficient of the block at once, as if there were four small ones.
        int turns = _isArithmetic ? 1 : 4;
        for (int turn = 0; turn < turns; turn++)
        {
            int found = _isArithmetic
                ? Read(kind, plane, x, y, 64, places, values, -1)
                : Read(kind, plane, x + (turn & 1), y + (turn >> 1), 16, places, values, -1);
            all += found;
            for (int n = 0; n < found; n++)
            {
                int place = scan[places[n] * turns + turn];
                target[place] = _isPlain ? values[n] : values[n] * scales[place] + 32 >> 6;
            }
        }

        if (all == 0)
            return;
        int bits = 0b110011 << y * 4 + x;
        _picture.Coded[_block] |= (ulong)bits << plane * 16;
        if (plane == 0)
            _picture.Filled[_block] |= (ushort)bits;
        _filled |= 1UL << plane * 16 + part * 4;
    }

    // Gives the places and values of the coefficients from the last to the first.
    private int Read(int kind, int plane, int x, int y, int count, Span<int> places, Span<int> values, int flag)
    {
        if (_isArithmetic)
        {
            // Of large blocks the pattern says that they have some, unless there are such ones of colours too.
            bool isTold = kind != Large || _picture.Sequence.Chroma == 3;
            if (isTold && !ReadCoded(kind, plane, x, y, flag))
                return 0;
            if (flag >= 0)
                _picture.Coded[_block] |= 1UL << flag;
            return ReadCoefficientsArithmetic(kind, count, places, values);
        }

        int table =
            kind == ColorFirst
                ? count == 4
                    ? 4
                    : 5
                : ExpectedCount(plane, x, y) switch
                {
                    < 2 => 0,
                    < 4 => 1,
                    < 8 => 2,
                    _ => 3,
                };
        int found = ReadCoefficientsCode(table, count, places, values);
        // The first ones of a whole macroblock count for no block.
        if (flag < 0)
            _picture.Counts[_block * H264Picture.BlocksOfAll + plane * 16 + y * 4 + x] = (byte)found;
        return found;
    }

    private int ExpectedCount(int plane, int x, int y)
    {
        int own = _block * H264Picture.BlocksOfAll + plane * 16 + y * 4 + x;
        byte[] counts = _picture.Counts;
        int left,
            above;
        if (x > 0)
            left = counts[own - 1];
        else
        {
            (int block, int place) = LeftBlock(plane, y);
            left = block < 0 ? NotThere : counts[block * H264Picture.BlocksOfAll + plane * 16 + place];
        }

        if (y > 0)
            above = counts[own - 4];
        else
            above = _above < 0 ? NotThere : counts[_above * H264Picture.BlocksOfAll + plane * 16 + LastRowOf(plane) * 4 + x];
        return left < 0 ? Math.Max(above, 0)
            : above < 0 ? left
            : left + above + 1 >> 1;
    }

    private int ReadCoefficientsCode(int table, int count, Span<int> places, Span<int> values)
    {
        int code = H264Vlc.CoeffTokens[table].Read(_bits),
            found = code >> 2,
            ones = code & 3;
        if (found == 0)
            return 0;
        if (found > count)
            throw new MalformedFileException("A block of H.264 has more coefficients than fit.");
        int length = found > 10 && ones < 3 ? 1 : 0;
        for (int n = 0; n < found; n++)
        {
            if (n < ones)
            {
                values[n] = _bits.ReadFlag() ? -1 : 1;
                continue;
            }

            const int Escape = 15,
                MostPrefix = 25;
            int prefix = BitOperations.LeadingZeroCount(_bits.Peek());
            if (prefix > MostPrefix)
                throw new MalformedFileException("A coefficient of H.264 is too long.");
            _bits.Skip(prefix + 1);
            int value = Math.Min(Escape, prefix) << length,
                rest = prefix >= Escape ? prefix - 3
                : prefix == 14 && length == 0 ? 4
                : length;
            value += (int)_bits.Read(rest);
            if (prefix >= Escape && length == 0)
                value += 15;
            if (prefix > Escape)
                value += (1 << prefix - 3) - 4096;
            // After fewer than three ones the next cannot be another.
            if (n == ones && ones < 3)
                value += 2;
            values[n] = (value & 1) == 0 ? value + 2 >> 1 : -value - 1 >> 1;
            if (length == 0)
                length = 1;
            if (Math.Abs(values[n]) > 3 << length - 1 && length < 6)
                length++;
        }

        int zeros = 0;
        if (found < count)
        {
            H264Vlc[] tables =
                count == 4 ? H264Vlc.TotalZerosOf4
                : count == 8 ? H264Vlc.TotalZerosOf8
                : H264Vlc.TotalZeros;
            zeros = tables[found - 1].Read(_bits);
        }

        int place = found - 1 + zeros;
        if (place >= count)
            throw new MalformedFileException("A block of H.264 has more coefficients than fit.");
        for (int n = 0; n < found; n++)
        {
            places[n] = place--;
            if (zeros == 0 || n == found - 1)
                continue;
            int run = H264Vlc.RunBefore[Math.Min(zeros, 7) - 1].Read(_bits);
            if (run > zeros)
                throw new MalformedFileException("A block of H.264 has more coefficients than fit.");
            (place, zeros) = (place - run, zeros - run);
        }

        return found;
    }
}
