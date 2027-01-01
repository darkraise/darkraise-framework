// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/modular/encoding/dec_ma.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.JpegXl.Modular;

internal enum JxlPredictor
{
    Zero = 0,
    Left = 1,
    Top = 2,
    Average0 = 3,
    Select = 4,
    Gradient = 5,
    Weighted = 6,
    TopRight = 7,
    TopLeft = 8,
    LeftLeft = 9,
    Average1 = 10,
    Average2 = 11,
    Average3 = 12,
    Average4 = 13,
}

// One node of a meta-adaptive tree (ma_common.h's PropertyDecisionNode). Property -1 is a leaf, whose LeftChild is its
// context; a split sends a pixel whose property exceeds SplitValue to LeftChild, else to RightChild.
internal readonly record struct JxlTreeNode(
    int Property,
    int SplitValue,
    int LeftChild,
    int RightChild,
    JxlPredictor Predictor,
    long PredictorOffset,
    uint Multiplier
)
{
    public bool IsLeaf => Property < 0;
}

// A tree with its histograms: the leaves' contexts select the code's clusters. ChargedBytes is what its nodes and
// histograms took from the budget, given back when a group's own tree is done with.
internal sealed record JxlMaTree(JxlTreeNode[] Nodes, JxlEntropyCode Code, long ChargedBytes)
{
    public const int MaxTreeSize = 1 << 22;

    private const int SplitValContext = 0;
    private const int PropertyContext = 1;
    private const int PredictorContext = 2;
    private const int OffsetContext = 3;
    private const int MultiplierLogContext = 4;
    private const int MultiplierBitsContext = 5;
    private const int NumTreeContexts = 6;
    private const int NumPredictors = (int)JxlPredictor.Average4 + 1;
    private const int HeightLimit = 2048;
    internal static readonly int NodeBytes = System.Runtime.CompilerServices.Unsafe.SizeOf<JxlTreeNode>();

    // DecodeTree then DecodeHistograms over its leaves: a tree of at most min(sizeLimit, 2^22) + 1 nodes, checked by
    // ValidateTree.
    public static JxlMaTree Read(JxlBitReader reader, long sizeLimit, JxlDecodeBudget budget, CancellationToken cancellationToken)
    {
        long before = budget.Charged;
        var nodes = DecodeTree(reader, Math.Min(sizeLimit, MaxTreeSize), budget, cancellationToken);
        int leaves = (nodes.Length + 1) / 2;
        var code = JxlEntropyCode.Read(
            reader,
            leaves,
            long.MaxValue,
            charge: bytes => budget.Charge(bytes, "MA tree histograms")
        );
        return new JxlMaTree(nodes, code, budget.Charged - before);
    }

    private static JxlTreeNode[] DecodeTree(
        JxlBitReader reader,
        long sizeLimit,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        long before = budget.Charged;
        var code = JxlEntropyCode.Read(
            reader,
            NumTreeContexts,
            long.MaxValue,
            charge: bytes => budget.Charge(bytes, "MA tree histograms")
        );
        long codeBytes = budget.Charged - before;
        if (code.DegenerateSymbol(code.Cluster(PropertyContext)) > 0)
        {
            throw new MalformedFileException("A JPEG XL MA tree never ends: its property histogram gives one split.");
        }

        var decoder = JxlEntropyDecoder.Create(code, reader, long.MaxValue);
        var nodes = new JxlTreeNode[16];
        budget.Charge(nodes.Length * NodeBytes, "MA tree");
        int count = 0;
        int leafId = 0;
        long toDecode = 1;
        while (toDecode > 0)
        {
            if (count > sizeLimit)
            {
                throw new LimitExceededException($"A JPEG XL MA tree has more than {sizeLimit} nodes.");
            }

            if (count > 0 && (count & 0xFFFF) == 0)
            {
                JxlCheckpoints.Check(JxlCheckpoint.GlobalSymbols, count, cancellationToken);
            }

            toDecode--;
            uint property = decoder.ReadHybridUint(PropertyContext);
            if (property > 256)
            {
                throw new MalformedFileException($"A JPEG XL MA tree names property {(long)property - 1}.");
            }

            if (count == nodes.Length)
            {
                budget.Charge((long)nodes.Length * NodeBytes, "MA tree");
                Array.Resize(ref nodes, nodes.Length * 2);
            }

            if (property == 0)
            {
                uint predictor = decoder.ReadHybridUint(PredictorContext);
                if (predictor >= NumPredictors)
                {
                    throw new MalformedFileException($"A JPEG XL MA tree names predictor {predictor}.");
                }

                long offset = UnpackSigned(decoder.ReadHybridUint(OffsetContext));
                uint mulLog = decoder.ReadHybridUint(MultiplierLogContext);
                if (mulLog >= 31)
                {
                    throw new MalformedFileException($"A JPEG XL MA tree has the multiplier exponent {mulLog}.");
                }

                uint mulBits = decoder.ReadHybridUint(MultiplierBitsContext);
                if (mulBits >= (1u << (int)(31 - mulLog)) - 1u)
                {
                    throw new MalformedFileException($"A JPEG XL MA tree has the multiplier {mulBits} << {mulLog}.");
                }

                nodes[count++] = new JxlTreeNode(
                    -1,
                    0,
                    leafId++,
                    0,
                    (JxlPredictor)predictor,
                    offset,
                    (mulBits + 1) << (int)mulLog
                );
                continue;
            }

            int split = (int)UnpackSigned(decoder.ReadHybridUint(SplitValContext));
            nodes[count] = new JxlTreeNode(
                (int)property - 1,
                split,
                (int)(count + toDecode + 1),
                (int)(count + toDecode + 2),
                JxlPredictor.Zero,
                0,
                1
            );
            count++;
            toDecode += 2;
        }

        decoder.CheckFinalState();
        long spare = (long)(nodes.Length - count) * NodeBytes;
        Array.Resize(ref nodes, count);
        Validate(nodes);
        // The tree's own code and the unused capacity are not kept past the tree.
        budget.Release(codeBytes + spare);
        return nodes;
    }

    // ValidateTree: no node deeper than 2048, and every split value inside the range its ancestors leave its property;
    // walked depth first, restoring each property's range on the way back.
    private static void Validate(JxlTreeNode[] nodes)
    {
        int properties = 0;
        foreach (var node in nodes)
        {
            properties = Math.Max(properties, node.Property + 1);
        }

        var low = new int[properties];
        var high = new int[properties];
        Array.Fill(low, int.MinValue);
        Array.Fill(high, int.MaxValue);
        var stack = new Stack<(int Node, int Depth, int Property, int Low, int High, bool Restore)>();
        stack.Push((0, 0, -1, 0, 0, false));
        while (stack.TryPop(out var frame))
        {
            if (frame.Property >= 0)
            {
                low[frame.Property] = frame.Low;
                high[frame.Property] = frame.High;
            }

            if (frame.Restore)
            {
                continue;
            }

            if (frame.Depth > HeightLimit)
            {
                throw new MalformedFileException($"A JPEG XL MA tree is deeper than {HeightLimit} nodes.");
            }

            var node = nodes[frame.Node];
            if (node.IsLeaf)
            {
                continue;
            }

            int p = node.Property;
            int l = low[p];
            int u = high[p];
            int value = node.SplitValue;
            if (l > value || u <= value)
            {
                throw new MalformedFileException("A JPEG XL MA tree splits a property outside the range its parents leave.");
            }

            stack.Push((frame.Node, frame.Depth, p, l, u, true));
            stack.Push((node.RightChild, frame.Depth + 1, p, l, value, false));
            stack.Push((node.LeftChild, frame.Depth + 1, p, value + 1, u, false));
        }
    }

    internal static long UnpackSigned(uint value) => (long)(value >> 1) ^ -(long)(value & 1);
}
