using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Tests.Ocr;

/// <summary>
/// Writes models of Tesseract's format. The default one reads letters that are rectangles: <c>A</c> stands in the upper two
/// thirds of the line, <c>B</c> in the lower half, <c>C</c> in all of it, and a stroke in the middle is a space.
/// The letters have as much room above and below them as they have on a page.
/// </summary>
internal sealed class TinyModel
{
    internal const int Height = 12;
    internal const int NullLabel = 4;

    private const int NetworkPart = 17;
    private const int CharactersPart = 21;
    private const int CodesPart = 22;

    /// <summary>The characters, of which the first is the space, and their scripts.</summary>
    internal (string Text, string Script)[] Characters { get; init; } =
    [("NULL", "Common"), ("A", "Latin"), ("B", "Latin"), ("C", "Latin"), ("Broken", "Common")];

    /// <summary>The labels of each character.</summary>
    internal int[][] Codes { get; init; } =
    [
        [0],
        [1],
        [2],
        [3],
        [NullLabel],
    ];

    /// <summary>Whether the weights are bytes.</summary>
    internal bool IsBytes { get; init; } = true;

    internal int Null { get; init; } = NullLabel;

    /// <summary>The layers; null for the default ones.</summary>
    internal byte[]? Network { get; init; }

    /// <summary>More parts, by their places.</summary>
    internal Dictionary<int, byte[]> Parts { get; } = [];

    internal byte[] ToArray()
    {
        byte[] network = Network ?? Layers.Series(Layers.Input(Height), Layers.Block("Reconfig", 1, 1, Height), Reader(IsBytes));
        using var tail = new MemoryStream();
        tail.Write(network);
        tail.Write(Layers.Text("tiny"));
        // The flags, the steps, and where the noise begins.
        tail.Write(Layers.Numbers(64 | (IsBytes ? 1 : 0), 0, 7, Null));
        tail.Write(new byte[12]);
        var parts = new SortedDictionary<int, byte[]>(Parts);
        parts.TryAdd(NetworkPart, tail.ToArray());
        parts.TryAdd(CharactersPart, WriteCharacters());
        parts.TryAdd(CodesPart, WriteCodes());
        const int Count = 24;
        using var file = new MemoryStream();
        file.Write(Layers.Numbers(Count));
        long start = 4 + 8 * Count;
        byte[] place = new byte[8];
        for (int i = 0; i < Count; i++)
        {
            byte[]? part = parts.GetValueOrDefault(i);
            BinaryPrimitives.WriteInt64LittleEndian(place, part is null ? -1 : start);
            file.Write(place);
            start += part?.Length ?? 0;
        }

        foreach (byte[] part in parts.Values)
            file.Write(part);
        return file.ToArray();
    }

    /// <summary>The layer that tells the letters apart by the ink of a column.</summary>
    internal static byte[] Reader(bool isBytes)
    {
        // How much ink above, in the middle and below speaks for each label, and what it has without any: a letter that is
        // upside down is none.
        (double Above, double Middle, double Below, double Always)[] labels =
        [
            (-1, 1, -1, -0.5),
            (1, 3, -1, -2),
            (-1, -3, 2, -1),
            (3, 0, 1, -2),
            (-1, -1, -1, 0),
        ];
        var weights = new double[labels.Length][];
        for (int label = 0; label < labels.Length; label++)
        {
            double[] row = weights[label] = new double[Height + 1];
            for (int y = 3; y <= 8; y++)
            {
                double side = y switch
                {
                    3 or 4 => labels[label].Above,
                    5 or 6 => labels[label].Middle,
                    _ => labels[label].Below,
                };
                // Ink is -1.
                row[y] = -side / 4;
            }

            row[^1] = labels[label].Always / 2;
        }

        return Layers.FullyConnected("Softmax", weights, isBytes, 20);
    }

    private byte[] WriteCharacters()
    {
        var text = new StringBuilder($"{Characters.Length}\n");
        for (int i = 0; i < Characters.Length; i++)
            text.Append(null, $"{Characters[i].Text} 1 0,255,0,255,0,0,0,0,0,0 {Characters[i].Script} {i} 0 {i} x\n");
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private byte[] WriteCodes()
    {
        using var part = new MemoryStream();
        part.Write(Layers.Numbers(Codes.Length));
        foreach (int[] code in Codes)
        {
            part.WriteByte(1);
            part.Write(Layers.Numbers(code.Length));
            part.Write(Layers.Numbers(code));
        }

        return part.ToArray();
    }

    /// <summary>Writes a list of words, each a row of characters by their places.</summary>
    internal byte[] Words(params int[][] words)
    {
        int bits = 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)Characters.Length);
        var edges = new List<long>();
        AddWords(edges, words, 0, bits);
        using var part = new MemoryStream();
        using var writer = new BinaryWriter(part);
        writer.Write((short)42);
        writer.Write(Characters.Length);
        writer.Write(edges.Count);
        edges.ForEach(writer.Write);
        return part.ToArray();
    }

    private static int AddWords(List<long> edges, IEnumerable<int[]> words, int depth, int bits)
    {
        IGrouping<int, int[]>[] letters = [.. words.GroupBy(word => word[depth]).OrderBy(group => group.Key)];
        int start = edges.Count;
        edges.AddRange(new long[letters.Length]);
        for (int i = 0; i < letters.Length; i++)
        {
            int[][] longer = [.. letters[i].Where(word => word.Length > depth + 1)];
            long next = longer.Length == 0 ? 0 : AddWords(edges, longer, depth + 1, bits);
            int flags = (i == letters.Length - 1 ? 1 : 0) | (longer.Length < letters[i].Count() ? 4 : 0);
            edges[start + i] = next << (bits + 3) | (long)flags << bits | (uint)letters[i].Key;
        }

        return start;
    }

    /// <summary>Writes the layers of a network.</summary>
    internal static class Layers
    {
        internal static byte[] Input(int height, int depth = 1) => Layer("Input", 1, 1, Numbers(1, height, 0, depth, 0));

        /// <summary>A layer with two sizes: <c>Convolve</c>, <c>Maxpool</c> or <c>Reconfig</c>.</summary>
        internal static byte[] Block(string kind, int inputs, int width, int height) =>
            Layer(kind, inputs, 0, Numbers(width, height));

        internal static byte[] Series(params byte[][] layers) => Holder("Series", layers);

        /// <summary>A layer that has others in it.</summary>
        internal static byte[] Holder(string kind, params byte[][] layers) =>
            Layer(kind, 1, 1, [.. Numbers(layers.Length), .. layers.SelectMany(layer => layer)]);

        internal static byte[] FullyConnected(string kind, double[][] weights, bool isBytes, double strength = 1) =>
            Layer(kind, weights[0].Length - 1, weights.Length, Weights(weights, isBytes, strength));

        internal static byte[] Lstm(int inputs, int states, bool isBytes, bool isSummary = false)
        {
            var random = new Random(inputs * 31 + states);
            var gates = new List<byte>(Numbers(inputs + states));
            for (int gate = 0; gate < 4; gate++)
            {
                double[][] weights =
                [
                    .. Enumerable
                        .Range(0, states)
                        .Select(_ => Enumerable.Range(0, inputs + states + 1).Select(_ => random.NextDouble() * 2 - 1).ToArray()),
                ];
                gates.AddRange(Weights(weights, isBytes, 1));
            }

            return Layer(isSummary ? "SummLSTM" : "LSTM", inputs, states, [.. gates]);
        }

        internal static byte[] Text(string text) =>
            [.. Numbers(Encoding.UTF8.GetByteCount(text)), .. Encoding.UTF8.GetBytes(text)];

        internal static byte[] Numbers(params ReadOnlySpan<int> numbers)
        {
            byte[] bytes = new byte[4 * numbers.Length];
            for (int i = 0; i < numbers.Length; i++)
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4 * i), numbers[i]);
            return bytes;
        }

        private static byte[] Layer(string kind, int inputs, int outputs, byte[] content) =>
            [0, .. Text(kind), 0, 0, .. Numbers(0, inputs, outputs, 0), .. Text(kind), .. content];

        private static byte[] Weights(double[][] weights, bool isBytes, double strength)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write((byte)(isBytes ? 1 | 128 : 128));
            writer.Write(weights.Length);
            writer.Write(weights[0].Length);
            if (!isBytes)
            {
                writer.Write(0.0);
                foreach (double weight in weights.SelectMany(row => row))
                    writer.Write(weight * strength);
                return stream.ToArray();
            }

            writer.Write((sbyte)0);
            foreach (double weight in weights.SelectMany(row => row))
                writer.Write((sbyte)Math.Round(weight * 127));
            writer.Write(weights.Length);
            foreach (double[] _ in weights)
                writer.Write(strength / 127);
            return stream.ToArray();
        }
    }
}
