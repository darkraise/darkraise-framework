// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/modular/encoding/enc_encoding.cc, encoding.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Modular;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;

// EncodeModularChannelMAANS: turns a channel's samples into the residuals of the predictors its tree picks. It knows the
// trees this encoder builds: leaves of the Zero, Left, Gradient and Weighted predictors without offset or multiplier.
internal static class JxlSampleTokenizer
{
    private const int StaticProperties = 2;

    // kPropRangeFast: trees over one property become a table over its values from -TableRange to TableRange - 1.
    private const int TableRange = 512 << 4;

    public static void Tokenize(
        JxlEncodeChannel channel,
        int channelIndex,
        int streamId,
        ReadOnlySpan<JxlTreeNode> tree,
        JxlTokenBuffer output,
        CancellationToken cancellationToken
    )
    {
        Node[] nodes = Filter(tree, channelIndex, streamId);
        if (nodes.Length == 1 && nodes[0].Predictor == JxlPredictor.Zero)
        {
            foreach (int sample in channel.Samples.AsSpan(0, channel.Width * channel.Height))
            {
                output.Add((uint)nodes[0].Left, JxlNeighbours.Pack(sample));
            }
        }
        else if (IsOver(nodes, JxlNeighbours.WeightedProperty, JxlPredictor.Weighted))
        {
            WeightedTable(channel, Table(nodes), output, cancellationToken);
        }
        else if (IsOver(nodes, JxlNeighbours.GradientProperty, JxlPredictor.Gradient))
        {
            GradientTable(channel, Table(nodes), output, cancellationToken);
        }
        else
        {
            Walk(channel, channelIndex, streamId, nodes, output, cancellationToken);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void WeightedTable(
        JxlEncodeChannel channel,
        int[] contexts,
        JxlTokenBuffer output,
        CancellationToken cancellationToken
    )
    {
        int width = channel.Width;
        ReadOnlySpan<int> samples = channel.Samples;
        var state = new JxlWeightedState(JxlWpHeader.Default, width);
        int[] error = new int[1];
        for (int y = 0; y < channel.Height; y++)
        {
            JxlTreeBuilder.CheckRow(y, cancellationToken);
            for (int x = 0; x < width; x++)
            {
                int sample = samples[(y * width) + x];
                int guess = new JxlNeighbours(samples, width, x, y).Weighted(state, width, x, y, error);
                int context = contexts[Math.Clamp(error[0], -TableRange, TableRange - 1) + TableRange];
                output.Add((uint)context, JxlNeighbours.Pack(sample - guess));
                state.UpdateErrors(sample, x, y, width);
            }
        }
    }

    private static void GradientTable(
        JxlEncodeChannel channel,
        int[] contexts,
        JxlTokenBuffer output,
        CancellationToken cancellationToken
    )
    {
        int width = channel.Width;
        ReadOnlySpan<int> samples = channel.Samples;
        for (int y = 0; y < channel.Height; y++)
        {
            JxlTreeBuilder.CheckRow(y, cancellationToken);
            for (int x = 0; x < width; x++)
            {
                var around = new JxlNeighbours(samples, width, x, y);
                int context = contexts[Math.Clamp(around.PlainGradient, -TableRange, TableRange - 1) + TableRange];
                output.Add((uint)context, JxlNeighbours.Pack(samples[(y * width) + x] - around.Gradient));
            }
        }
    }

    private static void Walk(
        JxlEncodeChannel channel,
        int channelIndex,
        int streamId,
        Node[] nodes,
        JxlTokenBuffer output,
        CancellationToken cancellationToken
    )
    {
        int width = channel.Width;
        ReadOnlySpan<int> samples = channel.Samples;
        bool weighted = nodes.Any(node =>
            node.IsLeaf ? node.Predictor == JxlPredictor.Weighted : node.Property == JxlNeighbours.WeightedProperty
        );
        JxlWeightedState? state = weighted ? new JxlWeightedState(JxlWpHeader.Default, width) : null;
        int[] error = new int[1];
        Span<int> p = stackalloc int[JxlNeighbours.Properties];
        p[0] = channelIndex;
        p[1] = streamId;
        for (int y = 0; y < channel.Height; y++)
        {
            JxlTreeBuilder.CheckRow(y, cancellationToken);
            p[2] = y;
            p[JxlNeighbours.GradientProperty] = 0;
            for (int x = 0; x < width; x++)
            {
                int sample = samples[(y * width) + x];
                var around = new JxlNeighbours(samples, width, x, y);
                p[3] = x;
                p[4] = Math.Max(around.Top, -around.Top);
                p[5] = Math.Max(around.Left, -around.Left);
                p[6] = around.Top;
                p[7] = around.Left;
                p[8] = around.Left - p[JxlNeighbours.GradientProperty];
                p[JxlNeighbours.GradientProperty] = around.PlainGradient;
                p[10] = around.Left - around.TopLeft;
                p[11] = around.TopLeft - around.Top;
                p[12] = around.Top - around.TopRight;
                p[13] = around.Top - around.TopTop;
                p[14] = around.Left - around.LeftLeft;
                int guess = state is null ? 0 : around.Weighted(state, width, x, y, error);
                p[JxlNeighbours.WeightedProperty] = error[0];

                Node node = nodes[0];
                while (!node.IsLeaf)
                {
                    node = nodes[p[node.Property] > node.Split ? node.Left : node.Right];
                }

                guess = node.Predictor switch
                {
                    JxlPredictor.Weighted => guess,
                    JxlPredictor.Gradient => around.Gradient,
                    JxlPredictor.Left => around.Left,
                    JxlPredictor.Zero => 0,
                    _ => throw new InvalidOperationException($"The tree holds the predictor {node.Predictor}."),
                };
                output.Add((uint)node.Left, JxlNeighbours.Pack(sample - guess));
                state?.UpdateErrors(sample, x, y, width);
            }
        }
    }

    // FilterTree: the nodes a channel of a stream can reach, its two static properties decided.
    private static Node[] Filter(ReadOnlySpan<JxlTreeNode> tree, int channelIndex, int streamId)
    {
        List<Node> nodes = [default];
        var pending = new Queue<(int Source, int Target)>();
        pending.Enqueue((0, 0));
        while (pending.TryDequeue(out var item))
        {
            JxlTreeNode source = tree[item.Source];
            while (!source.IsLeaf && source.Property < StaticProperties)
            {
                int value = source.Property == 0 ? channelIndex : streamId;
                source = tree[value > source.SplitValue ? source.LeftChild : source.RightChild];
            }

            if (source.IsLeaf)
            {
                nodes[item.Target] = new Node(-1, (int)source.Predictor, source.LeftChild, 0);
                continue;
            }

            int left = nodes.Count;
            nodes.Add(default);
            nodes.Add(default);
            nodes[item.Target] = new Node(source.Property, source.SplitValue, left, left + 1);
            pending.Enqueue((source.LeftChild, left));
            pending.Enqueue((source.RightChild, left + 1));
        }

        return [.. nodes];
    }

    private static bool IsOver(Node[] nodes, int property, JxlPredictor predictor) =>
        Array.TrueForAll(
            nodes,
            node =>
                node.IsLeaf
                    ? node.Predictor == predictor
                    : node.Property == property && node.Split is >= -TableRange and < TableRange - 1
        );

    // TreeToLookupTable: the context of each value of the tree's only property.
    private static int[] Table(Node[] nodes)
    {
        int[] contexts = new int[2 * TableRange];
        var pending = new Stack<(int Node, int Begin, int End)>();
        pending.Push((0, 0, contexts.Length));
        while (pending.TryPop(out var range))
        {
            Node node = nodes[range.Node];
            if (node.IsLeaf)
            {
                contexts.AsSpan(range.Begin, range.End - range.Begin).Fill(node.Left);
                continue;
            }

            int above = node.Split + TableRange + 1;
            pending.Push((node.Left, above, range.End));
            pending.Push((node.Right, range.Begin, above));
        }

        return contexts;
    }

    // A leaf has property -1, its predictor in Split and its context in Left.
    private readonly record struct Node(int Property, int Split, int Left, int Right)
    {
        public bool IsLeaf => Property < 0;

        public JxlPredictor Predictor => (JxlPredictor)Split;
    }
}
