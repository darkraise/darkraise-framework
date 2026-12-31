using Darkraise.Imaging;

namespace Darkraise.Audio.Vorbis;

// Floor type 1 (Vorbis I specification, section 7).
internal sealed class VorbisFloor
{
    private const int MostHeight = 0x7FFF;

    private static readonly float[] InverseDb = BuildInverseDb();

    private readonly int[] _partitionClass;
    private readonly int[] _classDimensions;
    private readonly int[] _classSubclasses;
    private readonly int[] _classMasterbook;
    private readonly int[][] _subclassBooks;
    private readonly int _multiplier;
    private readonly int[] _x;
    private readonly int[] _sorted;
    private readonly int[] _low;
    private readonly int[] _high;
    private readonly int _range;
    private readonly int _yBits;

    private VorbisFloor(
        int[] partitionClass,
        int[] classDimensions,
        int[] classSubclasses,
        int[] classMasterbook,
        int[][] subclassBooks,
        int multiplier,
        int[] x
    )
    {
        _partitionClass = partitionClass;
        _classDimensions = classDimensions;
        _classSubclasses = classSubclasses;
        _classMasterbook = classMasterbook;
        _subclassBooks = subclassBooks;
        _multiplier = multiplier;
        _x = x;
        _range = multiplier switch
        {
            1 => 256,
            2 => 128,
            3 => 86,
            _ => 64,
        };
        _yBits = VorbisBits.ILog(_range - 1);
        _sorted = [.. Enumerable.Range(0, x.Length).OrderBy(i => x[i])];
        _low = new int[x.Length];
        _high = new int[x.Length];
        for (int i = 2; i < x.Length; i++)
        {
            int low = 0;
            int high = 1;
            for (int j = 0; j < i; j++)
            {
                if (x[j] < x[i] && x[j] > x[low])
                    low = j;
                if (x[j] > x[i] && x[j] < x[high])
                    high = j;
            }

            _low[i] = low;
            _high[i] = high;
        }
    }

    public int Values => _x.Length;

    public static VorbisFloor Read(VorbisBits bits, int books)
    {
        int type = (int)bits.Read(16);
        if (type == 0)
            throw new UnsupportedFormatException("Vorbis floor type 0 is not supported.");
        if (type != 1)
            throw new MalformedFileException($"the Vorbis setup header declares floor type {type}.");
        int partitions = (int)bits.Read(5);
        var partitionClass = new int[partitions];
        int maximumClass = -1;
        for (int i = 0; i < partitions; i++)
        {
            partitionClass[i] = (int)bits.Read(4);
            maximumClass = Math.Max(maximumClass, partitionClass[i]);
        }

        var dimensions = new int[maximumClass + 1];
        var subclasses = new int[maximumClass + 1];
        var masterbooks = new int[maximumClass + 1];
        var subclassBooks = new int[maximumClass + 1][];
        for (int i = 0; i <= maximumClass; i++)
        {
            dimensions[i] = (int)bits.Read(3) + 1;
            subclasses[i] = (int)bits.Read(2);
            if (subclasses[i] != 0)
            {
                masterbooks[i] = (int)bits.Read(8);
                if (masterbooks[i] >= books)
                    throw new MalformedFileException("a Vorbis floor names a codebook that does not exist.");
            }

            subclassBooks[i] = new int[1 << subclasses[i]];
            for (int j = 0; j < subclassBooks[i].Length; j++)
            {
                subclassBooks[i][j] = (int)bits.Read(8) - 1;
                if (subclassBooks[i][j] >= books)
                    throw new MalformedFileException("a Vorbis floor names a codebook that does not exist.");
            }
        }

        int multiplier = (int)bits.Read(2) + 1;
        int rangeBits = (int)bits.Read(4);
        var x = new List<int> { 0, 1 << rangeBits };
        foreach (int cls in partitionClass)
        {
            for (int j = 0; j < dimensions[cls]; j++)
            {
                x.Add((int)bits.Read(rangeBits));
                if (x.Count > 65)
                    throw new MalformedFileException("a Vorbis floor declares more than 65 points.");
            }
        }

        if (x.Distinct().Count() != x.Count)
            throw new MalformedFileException("a Vorbis floor declares two points at one position.");
        return new VorbisFloor(partitionClass, dimensions, subclasses, masterbooks, subclassBooks, multiplier, [.. x]);
    }

    // Reads the floor of one channel and renders its curve over curve's length; false when the channel is unused, or
    // when the packet ends inside the floor.
    public bool Decode(VorbisBits bits, VorbisCodebook[] books, int[] y, bool[] step2, float[] curve, int length)
    {
        if (!bits.ReadFlag())
            return false;
        y[0] = (int)bits.Read(_yBits);
        y[1] = (int)bits.Read(_yBits);
        int offset = 2;
        for (int i = 0; i < _partitionClass.Length; i++)
        {
            int cls = _partitionClass[i];
            int cdim = _classDimensions[cls];
            int cbits = _classSubclasses[cls];
            int csub = (1 << cbits) - 1;
            int cval = 0;
            if (cbits > 0)
            {
                cval = books[_classMasterbook[cls]].Decode(bits);
                if (cval < 0)
                    return false;
            }

            for (int j = 0; j < cdim; j++)
            {
                int book = _subclassBooks[cls][cval & csub];
                cval >>= cbits;
                if (book >= 0)
                {
                    int value = books[book].Decode(bits);
                    if (value < 0)
                        return false;
                    y[offset + j] = value;
                }
                else
                {
                    y[offset + j] = 0;
                }
            }

            offset += cdim;
        }

        if (bits.EndOfPacket)
            return false;

        // Amplitude synthesis (section 7.2.4, step 1).
        step2[0] = step2[1] = true;
        for (int i = 2; i < _x.Length; i++)
        {
            int low = _low[i];
            int high = _high[i];
            int predicted = RenderPoint(_x[low], y[low], _x[high], y[high], _x[i]);
            int value = y[i];
            int highRoom = _range - predicted;
            int lowRoom = predicted;
            int room = (highRoom < lowRoom ? highRoom : lowRoom) * 2;
            if (value != 0)
            {
                step2[low] = step2[high] = step2[i] = true;
                int height;
                if (value >= room)
                    height = highRoom > lowRoom ? value - lowRoom + predicted : predicted - value + highRoom - 1;
                else
                    height = (value & 1) != 0 ? predicted - ((value + 1) / 2) : predicted + (value / 2);
                // Damaged sound may tell any height. Those that no floor has are cut as libvorbis does, so that no sum overflows.
                y[i] = height & MostHeight;
            }
            else
            {
                step2[i] = false;
                y[i] = predicted;
            }
        }

        // Curve synthesis (step 2), in order of position.
        int lx = 0;
        int ly = HeightOf(_sorted[0]);
        int hx = 0;
        int hy = 0;
        for (int s = 1; s < _sorted.Length; s++)
        {
            int i = _sorted[s];
            if (!step2[i])
                continue;
            hy = HeightOf(i);
            hx = _x[i];
            RenderLine(lx, ly, hx, hy, curve, length);
            lx = hx;
            ly = hy;
        }

        if (hx < length)
            RenderLine(hx, hy, length, hy, curve, length);
        return true;

        int HeightOf(int point) => Math.Min(y[point] * _multiplier, InverseDb.Length - 1);
    }

    private static int RenderPoint(int x0, int y0, int x1, int y1, int x)
    {
        int dy = y1 - y0;
        int adx = x1 - x0;
        int err = Math.Abs(dy) * (x - x0);
        int off = err / adx;
        return dy < 0 ? y0 - off : y0 + off;
    }

    private static void RenderLine(int x0, int y0, int x1, int y1, float[] curve, int length)
    {
        int dy = y1 - y0;
        int adx = x1 - x0;
        if (adx <= 0)
            return;
        int ady = Math.Abs(dy);
        int b = dy / adx;
        int sy = dy < 0 ? b - 1 : b + 1;
        int x = x0;
        int y = y0;
        int err = 0;
        ady -= Math.Abs(b) * adx;
        int end = Math.Min(x1, length);
        if (x < end)
            curve[x] = InverseDb[Math.Clamp(y, 0, 255)];
        for (x = x0 + 1; x < end; x++)
        {
            err += ady;
            if (err >= adx)
            {
                err -= adx;
                y += sy;
            }
            else
            {
                y += b;
            }

            curve[x] = InverseDb[Math.Clamp(y, 0, 255)];
        }
    }

    // The specification's floor1_inverse_dB_table: 256 steps of 7/256 of a decade, ending at 1.
    private static float[] BuildInverseDb()
    {
        var table = new float[256];
        for (int i = 0; i < 256; i++)
            table[i] = (float)Math.Pow(10, 7.0 * (i - 255) / 256);
        return table;
    }
}
