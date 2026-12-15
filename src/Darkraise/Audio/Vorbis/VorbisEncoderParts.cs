using System.Buffers.Binary;

namespace Darkraise.Audio.Vorbis;

// Writes a packet's bits, least significant first, as VorbisBits reads them.
internal sealed class VorbisBitWriter
{
    private byte[] _data = new byte[4096];
    private int _bytes;
    private int _bit;

    public void Clear()
    {
        _bytes = 0;
        _bit = 0;
        _data[0] = 0;
    }

    public void Write(uint value, int count)
    {
        for (int i = 0; i < count; i++)
            WriteBit((int)(value >> i) & 1);
    }

    public void WriteFlag(bool flag) => WriteBit(flag ? 1 : 0);

    public void WriteBit(int bit)
    {
        if (bit != 0)
            _data[_bytes] |= (byte)(1 << _bit);
        if (++_bit == 8)
        {
            _bit = 0;
            if (++_bytes == _data.Length)
                Array.Resize(ref _data, _data.Length * 2);
            _data[_bytes] = 0;
        }
    }

    // A Huffman codeword: its first bit is the most significant of the code.
    public void WriteCode(uint code, int length)
    {
        for (int b = length - 1; b >= 0; b--)
            WriteBit((int)(code >> b) & 1);
    }

    public void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes)
            Write(b, 8);
    }

    // The specification's float32 packing, for a whole number: mantissa |v|, exponent 788 (2^0).
    public void WriteFloat(int value)
    {
        uint packed = (uint)Math.Abs(value) | (788u << 21);
        if (value < 0)
            packed |= 0x80000000;
        Write(packed, 32);
    }

    public byte[] ToArray() => _data.AsSpan(0, _bytes + (_bit > 0 ? 1 : 0)).ToArray();
}

// A codebook as the encoder uses it: lengths for a complete Huffman tree, the codewords the specification assigns
// them, and for a value book a lookup of type 1 whose dimensions run over Values evenly spaced integers.
internal sealed class EncoderBook
{
    private readonly byte[] _lengths;
    private readonly uint[] _codes;

    private EncoderBook(int dimensions, byte[] lengths, int values, int minimum, int delta)
    {
        Dimensions = dimensions;
        _lengths = lengths;
        Values = values;
        Minimum = minimum;
        Delta = delta;
        _codes = AssignCodes(lengths);
    }

    public int Dimensions { get; }

    public int Entries => _lengths.Length;

    // Values per dimension; 0 for a book without a lookup.
    public int Values { get; }

    public int Minimum { get; }

    public int Delta { get; }

    public int Length(int entry) => _lengths[entry];

    // A scalar book of 2^bits entries, all of one length.
    public static EncoderBook Flat(int entries, int dimensions = 1)
    {
        int bits = System.Numerics.BitOperations.Log2((uint)entries);
        var lengths = new byte[entries];
        Array.Fill(lengths, (byte)bits);
        return new EncoderBook(dimensions, lengths, 0, 0, 0);
    }

    // A value book: each dimension takes one of values integers minimum, minimum + delta…; an entry's probability is
    // the product of its dimensions' weights, from which the Huffman lengths are built.
    public static EncoderBook WithValues(int dimensions, int values, int minimum, int delta, Func<int, double> weight)
    {
        int entries = (int)Math.Pow(values, dimensions);
        var probability = new double[entries];
        for (int entry = 0; entry < entries; entry++)
        {
            double p = 1;
            int rest = entry;
            for (int d = 0; d < dimensions; d++)
            {
                p *= weight(rest % values);
                rest /= values;
            }

            probability[entry] = p;
        }

        return new EncoderBook(dimensions, HuffmanLengths(probability), values, minimum, delta);
    }

    // The entry whose vector is these values (each a multiplicand index, 0 to Values - 1); dimension 0 is the lowest digit.
    public int EntryOf(ReadOnlySpan<int> digits)
    {
        int entry = 0;
        for (int d = Dimensions - 1; d >= 0; d--)
            entry = (entry * Values) + digits[d];
        return entry;
    }

    public void WriteEntry(VorbisBitWriter writer, int entry) => writer.WriteCode(_codes[entry], _lengths[entry]);

    public void WriteHeader(VorbisBitWriter w)
    {
        w.Write(0x564342, 24);
        w.Write((uint)Dimensions, 16);
        w.Write((uint)Entries, 24);
        w.WriteFlag(false); // not ordered
        w.WriteFlag(false); // not sparse
        foreach (byte length in _lengths)
            w.Write((uint)(length - 1), 5);
        if (Values == 0)
        {
            w.Write(0, 4);
            return;
        }

        w.Write(1, 4);
        w.WriteFloat(Minimum);
        w.WriteFloat(Delta);
        int valueBits = Math.Max(1, VorbisBits.ILog(Values - 1));
        w.Write((uint)(valueBits - 1), 4);
        w.WriteFlag(false); // no sequence
        for (int i = 0; i < Values; i++)
            w.Write((uint)i, valueBits);
    }

    // Huffman code lengths of a complete tree; a probability of zero is treated as tiny.
    private static byte[] HuffmanLengths(double[] probability)
    {
        int n = probability.Length;
        var weight = new double[2 * n];
        var parent = new int[2 * n];
        var queue = new PriorityQueue<int, double>();
        for (int i = 0; i < n; i++)
        {
            weight[i] = Math.Max(probability[i], 1e-12);
            queue.Enqueue(i, weight[i]);
        }

        int next = n;
        while (queue.Count > 1)
        {
            int a = queue.Dequeue();
            int b = queue.Dequeue();
            weight[next] = weight[a] + weight[b];
            parent[a] = next;
            parent[b] = next;
            queue.Enqueue(next, weight[next]);
            next++;
        }

        int root = next - 1;
        var lengths = new byte[n];
        for (int i = 0; i < n; i++)
        {
            int depth = 0;
            for (int node = i; node != root; node = parent[node])
                depth++;
            if (depth > 32)
                throw new InvalidOperationException("A Vorbis codebook came out with a code longer than 32 bits.");
            lengths[i] = (byte)Math.Max(1, depth);
        }

        return lengths;
    }

    // The codewords the specification gives the lengths, in entry order: each the lowest unused code of its length.
    private static uint[] AssignCodes(byte[] lengths)
    {
        var marker = new uint[33];
        var codes = new uint[lengths.Length];
        for (int i = 0; i < lengths.Length; i++)
        {
            int length = lengths[i];
            uint entry = marker[length];
            if (length < 32 && (entry >> length) != 0)
                throw new InvalidOperationException("A Vorbis codebook's lengths overfill its tree.");
            codes[i] = entry;
            for (int j = length; j > 0; j--)
            {
                if ((marker[j] & 1) != 0)
                {
                    marker[j] = j == 1 ? marker[1] + 1 : marker[j - 1] << 1;
                    break;
                }

                marker[j]++;
            }

            for (int j = length + 1; j < 33; j++)
            {
                if ((marker[j] >> 1) == entry)
                {
                    entry = marker[j];
                    marker[j] = marker[j - 1] << 1;
                }
                else
                {
                    break;
                }
            }
        }

        return codes;
    }
}

// The forward MDCT matching Imdct: X[k] = scale * sum over i of x[i] * cos(2 pi / n * (i + 1/2 + n/4) * (k + 1/2)).
// The input is folded to n/2 points and goes through a DCT-IV, computed with an n/4-point complex FFT.
internal sealed class Mdct
{
    private readonly int _n;
    private readonly int _half;
    private readonly int _quarter;
    private readonly float[] _twiddleCos;
    private readonly float[] _twiddleSin;
    private readonly float[] _fftCos;
    private readonly float[] _fftSin;
    private readonly int[] _reverse;
    private readonly float[] _re;
    private readonly float[] _im;
    private readonly float[] _folded;

    public Mdct(int n)
    {
        _n = n;
        _half = n / 2;
        _quarter = n / 4;
        _twiddleCos = new float[_quarter];
        _twiddleSin = new float[_quarter];
        for (int k = 0; k < _quarter; k++)
        {
            double angle = Math.PI * (k + 0.125) / _half;
            _twiddleCos[k] = (float)Math.Cos(angle);
            _twiddleSin[k] = (float)Math.Sin(angle);
        }

        _fftCos = new float[Math.Max(1, _quarter / 2)];
        _fftSin = new float[Math.Max(1, _quarter / 2)];
        for (int j = 0; j < _quarter / 2; j++)
        {
            double angle = 2 * Math.PI * j / _quarter;
            _fftCos[j] = (float)Math.Cos(angle);
            _fftSin[j] = (float)Math.Sin(angle);
        }

        int bits = System.Numerics.BitOperations.Log2((uint)_quarter);
        _reverse = new int[_quarter];
        for (int i = 0; i < _quarter; i++)
        {
            int r = 0;
            for (int b = 0; b < bits; b++)
                r |= ((i >> b) & 1) << (bits - 1 - b);
            _reverse[i] = r;
        }

        _re = new float[_quarter];
        _im = new float[_quarter];
        _folded = new float[_half];
    }

    public void Forward(ReadOnlySpan<float> x, Span<float> output, float scale)
    {
        int l = _quarter;
        float[] f = _folded;
        // The transpose of Imdct's unfolding: (a, b, c, d) -> (-c reversed - d, a - b reversed).
        for (int j = 0; j < l; j++)
            f[j] = -x[(3 * l) - 1 - j] - x[(3 * l) + j];
        for (int j = l; j < 2 * l; j++)
            f[j] = x[j - l] - x[(3 * l) - 1 - j];
        Dct4(f, output);
        for (int k = 0; k < _half; k++)
            output[k] *= scale;
    }

    // u = DCT-IV(x) of n/2 points, as Imdct computes it.
    private void Dct4(ReadOnlySpan<float> x, Span<float> u)
    {
        int m = _half;
        int l = _quarter;
        float[] re = _re;
        float[] im = _im;
        for (int k = 0; k < l; k++)
        {
            float a = x[2 * k];
            float b = x[m - 1 - (2 * k)];
            float c = _twiddleCos[k];
            float s = _twiddleSin[k];
            int r = _reverse[k];
            re[r] = (a * c) + (b * s);
            im[r] = (b * c) - (a * s);
        }

        for (int size = 2; size <= l; size <<= 1)
        {
            int halfSize = size >> 1;
            int step = l / size;
            for (int start = 0; start < l; start += size)
            {
                for (int j = 0; j < halfSize; j++)
                {
                    float wc = _fftCos[j * step];
                    float ws = -_fftSin[j * step];
                    int p = start + j;
                    int q = p + halfSize;
                    float tr = (re[q] * wc) - (im[q] * ws);
                    float ti = (re[q] * ws) + (im[q] * wc);
                    re[q] = re[p] - tr;
                    im[q] = im[p] - ti;
                    re[p] += tr;
                    im[p] += ti;
                }
            }
        }

        for (int k = 0; k < l; k++)
        {
            float c = _twiddleCos[k];
            float s = _twiddleSin[k];
            u[2 * k] = (re[k] * c) + (im[k] * s);
            u[m - 1 - (2 * k)] = -((im[k] * c) - (re[k] * s));
        }
    }

    public int Size => _n;
}

// Packs packets into Ogg pages (RFC 3533) of one logical stream.
internal sealed class OggWriter(Stream output, uint serial)
{
    private const int MaxSegments = 255;
    private const int TargetPageBytes = 4096;

    private static readonly uint[] CrcTable = BuildCrc();

    private readonly List<byte> _body = [];
    private readonly List<byte> _lacing = [];
    private uint _sequence;
    private bool _continued;
    private bool _first = true;
    private long _granule = -1;

    // Adds a packet; granule is the stream position after it, or -1 for a header packet.
    public void Add(byte[] packet, long granule)
    {
        int offset = 0;
        int remaining = packet.Length;
        while (true)
        {
            int segment = Math.Min(255, remaining);
            // A full page ends here: inside this packet when some of it is on the page already.
            if (_lacing.Count == MaxSegments)
                Flush(false, partial: offset > 0);
            _lacing.Add((byte)segment);
            _body.AddRange(packet.AsSpan(offset, segment));
            offset += segment;
            remaining -= segment;
            if (segment < 255)
                break;
        }

        _granule = granule;
        if (_body.Count >= TargetPageBytes)
            Flush(false);
    }

    // Ends the page being filled, if it holds anything.
    public void Flush(bool last, bool partial = false)
    {
        if (_lacing.Count == 0 && !last)
            return;
        byte flags = 0;
        if (_continued)
            flags |= 1;
        if (_first)
            flags |= 2;
        if (last)
            flags |= 4;
        int headerBytes = 27 + _lacing.Count;
        var page = new byte[headerBytes + _body.Count];
        "OggS"u8.CopyTo(page);
        page[4] = 0;
        page[5] = flags;
        BinaryPrimitives.WriteInt64LittleEndian(page.AsSpan(6), partial ? -1 : _granule);
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(14), serial);
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(18), _sequence++);
        page[26] = (byte)_lacing.Count;
        for (int i = 0; i < _lacing.Count; i++)
            page[27 + i] = _lacing[i];
        _body.CopyTo(page, headerBytes);
        uint crc = 0;
        foreach (byte b in page)
            crc = (crc << 8) ^ CrcTable[((crc >> 24) ^ b) & 0xFF];
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(22), crc);
        output.Write(page);
        _continued = partial;
        _first = false;
        _lacing.Clear();
        _body.Clear();
    }

    private static uint[] BuildCrc()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint r = i << 24;
            for (int j = 0; j < 8; j++)
                r = (r & 0x80000000) != 0 ? (r << 1) ^ 0x04C11DB7 : r << 1;
            table[i] = r;
        }

        return table;
    }
}
