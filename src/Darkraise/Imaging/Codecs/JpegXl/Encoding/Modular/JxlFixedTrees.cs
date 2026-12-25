// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/modular/encoding/enc_encoding.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Imaging.Codecs.JpegXl.Modular;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;

// PredefinedTree: the trees libjxl takes without looking at the samples. Children follow their parent, but leaves have no
// context yet; JxlTreeBuilder numbers them.
internal static class JxlFixedTrees
{
    private const int SmallMetadata = 1024;

    private static ReadOnlySpan<int> Cutoffs =>
        [
            -500,
            -392,
            -255,
            -191,
            -127,
            -95,
            -63,
            -47,
            -31,
            -23,
            -15,
            -11,
            -7,
            -4,
            -3,
            -1,
            0,
            1,
            3,
            5,
            7,
            11,
            15,
            23,
            31,
            47,
            63,
            95,
            127,
            191,
            255,
            392,
            500,
        ];

    public static JxlTreeNode Leaf(JxlPredictor predictor) => new(-1, 0, 0, 0, predictor, 0, 1);

    public static JxlTreeNode Split(int property, int value, int left, int right) =>
        new(property, value, left, right, JxlPredictor.Zero, 0, 1);

    // kWPFixedDC: a balanced tree over the weighted predictor's error, lower for fewer than 8,193 samples.
    public static JxlTreeNode[] Weighted(long samples, int bitDepth)
    {
        int logSamples = samples <= 1 ? 0 : BitOperations.Log2((ulong)samples - 1) + 1;
        int minGap = logSamples < 14 ? 8 * (14 - logSamples) : 0;
        int scale = 1 << Math.Clamp(bitDepth - 11, 0, 4);
        List<JxlTreeNode> tree = [Leaf(JxlPredictor.Weighted)];
        var pending = new Queue<(int Begin, int End, int Position)>();
        pending.Enqueue((0, Cutoffs.Length, 0));
        while (pending.TryDequeue(out var range))
        {
            if (range.Begin + minGap >= range.End)
            {
                continue;
            }

            int middle = (range.Begin + range.End) / 2;
            int left = tree.Count;
            tree[range.Position] = Split(JxlNeighbours.WeightedProperty, Cutoffs[middle] * scale, left, left + 1);
            tree.Add(Leaf(JxlPredictor.Weighted));
            tree.Add(Leaf(JxlPredictor.Weighted));
            pending.Enqueue((middle + 1, range.End, left));
            pending.Enqueue((range.Begin, middle, left + 1));
        }

        return [.. tree];
    }

    // kACMeta over a lossy frame's block metadata, whose channels are the two colour correlations, the strategies and the
    // quant field in one, and the filter's sharpness.
    public static JxlTreeNode[] AcMetadata(long samples)
    {
        if (samples < SmallMetadata)
        {
            return [Leaf(JxlPredictor.Left)];
        }

        const int Channel = 0;
        const int Row = 2;
        const int Top = 6;
        const int Left = 7;
        return
        [
            Split(Channel, 1, 1, 2),
            Split(Channel, 2, 3, 4),
            Split(Channel, 0, 5, 6),
            Split(Top, 3, 21, 22),
            Split(Row, 0, 7, 8),
            Leaf(JxlPredictor.Gradient),
            Leaf(JxlPredictor.Gradient),
            // The quant field, by the value on the left.
            Split(Left, 5, 9, 10),
            // The strategies, by the one on the left: 8x8 below 4, large squares below 6, large rectangles below 12, others.
            Split(Left, 5, 15, 16),
            Split(Left, 11, 11, 12),
            Split(Left, 3, 13, 14),
            Leaf(JxlPredictor.Left),
            Leaf(JxlPredictor.Left),
            Leaf(JxlPredictor.Left),
            Leaf(JxlPredictor.Left),
            Split(Left, 11, 17, 18),
            Split(Left, 3, 19, 20),
            Leaf(JxlPredictor.Zero),
            Leaf(JxlPredictor.Zero),
            Leaf(JxlPredictor.Zero),
            Leaf(JxlPredictor.Zero),
            Split(Left, 3, 23, 24),
            Split(Left, 3, 25, 26),
            Leaf(JxlPredictor.Zero),
            Leaf(JxlPredictor.Zero),
            Leaf(JxlPredictor.Zero),
            Leaf(JxlPredictor.Zero),
        ];
    }
}
