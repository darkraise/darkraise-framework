using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Formats.Raw.LibRaw;

// Writes a lossless CRX stream of four planes of 14 bits. The wavelet is taken over a whole plane and each tile gets its part
// of every band, with one line and column of its neighbours: a decoder that is wrong at a tile's edge cannot give the
// picture back. Every band is coded as coefficients. Tiles are multiples of 8 samples of a plane, but for the last ones.
internal static class CrxWriter
{
    private const int Middle = 1 << 13;
    private const int MostShift = 15;
    private const int LongestRun = 40;
    private const int EscapeBits = 21;
    private const int LongestQuantizerRun = 22;
    private const int QuantizerEscapeBits = 8;

    // Quantiser 4 is a step of 1.
    private const uint BandFlags = 4 << 19;

    private static ReadOnlySpan<byte> StepBits =>
        [0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 9, 10, 11, 12, 13, 14, 15];

    // Steps of 1, 2 and 4.
    private static ReadOnlySpan<int> Quantizers => [4, 10, 16];

    // sample: of the picture's column and row, below 16384. changesQuantizer: every line of a band has another quantiser than
    // the one before; the coefficients must be multiples of 4, as those of one level are when the samples are of 256.
    public static (CrxFile File, byte[] Bytes) Write(
        int width,
        int height,
        int tileWidth,
        int tileHeight,
        int levels,
        Func<int, int, int> sample,
        bool changesQuantizer = false
    )
    {
        int columns = (width + tileWidth - 1) / tileWidth;
        int rows = (height + tileHeight - 1) / tileHeight;
        int[][][,] planes = [.. Enumerable.Range(0, 4).Select(plane => Transform(PlaneOf(sample, plane, width, height), levels))];
        List<byte> table = [];
        List<byte> data = [];
        for (int tile = 0; tile < columns * rows; tile++)
        {
            int x = tile % columns * (tileWidth / 2);
            int y = tile / columns * (tileHeight / 2);
            (int, int) across = (x, Math.Min(tileWidth, width - 2 * x) / 2);
            (int, int) down = (y, Math.Min(tileHeight, height - 2 * y) / 2);
            List<byte> entries = [];
            int tileStart = data.Count;
            for (int plane = 0; plane < 4; plane++)
            {
                List<byte> bandEntries = [];
                int planeStart = data.Count;
                for (int band = 0; band < planes[plane].Length; band++)
                {
                    int level = band == 0 ? levels : levels - (band - 1) / 3;
                    bool isRight = band > 0 && (band - 1) % 3 != 1;
                    bool isLower = band > 0 && (band - 1) % 3 != 0;
                    int[,] whole = planes[plane][band];
                    byte[] coded = Code(
                        Part(whole, Range(down, level, isLower, 0), Range(across, level, isRight, 1)),
                        changesQuantizer
                    );
                    Entry(bandEntries, 0xFF03, coded.Length, (uint)band << 28 | (changesQuantizer ? 1u << 27 : 0) | BandFlags);
                    data.AddRange(coded);

                    (int, int) Range((int Start, int Size) tileRange, int bandLevel, bool isHigh, int dimension) =>
                        RangeOf(tileRange, bandLevel, isHigh, whole.GetLength(dimension));
                }

                Entry(entries, 0xFF02, data.Count - planeStart, (uint)plane << 28);
                entries.AddRange(bandEntries);
            }

            Entry(table, 0xFF01, data.Count - tileStart, (uint)tile << 16);
            table.AddRange(entries);
        }

        byte[] header = new byte[52];
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(4), 0x100);
        int[] numbers = [width, height, tileWidth, tileHeight];
        for (int i = 0; i < numbers.Length; i++)
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(8 + 4 * i), numbers[i]);
        header[24] = 14;
        header[25] = 4 << 4;
        header[26] = (byte)levels;
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(28), table.Count);
        byte[] bytes = [.. table, .. data];
        return (new CrxFile(new RawStream(0, bytes.Length, 14), header), bytes);
    }

    private static void Entry(List<byte> table, ushort mark, int length, uint value)
    {
        byte[] entry = new byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(entry, mark);
        BinaryPrimitives.WriteUInt16BigEndian(entry.AsSpan(2), 8);
        BinaryPrimitives.WriteInt32BigEndian(entry.AsSpan(4), length);
        BinaryPrimitives.WriteUInt32BigEndian(entry.AsSpan(8), value);
        table.AddRange(entry);
    }

    private static int[,] PlaneOf(Func<int, int, int> sample, int plane, int width, int height)
    {
        int[,] samples = new int[height / 2, width / 2];
        for (int y = 0; y < height / 2; y++)
        {
            for (int x = 0; x < width / 2; x++)
                samples[y, x] = sample(2 * x + (plane & 1), 2 * y + (plane >> 1)) - Middle;
        }

        return samples;
    }

    // The lowest band, then for each level, the coarsest first, the right, the lower and the diagonal one.
    private static int[][,] Transform(int[,] plane, int levels)
    {
        List<int[,]> bands = [];
        for (int level = 0; level < levels; level++)
        {
            (int[,] upper, int[,] lower) = Split(plane);
            (int[,] lowest, int[,] right) = Split(Turned(upper));
            (int[,] lowerLeft, int[,] diagonal) = Split(Turned(lower));
            bands.InsertRange(0, [Turned(right), Turned(lowerLeft), Turned(diagonal)]);
            plane = Turned(lowest);
        }

        return [plane, .. bands];
    }

    private static int[,] Turned(int[,] plane)
    {
        int[,] turned = new int[plane.GetLength(1), plane.GetLength(0)];
        for (int y = 0; y < turned.GetLength(0); y++)
        {
            for (int x = 0; x < turned.GetLength(1); x++)
                turned[y, x] = plane[x, y];
        }

        return turned;
    }

    // The reversible 5/3 filter of JPEG 2000 over the columns.
    private static (int[,] Low, int[,] High) Split(int[,] plane)
    {
        int rows = plane.GetLength(0);
        int[,] low = new int[(rows + 1) / 2, plane.GetLength(1)];
        int[,] high = new int[rows / 2, plane.GetLength(1)];
        for (int x = 0; x < plane.GetLength(1); x++)
        {
            for (int y = 0; y < rows / 2; y++)
                high[y, x] = plane[2 * y + 1, x] - ((plane[2 * y, x] + plane[2 * y + 2 < rows ? 2 * y + 2 : 2 * y, x]) >> 1);
            for (int y = 0; y < (rows + 1) / 2; y++)
            {
                int above = high[Math.Max(y - 1, 0), x];
                int below = high[Math.Min(y, rows / 2 - 1), x];
                low[y, x] = plane[2 * y, x] + ((above + below + 2) >> 2);
            }
        }

        return (low, high);
    }

    private static (int Start, int Size) RangeOf((int Start, int Size) tile, int level, bool isHigh, int whole)
    {
        int size = tile.Size;
        for (int i = 1; i < level; i++)
            size = (size + 1) >> 1;
        size = level == 0 ? size : (isHigh ? size : size + 1) >> 1;
        int start = tile.Start >> level;
        int end = start + size;
        if (level > 0 && end < whole)
            end++;
        if (isHigh && start > 0)
            start--;
        return (start, end - start);
    }

    private static int[,] Part(int[,] band, (int Start, int Size) rows, (int Start, int Size) columns)
    {
        int[,] part = new int[rows.Size, columns.Size];
        for (int y = 0; y < rows.Size; y++)
        {
            for (int x = 0; x < columns.Size; x++)
                part[y, x] = band[rows.Start + y, columns.Start + x];
        }

        return part;
    }

    private static byte[] Code(int[,] band, bool changesQuantizer)
    {
        var bits = new BitWriter();
        int width = band.GetLength(1);
        int[] shifts = new int[width + 1];
        int shift = 0;
        int state = 0;
        int quantizer = Quantizers[0];
        int quantizerShift = 0;
        for (int y = 0; y < band.GetLength(0); y++)
        {
            if (changesQuantizer)
            {
                int next = Quantizers[(y + 1) % Quantizers.Length];
                uint change = Zigzag(next - quantizer);
                WriteCode(bits, change, quantizerShift, LongestQuantizerRun, QuantizerEscapeBits);
                quantizerShift = Next(quantizerShift, (int)change);
                quantizer = next;
                for (int x = 0; x < width; x++)
                    band[y, x] >>= (quantizer - 4) / 6;
            }

            for (int x = 0; x < width; x++)
            {
                bool isAfterRun = false;
                if (x < width - 1 && Above(x) == 0 && Above(x + 1) == 0 && (x == 0 || band[y, x - 1] == 0))
                {
                    int run = 0;
                    while (x + run < width && band[y, x + run] == 0)
                        shifts[x + run++] = 0;
                    WriteRun(bits, run, width - x, ref state);
                    x += run;
                    if (x == width)
                        break;
                    isAfterRun = true;
                }

                int value = band[y, x];
                uint code = Zigzag(value) - (isAfterRun ? 1u : 0);
                WriteCode(bits, code, shift, LongestRun, EscapeBits);
                shift = Next(shift, (int)code);
                bool isFree = y > 0 && x < width - 1;
                shift = isFree && shifts[x + 1] - shift > 1 ? shift + 1 : Math.Min(shift, MostShift);
                shifts[x] = shift;
            }

            int Above(int x) => y == 0 ? 0 : band[y - 1, x];
        }

        return bits.ToArray();
    }

    private static uint Zigzag(int value) => (uint)(value << 1 ^ value >> 31);

    private static int Next(int shift, int code)
    {
        int scaled = code >> shift;
        int fewer = code < (1 << shift) / 2 ? 1 : 0;
        return shift - fewer + (scaled > 2 ? 1 : 0) + (scaled > 5 ? 1 : 0);
    }

    private static void WriteRun(BitWriter bits, int run, int length, ref int state)
    {
        if (run == 0)
        {
            bits.Write(0, 1);
            return;
        }

        bits.Write(1, 1);
        int coded = 1;
        while (run == length ? coded < length : run - coded >= 1 << StepBits[state])
        {
            bits.Write(1, 1);
            coded += 1 << StepBits[state];
            if (coded > length)
                return;
            state = Math.Min(state + 1, StepBits.Length - 1);
        }

        if (run == length)
            return;
        bits.Write(0, 1);
        bits.Write((uint)(run - coded), StepBits[state]);
        state = Math.Max(state - 1, 0);
    }

    private static void WriteCode(BitWriter bits, uint code, int shift, int longestRun, int escapeBits)
    {
        int zeros = (int)(code >> shift);
        bool isEscaped = zeros > longestRun;
        bits.Write(0, isEscaped ? longestRun + 1 : zeros);
        bits.Write(1, 1);
        bits.Write(isEscaped ? code : code & (uint)((1 << shift) - 1), isEscaped ? escapeBits : shift);
    }

    private sealed class BitWriter
    {
        private readonly List<byte> _bytes = [];
        private int _free;

        public void Write(uint value, int count)
        {
            while (count-- > 0)
            {
                if (_free == 0)
                {
                    _bytes.Add(0);
                    _free = 8;
                }

                _free--;
                if (count < 32 && (value >> count & 1) != 0)
                    _bytes[^1] |= (byte)(1 << _free);
            }
        }

        public byte[] ToArray() => [.. _bytes];
    }
}
