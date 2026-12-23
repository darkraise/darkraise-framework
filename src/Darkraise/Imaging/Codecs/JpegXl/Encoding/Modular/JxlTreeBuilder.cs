// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_modular.cc, modular/encoding/enc_encoding.cc, enc_ma.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Modular;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;

// The trees and tokens of a frame's modular streams. A tree is an array in the order the decoder builds it (children
// after their parent, level by level), which is also the order of a trace's "tree" record.
internal static class JxlTreeBuilder
{
    // The contexts of the tree code.
    public const int TreeContexts = 6;

    private const uint SplitValueContext = 0;
    private const uint PropertyContext = 1;
    private const uint PredictorContext = 2;
    private const uint OffsetContext = 3;
    private const uint MultiplierLogContext = 4;
    private const uint MultiplierBitsContext = 5;

    private const int StreamProperty = 1;
    private const int RowsPerCheck = 64;

    // The one tree of a frame, joined over the stream numbers of layout, or with localTree the tree of streams' only
    // stream; empty when no stream has a sample. Which tree a kind takes:
    //   Samples: learned from effort 4; at effort 3 the fixed weighted-predictor tree.
    //   VarDctDc: the fixed weighted-predictor tree.
    //   AcMetadata: one Zero leaf for a JPEG; for a lossy frame one Left leaf at effort 3 or below 1,024 samples, else
    //     libjxl's fixed tree of 27 nodes.
    //   QuantTable: learned at every effort, with the Gradient predictor alone.
    // The learner leaves the stream number out of its properties when layout.Count is below 30. Samples are read, not
    // changed.
    public static JxlTreeNode[] Build(
        IReadOnlyList<JxlModularStream> streams,
        JxlEncoderParameters parameters,
        JxlStreamLayout layout,
        bool localTree,
        CancellationToken cancellationToken
    )
    {
        JxlModularStream[] filled = [.. streams.Where(stream => SampleCount(stream) > 0).OrderBy(stream => stream.Id)];
        if (filled.Length == 0)
        {
            return [];
        }

        // libjxl leaves the channels it cuts into groups in the global stream too, without their samples: they count again
        // where only their size matters.
        long inGroups = layout.Groups > 1 ? filled.Where(IsGroupStream).Sum(SampleCount) : 0;
        if (parameters.Kind == JxlFrameKind.Lossless)
        {
            if (parameters.Effort == JxlEncoderParameters.MinEffort)
            {
                long samples = filled.Sum(SampleCount) + (localTree ? 0 : inGroups);
                return InDecodingOrder(JxlFixedTrees.Weighted(samples, filled.Max(stream => stream.Image.BitDepth)));
            }

            bool leadsWithGroups = !localTree && layout.Groups > 1 && IsGroupStream(filled[0]);
            return InDecodingOrder(Learn(filled, parameters, layout, localTree, leadsWithGroups, cancellationToken));
        }

        var sections = filled.ToLookup(stream => FirstOfSection(stream.Id, layout));
        IEnumerable<int> firsts = sections.Select(section => section.Key);
        // The global stream's tree is there for the channels cut into groups too.
        (int FirstStream, IReadOnlyList<JxlTreeNode> Tree)[] trees =
        [
            .. (inGroups > 0 ? firsts.Prepend(JxlStreamLayout.Global).Distinct() : firsts).Select(first =>
                (
                    first,
                    SectionTree(
                        [.. sections[first]],
                        parameters,
                        layout,
                        first == JxlStreamLayout.Global ? inGroups : 0,
                        cancellationToken
                    )
                )
            ),
        ];
        List<JxlTreeNode> joined = [];
        Join(trees, 0, trees.Length, joined);
        return InDecodingOrder(joined);
    }

    // The tokens that signal a tree, over the six contexts of the tree code.
    public static void AddTreeTokens(ReadOnlySpan<JxlTreeNode> tree, JxlTokenBuffer output)
    {
        foreach (JxlTreeNode node in tree)
        {
            output.Add(PropertyContext, (uint)(node.Property + 1));
            if (!node.IsLeaf)
            {
                output.Add(SplitValueContext, JxlNeighbours.Pack(node.SplitValue));
                continue;
            }

            int logarithm = BitOperations.TrailingZeroCount(node.Multiplier);
            output.Add(PredictorContext, (uint)node.Predictor);
            output.Add(OffsetContext, JxlNeighbours.Pack(checked((int)node.PredictorOffset)));
            output.Add(MultiplierLogContext, (uint)logarithm);
            output.Add(MultiplierBitsContext, (node.Multiplier >> logarithm) - 1);
        }
    }

    // One token per sample of the stream, channel by channel in row order; the context is the leaf's number among the
    // tree's leaves.
    public static void AddSampleTokens(
        JxlModularStream stream,
        ReadOnlySpan<JxlTreeNode> tree,
        JxlTokenBuffer output,
        CancellationToken cancellationToken
    )
    {
        output.Reserve(checked((int)SampleCount(stream)));
        List<JxlEncodeChannel> channels = stream.Image.Channels;
        for (int c = 0; c < channels.Count; c++)
        {
            if (channels[c].Width > 0 && channels[c].Height > 0)
            {
                JxlSampleTokenizer.Tokenize(channels[c], c, stream.Id, tree, output, cancellationToken);
            }
        }
    }

    public static long SampleCount(JxlModularStream stream) =>
        stream.Image.Channels.Sum(channel => (long)channel.Width * channel.Height);

    public static void CheckRow(int y, CancellationToken cancellationToken)
    {
        if (y % RowsPerCheck == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private static bool IsGroupStream(JxlModularStream stream) =>
        stream.Kind == JxlModularStreamKind.Samples && stream.Id != JxlStreamLayout.Global;

    // The first number of the streams that share a tree with stream id (tree_splits_).
    private static int FirstOfSection(int id, JxlStreamLayout layout)
    {
        ReadOnlySpan<int> sections =
        [
            layout.ModularAc(0),
            layout.QuantTable(0),
            layout.AcMetadata(0),
            layout.ModularDc(0),
            JxlStreamLayout.VarDctDc(0),
        ];
        foreach (int first in sections)
        {
            if (id >= first)
            {
                return first;
            }
        }

        return JxlStreamLayout.Global;
    }

    // The tree of one kind of stream of a VarDCT frame; elsewhere counts the samples libjxl adds to those of streams.
    private static IReadOnlyList<JxlTreeNode> SectionTree(
        JxlModularStream[] streams,
        JxlEncoderParameters parameters,
        JxlStreamLayout layout,
        long elsewhere,
        CancellationToken cancellationToken
    )
    {
        long samples = streams.Sum(SampleCount) + elsewhere;
        bool fastest = parameters.Effort == JxlEncoderParameters.MinEffort;
        switch (streams.Length > 0 ? streams[0].Kind : JxlModularStreamKind.Samples)
        {
            case JxlModularStreamKind.VarDctDc:
            case JxlModularStreamKind.Samples when fastest:
                return JxlFixedTrees.Weighted(samples, 8);
            case JxlModularStreamKind.AcMetadata when parameters.Kind == JxlFrameKind.Jpeg:
                return [JxlFixedTrees.Leaf(JxlPredictor.Zero)];
            case JxlModularStreamKind.AcMetadata:
                return fastest ? [JxlFixedTrees.Leaf(JxlPredictor.Left)] : JxlFixedTrees.AcMetadata(samples);
            default:
                return streams.Length > 0
                    ? Learn(streams, parameters, layout, localTree: false, leadsWithGroups: false, cancellationToken)
                    : [JxlFixedTrees.Leaf(JxlPredictor.Gradient)];
        }
    }

    // LearnTree. leadsWithGroups: the first stream libjxl counts is the global one, of which streams holds no sample.
    private static List<JxlTreeNode> Learn(
        JxlModularStream[] streams,
        JxlEncoderParameters parameters,
        JxlStreamLayout layout,
        bool localTree,
        bool leadsWithGroups,
        CancellationToken cancellationToken
    )
    {
        var samples = JxlTreeSamples.Collect(streams, JxlLearnerSettings.For(parameters, layout), localTree, cancellationToken);
        if (samples.Count == 0)
        {
            return [JxlFixedTrees.Leaf(samples.Predictors[0])];
        }

        // libjxl counts the first stream twice, and a first stream without samples as one.
        long total = streams.Sum(SampleCount) + (leadsWithGroups ? 1 : SampleCount(streams[0]));
        float taken = samples.Taken * 1.0f / total;
        float required = (float)((taken * 0.9) + 0.1);
        float threshold = 82 + (14 * parameters.SpeedTier);
        return JxlTreeLearner.Learn(
            samples,
            threshold * required,
            parameters.Kind == JxlFrameKind.Lossless ? 1.01f : 1.0f,
            cancellationToken
        );
    }

    // MergeTrees: one tree that decides on the stream number between the trees begin to end.
    private static void Join(
        (int FirstStream, IReadOnlyList<JxlTreeNode> Tree)[] trees,
        int begin,
        int end,
        List<JxlTreeNode> joined
    )
    {
        int root = joined.Count;
        if (end == begin + 1)
        {
            joined.AddRange(
                trees[begin]
                    .Tree.Select(node =>
                        node.IsLeaf ? node : node with { LeftChild = node.LeftChild + root, RightChild = node.RightChild + root }
                    )
            );
            return;
        }

        int middle = (begin + end) / 2;
        joined.Add(default);
        int left = joined.Count;
        Join(trees, middle, end, joined);
        int right = joined.Count;
        Join(trees, begin, middle, joined);
        joined[root] = JxlFixedTrees.Split(StreamProperty, trees[middle].FirstStream - 1, left, right);
    }

    // The nodes level by level, as TokenizeTree lists them, each leaf with its number among the leaves as its context.
    private static JxlTreeNode[] InDecodingOrder(IReadOnlyList<JxlTreeNode> tree)
    {
        var ordered = new JxlTreeNode[tree.Count];
        int[] sources = new int[tree.Count];
        int known = 1;
        int leaves = 0;
        for (int i = 0; i < ordered.Length; i++)
        {
            JxlTreeNode node = tree[sources[i]];
            if (node.IsLeaf)
            {
                ordered[i] = node with { LeftChild = leaves++, RightChild = 0 };
                continue;
            }

            ordered[i] = node with { LeftChild = known, RightChild = known + 1 };
            sources[known++] = node.LeftChild;
            sources[known++] = node.RightChild;
        }

        return ordered;
    }
}
