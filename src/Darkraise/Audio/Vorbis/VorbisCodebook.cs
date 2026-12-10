using Darkraise.Imaging;

namespace Darkraise.Audio.Vorbis;

// One codebook of the setup header (Vorbis I specification, section 3).
internal sealed class VorbisCodebook
{
    private const int FastBits = 10;

    private readonly int[] _fast; // per FastBits-bit prefix: entry << 8 | length, or -1
    private readonly int[] _tree; // node pairs; a child >= 0 is a node, ~child is an entry, int.MinValue is empty
    private readonly int _singleEntry = -1;

    private VorbisCodebook(int dimensions, int entries, float[]? vectors, int[] fast, int[] tree, int singleEntry)
    {
        Dimensions = dimensions;
        Entries = entries;
        Vectors = vectors;
        _fast = fast;
        _tree = tree;
        _singleEntry = singleEntry;
    }

    public int Dimensions { get; }

    public int Entries { get; }

    // Entries times Dimensions values, or null for a codebook without a lookup table.
    public float[]? Vectors { get; }

    public static VorbisCodebook Read(VorbisBits bits, ref long budget, long cap)
    {
        if (bits.Read(24) != 0x564342)
            throw new MalformedFileException("a Vorbis codebook does not start with its sync pattern.");
        int dimensions = (int)bits.Read(16);
        int entries = (int)bits.Read(24);
        Charge(ref budget, cap, entries);
        var lengths = new byte[entries];
        if (bits.ReadFlag())
        {
            int entry = 0;
            int length = (int)bits.Read(5) + 1;
            while (entry < entries)
            {
                int count = (int)bits.Read(VorbisBits.ILog(entries - entry));
                if (length > 32 || entry + count > entries)
                    throw new MalformedFileException("an ordered Vorbis codebook declares more entries than it has.");
                lengths.AsSpan(entry, count).Fill((byte)length);
                entry += count;
                length++;
                if (bits.EndOfPacket)
                    throw new MalformedFileException("the Vorbis setup header ends inside a codebook.");
            }
        }
        else
        {
            bool sparse = bits.ReadFlag();
            for (int i = 0; i < entries; i++)
            {
                if (!sparse || bits.ReadFlag())
                    lengths[i] = (byte)(bits.Read(5) + 1);
                if (bits.EndOfPacket)
                    throw new MalformedFileException("the Vorbis setup header ends inside a codebook.");
            }
        }

        float[]? vectors = null;
        int lookup = (int)bits.Read(4);
        if (lookup is 1 or 2)
        {
            if (dimensions == 0)
                throw new MalformedFileException("a Vorbis codebook with a lookup table has no dimensions.");
            float minimum = bits.ReadFloat32();
            float delta = bits.ReadFloat32();
            int valueBits = (int)bits.Read(4) + 1;
            bool sequence = bits.ReadFlag();
            long values = lookup == 1 ? Lookup1Values(entries, dimensions) : (long)entries * dimensions;
            Charge(ref budget, cap, values + ((long)entries * dimensions));
            if (values * valueBits > bits.Remaining)
                throw new MalformedFileException("the Vorbis setup header ends inside a codebook's lookup table.");
            var multiplicands = new int[values];
            for (long i = 0; i < values; i++)
                multiplicands[i] = (int)bits.Read(valueBits);
            vectors = new float[(long)entries * dimensions];
            for (int entry = 0; entry < entries; entry++)
            {
                float last = 0;
                long divisor = 1;
                for (int d = 0; d < dimensions; d++)
                {
                    long offset = lookup == 1 ? entry / divisor % values : ((long)entry * dimensions) + d;
                    float value = (multiplicands[offset] * delta) + minimum + last;
                    if (sequence)
                        last = value;
                    vectors[((long)entry * dimensions) + d] = value;
                    if (lookup == 1)
                        divisor *= values;
                }
            }
        }
        else if (lookup != 0)
        {
            throw new MalformedFileException($"a Vorbis codebook declares lookup type {lookup}.");
        }

        if (bits.EndOfPacket)
            throw new MalformedFileException("the Vorbis setup header ends inside a codebook.");
        return Build(dimensions, entries, lengths, vectors);
    }

    // Bits read past the end of the packet leave EndOfPacket set and return -1, as does a code no entry has.
    public int Decode(VorbisBits bits)
    {
        if (_singleEntry >= 0)
        {
            uint bit = bits.Read(1);
            return bits.EndOfPacket || bit != 0 ? -1 : _singleEntry;
        }

        int fast = _fast[bits.Peek(FastBits)];
        if (fast >= 0)
        {
            int length = fast & 0xFF;
            if (length > bits.Remaining)
            {
                bits.Skip(length);
                return -1;
            }

            bits.Skip(length);
            return fast >> 8;
        }

        int node = 0;
        while (true)
        {
            uint bit = bits.Read(1);
            if (bits.EndOfPacket)
                return -1;
            int child = _tree[(node * 2) + (int)bit];
            if (child == int.MinValue)
                return -1;
            if (child < 0)
                return ~child;
            node = child;
        }
    }

    private static void Charge(ref long budget, long cap, long values)
    {
        budget += values;
        if (budget > cap)
            throw new AudioLimitExceededException(
                $"the Vorbis codebooks hold more than {cap} values, the MaxCodebookValues cap."
            );
    }

    // The greatest r such that r to the power dimensions is at most entries.
    private static long Lookup1Values(int entries, int dimensions)
    {
        long r = (long)Math.Floor(Math.Pow(entries, 1.0 / dimensions));
        while (r > 0 && Power(r, dimensions) > entries)
            r--;
        while (Power(r + 1, dimensions) <= entries)
            r++;
        return r;
    }

    private static double Power(long value, int exponent) => Math.Pow(value, exponent);

    private static VorbisCodebook Build(int dimensions, int entries, byte[] lengths, float[]? vectors)
    {
        // Codewords assigned in entry order, each the lowest still free (section 3.2.1), as libvorbis assigns them.
        var codes = new uint[entries];
        Span<uint> marker = stackalloc uint[33];
        int used = 0;
        int last = -1;
        for (int i = 0; i < entries; i++)
        {
            int length = lengths[i];
            if (length == 0)
                continue;
            uint entry = marker[length];
            if (length < 32 && (entry >> length) != 0)
                throw new MalformedFileException("a Vorbis codebook's code lengths overfill its tree.");
            codes[i] = entry;
            used++;
            last = i;
            for (int j = length; j > 0; j--)
            {
                if ((marker[j] & 1) != 0)
                {
                    if (j == 1)
                        marker[1]++;
                    else
                        marker[j] = marker[j - 1] << 1;
                    break;
                }

                marker[j]++;
            }

            for (int j = length + 1; j < 33; j++)
            {
                if ((marker[j] >> 1) != entry)
                    break;
                entry = marker[j];
                marker[j] = marker[j - 1] << 1;
            }
        }

        // A codebook of one entry has the single codeword 0 and leaves its tree underfilled, as libvorbis allows.
        if (used == 1 && lengths[last] == 1)
            return new VorbisCodebook(dimensions, entries, vectors, [], [], last);
        for (int i = 1; i < 33; i++)
        {
            if ((marker[i] & (0xFFFFFFFFu >> (32 - i))) != 0)
                throw new MalformedFileException("a Vorbis codebook's code lengths underfill its tree.");
        }

        var fast = new int[1 << FastBits];
        Array.Fill(fast, -1);
        var tree = new List<int>(Math.Max(used, 1) * 2) { int.MinValue, int.MinValue };
        for (int i = 0; i < entries; i++)
        {
            int length = lengths[i];
            if (length == 0)
                continue;
            uint code = codes[i];
            if (length <= FastBits)
            {
                uint reversed = Reverse(code, length);
                for (uint high = 0; high < 1u << (FastBits - length); high++)
                    fast[reversed | (high << length)] = (i << 8) | length;
            }

            int node = 0;
            for (int b = length - 1; b >= 0; b--)
            {
                int slot = (node * 2) + (int)((code >> b) & 1);
                if (b == 0)
                {
                    tree[slot] = ~i;
                    break;
                }

                if (tree[slot] == int.MinValue)
                {
                    tree[slot] = tree.Count / 2;
                    tree.Add(int.MinValue);
                    tree.Add(int.MinValue);
                }

                node = tree[slot];
            }
        }

        return new VorbisCodebook(dimensions, entries, vectors, fast, [.. tree], -1);
    }

    private static uint Reverse(uint code, int length)
    {
        uint result = 0;
        for (int i = 0; i < length; i++)
            result |= ((code >> i) & 1) << (length - 1 - i);
        return result;
    }
}
