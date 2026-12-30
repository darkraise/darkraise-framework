namespace Darkraise.Audio.Vorbis;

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
        // The first bit of a code is its greatest, and the least of a packet's bits comes first.
        _codes = [.. AssignCodes(lengths).Select((code, i) => Turn(code) >> (32 - lengths[i]))];
    }

    public int Dimensions { get; }

    public int Entries => _lengths.Length;

    // Values per dimension; 0 for a book without a lookup.
    public int Values { get; }

    public int Minimum { get; }

    public int Delta { get; }

    public int Length(int entry) => _lengths[entry];

    // A book of numbers without values.
    public static EncoderBook WithNumbers(int dimensions, IEnumerable<double> probabilities) =>
        new(dimensions, HuffmanLengths([.. probabilities]), 0, 0, 0);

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

    public void WriteEntry(VorbisBitWriter writer, int entry) => writer.Write(_codes[entry], _lengths[entry]);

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

    private static uint Turn(uint value)
    {
        uint turned = 0;
        for (int i = 0; i < 32; i++)
            turned |= (value >> i & 1) << (31 - i);
        return turned;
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
