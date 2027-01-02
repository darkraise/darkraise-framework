// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/modular/encoding/encoding.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.Modular;

// A modular stream's header (GroupHeader): its own tree or the global one, the weighted predictor's parameters, and
// the transforms its channels went through.
internal sealed record JxlGroupHeader(bool UseGlobalTree, JxlWpHeader WpHeader, IReadOnlyList<JxlTransform> Transforms)
{
    public static JxlGroupHeader Read(JxlBitReader reader)
    {
        var fields = JxlFields.Reading(reader);
        bool useGlobalTree = fields.Bool(false);
        var wp = JxlWpHeader.Read(fields);
        uint count = fields.U32(JxlU32.Val(0), JxlU32.Val(1), JxlU32.BitsOffset(4, 2), JxlU32.BitsOffset(8, 18), 0);
        var transforms = new JxlTransform[count];
        for (int i = 0; i < transforms.Length; i++)
        {
            transforms[i] = JxlTransform.Read(reader);
        }

        return new JxlGroupHeader(useGlobalTree, wp, transforms);
    }
}

// ModularDecode: one modular stream's channels, each predicted through the MA tree and entropy coded.
internal static class JxlModularDecoder
{
    // Channel, group, y, x, |N|, |W|, N, W, W - the last pixel's gradient, W + N - NW, W - NW, NW - N, N - NE, N - NN,
    // W - WW, then the weighted predictor's error; then four per earlier channel of the same size.
    private const int NumStaticProperties = 2;
    private const int NumNonrefProperties = NumStaticProperties + 13 + 1;
    private const int WpProperty = NumNonrefProperties - 1;
    private const int GradientProperty = 9;
    private const int PropRangeFast = 512 << 4;
    private const int ExtraPropsPerChannel = 4;

    // What a stream may ask for within its frame's charge; the rest is charged as work. No encoder is known to pass
    // either: the conformance files use at most 6 transforms and 13 splits a sample.
    private const int FreeTransforms = 4;
    private const int FreeStepsPerSample = 16;

    // Applies the stream's transforms to the image's channel list (MetaApply, recorded in image.Transforms for the caller
    // to undo), decodes the channels in place, up to the first image channel wider or taller than maxChannelSize, and
    // returns its header; null when the image has no channel, as then no header is read.
    public static JxlGroupHeader? Decode(
        JxlBitReader reader,
        JxlModularImage image,
        int streamId,
        int maxChannelSize,
        int groupDim,
        JxlMaTree? globalTree,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        if (image.Channels.Count == 0)
        {
            return null;
        }

        var header = JxlGroupHeader.Read(reader);
        image.Transforms.AddRange(header.Transforms);
        for (int i = 0; i < header.Transforms.Count; i++)
        {
            var transform = header.Transforms[i];
            long samples = transform.MetaApply(image, budget);
            if (transform.PredictsWeighted)
            {
                budget.ChargeWork(long.CreateSaturating((Int128)samples * 4), "transforms");
            }
            else if (i >= FreeTransforms)
            {
                budget.ChargeWork(samples, "transforms");
            }
        }

        ValidateChannelDimensions(image, groupDim);
        var channels = image.Channels;
        foreach (var channel in channels)
        {
            channel.Allocate(budget);
        }

        int decoded = 0;
        int distanceMultiplier = 0;
        for (int i = 0; i < channels.Count; i++)
        {
            var channel = channels[i];
            if (channel.Width == 0 || channel.Height == 0)
            {
                continue;
            }

            if (IsBeyond(image, i, maxChannelSize))
            {
                break;
            }

            distanceMultiplier = Math.Max(distanceMultiplier, channel.Width);
            decoded++;
        }

        long treeLimit = 1024;
        for (int i = 0; i < channels.Count && !IsBeyond(image, i, maxChannelSize); i++)
        {
            treeLimit += (long)channels[i].Width * channels[i].Height;
        }

        if (decoded == 0)
        {
            return header;
        }

        JxlMaTree tree;
        if (!header.UseGlobalTree)
        {
            tree = JxlMaTree.Read(reader, Math.Min(1 << 20, treeLimit), budget, cancellationToken);
        }
        else
        {
            tree =
                globalTree
                ?? throw new MalformedFileException("A JPEG XL modular stream asks for a global tree it does not have.");
        }

        var decoder = JxlEntropyDecoder.Create(tree.Code, reader, long.MaxValue, distanceMultiplier);
        uint runValue = 0;
        uint run = 0;
        for (int i = 0; i < channels.Count; i++)
        {
            var channel = channels[i];
            if (channel.Width == 0 || channel.Height == 0)
            {
                continue;
            }

            if (IsBeyond(image, i, maxChannelSize))
            {
                break;
            }

            DecodeChannel(decoder, tree, header.WpHeader, image, i, streamId, ref runValue, ref run, budget, cancellationToken);
        }

        decoder.CheckFinalState();
        if (!header.UseGlobalTree)
        {
            budget.Release(tree.ChargedBytes);
        }

        return header;
    }

    private static bool IsBeyond(JxlModularImage image, int index, int maxChannelSize) =>
        index >= image.MetaChannels
        && (image.Channels[index].Width > maxChannelSize || image.Channels[index].Height > maxChannelSize);

    // ValidateChannelDimensions: a channel past the stream's own must still have a tile at its shift.
    private static void ValidateChannelDimensions(JxlModularImage image, int groupDim)
    {
        var channels = image.Channels;
        foreach (bool isDc in (ReadOnlySpan<bool>)[true, false])
        {
            long dim = (long)groupDim * (isDc ? JxlFrameDimensions.BlockDim : 1);
            int c = image.MetaChannels;
            while (c < channels.Count && channels[c].Width <= groupDim && channels[c].Height <= groupDim)
            {
                c++;
            }

            for (; c < channels.Count; c++)
            {
                var channel = channels[c];
                if (channel.Width == 0 || channel.Height == 0 || (Math.Min(channel.HShift, channel.VShift) >= 3) != isDc)
                {
                    continue;
                }

                if (dim >> Math.Max(channel.HShift, channel.VShift) == 0)
                {
                    throw new MalformedFileException("A JPEG XL modular channel's shift leaves it no tile.");
                }
            }
        }
    }

    private static void DecodeChannel(
        JxlEntropyDecoder decoder,
        JxlMaTree tree,
        JxlWpHeader wpHeader,
        JxlModularImage image,
        int index,
        int streamId,
        ref uint runValue,
        ref uint run,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        var channel = image.Channels[index];
        int width = channel.Width;
        int height = channel.Height;
        int[] pixels = channel.Pixels;
        var flat = FlatTree.Filter(tree, index, streamId, out long visited);
        budget.ChargeWork(4 * Math.Max(0, visited - ((long)width * height)), "tree nodes");
        if (flat.IsSingleLeaf)
        {
            var leaf = flat.Leaf(0);
            if (leaf.Predictor == JxlPredictor.Zero)
            {
                if (decoder.IsSingleValueAndAdvance(leaf.Cluster, (long)width * height, out uint value))
                {
                    Array.Fill(pixels, MakePixel(value, leaf.Multiplier, leaf.Offset), 0, width * height);
                    return;
                }

                for (int y = 0; y < height; y++)
                {
                    JxlCheckpoints.Check(JxlCheckpoint.ModularRow, y, cancellationToken);
                    int row = y * width;
                    for (int x = 0; x < width; x++)
                    {
                        pixels[row + x] = MakePixel(decoder.ReadHybridUintClustered(leaf.Cluster), leaf.Multiplier, leaf.Offset);
                    }
                }

                return;
            }

            if (leaf.Predictor == JxlPredictor.Gradient && leaf.Offset == 0 && leaf.Multiplier == 1)
            {
                if (decoder.UsesLz77 && decoder.IsHuffRleOnly)
                {
                    DecodeGradientRuns(decoder, leaf.Cluster, channel, ref runValue, ref run, cancellationToken);
                }
                else
                {
                    DecodeGradient(decoder, leaf.Cluster, channel, cancellationToken);
                }

                return;
            }
        }

        DecodeWithTree(decoder, flat, wpHeader, image, index, streamId, budget, cancellationToken);
    }

    // The "Gradient RLE (fjxl)" track: runs repeat the last value read, the run carried across channels.
    private static void DecodeGradientRuns(
        JxlEntropyDecoder decoder,
        int cluster,
        JxlChannel channel,
        ref uint runValue,
        ref uint run,
        CancellationToken cancellationToken
    )
    {
        int width = channel.Width;
        int[] p = channel.Pixels;
        long sv = JxlMaTree.UnpackSigned(runValue);
        for (int y = 0; y < channel.Height; y++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.ModularRow, y, cancellationToken);
            int row = y * width;
            int top = row - width;
            long guess = y != 0 ? p[top] : 0;
            if (run == 0)
            {
                decoder.ReadHuffRleOnly(cluster, ref runValue, ref run);
                sv = JxlMaTree.UnpackSigned(runValue);
            }
            else
            {
                run--;
            }

            p[row] = unchecked((int)(sv + guess));
            for (int x = 1; x < width; x++)
            {
                int left = p[row + x - 1];
                int n = y != 0 ? p[top + x] : left;
                int nw = y != 0 ? p[top + x - 1] : left;
                guess = ClampedGradient(n, left, nw);
                if (run == 0)
                {
                    decoder.ReadHuffRleOnly(cluster, ref runValue, ref run);
                    sv = JxlMaTree.UnpackSigned(runValue);
                }
                else
                {
                    run--;
                }

                p[row + x] = unchecked((int)(sv + guess));
            }
        }
    }

    private static void DecodeGradient(
        JxlEntropyDecoder decoder,
        int cluster,
        JxlChannel channel,
        CancellationToken cancellationToken
    )
    {
        int width = channel.Width;
        int[] p = channel.Pixels;
        for (int y = 0; y < channel.Height; y++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.ModularRow, y, cancellationToken);
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                int at = row + x;
                int left =
                    x != 0 ? p[at - 1]
                    : y != 0 ? p[at - width]
                    : 0;
                int top = y != 0 ? p[at - width] : left;
                int topLeft = x != 0 && y != 0 ? p[at - 1 - width] : left;
                p[at] = MakePixel(decoder.ReadHybridUintClustered(cluster), 1, ClampedGradient(top, left, topLeft));
            }
        }
    }

    // The general track: every property, the weighted predictor when the tree uses it, and the tree walked per pixel.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void DecodeWithTree(
        JxlEntropyDecoder decoder,
        FlatTree flat,
        JxlWpHeader wpHeader,
        JxlModularImage image,
        int index,
        int streamId,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        var channel = image.Channels[index];
        int width = channel.Width;
        int[] p = channel.Pixels;
        int[] properties = new int[flat.NumProperties];
        int referenceCount = flat.NumProperties - NumNonrefProperties;
        int[] references = budget.Allocate<int>((long)referenceCount * width, "reference properties");
        var wp = flat.UsesWeighted ? new JxlWeightedState(wpHeader, width) : null;
        for (int y = 0; y < channel.Height; y++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.ModularRow, y, cancellationToken);
            if (referenceCount > 0)
            {
                PrecomputeReferences(image, index, y, references, referenceCount);
            }

            properties[0] = index;
            properties[1] = streamId;
            properties[2] = y;
            properties[9] = 0;
            int row = y * width;
            int top = row - width;
            long steps = (long)referenceCount * width;
            for (int x = 0; x < width; x++)
            {
                long left =
                    x != 0 ? p[row + x - 1]
                    : y != 0 ? p[top + x]
                    : 0;
                long n = y != 0 ? p[top + x] : left;
                long nw = x != 0 && y != 0 ? p[top + x - 1] : left;
                long ne = x + 1 < width && y != 0 ? p[top + x + 1] : n;
                long ww = x > 1 ? p[row + x - 2] : left;
                long nn = y > 1 ? p[top - width + x] : n;
                long nee = x + 2 < width && y != 0 ? p[top + x + 2] : ne;
                unchecked
                {
                    properties[3] = x;
                    properties[4] = (int)(n > 0 ? n : -n);
                    properties[5] = (int)(left > 0 ? left : -left);
                    properties[6] = (int)n;
                    properties[7] = (int)left;
                    properties[8] = (int)(left - properties[9]);
                    // libjxl's gradient fast track reads the property from a table that clamps the 64-bit value.
                    properties[9] = flat.GradientOnly
                        ? (int)Math.Clamp(left + n - nw, -PropRangeFast, PropRangeFast - 1)
                        : (int)(left + n - nw);
                    properties[10] = (int)(left - nw);
                    properties[11] = (int)(nw - n);
                    properties[12] = (int)(n - ne);
                    properties[13] = (int)(n - nn);
                    properties[14] = (int)(left - ww);
                }

                long wpPrediction = wp?.Predict(x, y, width, n, left, ne, nw, nn, properties, WpProperty) ?? 0;
                if (referenceCount > 0)
                {
                    references.AsSpan(x * referenceCount, referenceCount).CopyTo(properties.AsSpan(NumNonrefProperties));
                }

                ref readonly FlatLeaf leaf = ref flat.Lookup(properties, ref steps);
                long guess = leaf.Offset + PredictOne(leaf.Predictor, left, n, nn, nw, ne, ww, nee, wpPrediction);
                int value = MakePixel(decoder.ReadHybridUintClustered(leaf.Cluster), leaf.Multiplier, guess);
                p[row + x] = value;
                wp?.UpdateErrors(value, x, y, width);
            }

            budget.ChargeWork(Math.Max(0, steps - ((long)FreeStepsPerSample * width)) / 4, "tree steps");
        }

        budget.Release(references);
    }

    // PrecomputeReferences: for up to referenceCount / 4 earlier channels of this one's size and shifts, nearest first,
    // |v|, v, |v - gradient| and v - gradient at each x of row y; zeros where no such channel is left.
    private static void PrecomputeReferences(JxlModularImage image, int index, int y, int[] references, int referenceCount)
    {
        Array.Clear(references);
        var channel = image.Channels[index];
        int width = channel.Width;
        int offset = 0;
        for (int j = index - 1; j >= 0 && offset < referenceCount; j--)
        {
            var other = image.Channels[j];
            if (
                other.Width != width
                || other.Height != channel.Height
                || other.HShift != channel.HShift
                || other.VShift != channel.VShift
            )
            {
                continue;
            }

            int[] q = other.Pixels;
            int row = y * width;
            int previous = (y != 0 ? y - 1 : 0) * width;
            for (int x = 0; x < width; x++)
            {
                long v = q[row + x];
                long left = x != 0 ? q[row + x - 1] : 0;
                long top = y != 0 ? q[previous + x] : left;
                long topLeft = x != 0 && y != 0 ? q[previous + x - 1] : left;
                long predicted = ClampedGradient((int)left, (int)top, (int)topLeft);
                int at = (x * referenceCount) + offset;
                unchecked
                {
                    references[at] = (int)Math.Abs(v);
                    references[at + 1] = (int)v;
                    references[at + 2] = (int)Math.Abs(v - predicted);
                    references[at + 3] = (int)(v - predicted);
                }
            }

            offset += ExtraPropsPerChannel;
        }
    }

    internal static long PredictOne(
        JxlPredictor predictor,
        long left,
        long top,
        long topTop,
        long topLeft,
        long topRight,
        long leftLeft,
        long topRightRight,
        long weighted
    ) =>
        predictor switch
        {
            JxlPredictor.Zero => 0,
            JxlPredictor.Left => left,
            JxlPredictor.Top => top,
            JxlPredictor.Select => Select(left, top, topLeft),
            JxlPredictor.Weighted => weighted,
            JxlPredictor.Gradient => ClampedGradient(unchecked((int)left), unchecked((int)top), unchecked((int)topLeft)),
            JxlPredictor.TopLeft => topLeft,
            JxlPredictor.TopRight => topRight,
            JxlPredictor.LeftLeft => leftLeft,
            JxlPredictor.Average0 => (left + top) / 2,
            JxlPredictor.Average1 => (left + topLeft) / 2,
            JxlPredictor.Average2 => (topLeft + top) / 2,
            JxlPredictor.Average3 => (top + topRight) / 2,
            JxlPredictor.Average4 => ((6 * top) - (2 * topTop) + (7 * left) + leftLeft + topRightRight + (3 * topRight) + 8) / 16,
            _ => 0,
        };

    private static long Select(long a, long b, long c)
    {
        long p = a + b - c;
        return Math.Abs(p - a) < Math.Abs(p - b) ? a : b;
    }

    internal static int ClampedGradient(int n, int w, int l)
    {
        int min = Math.Min(n, w);
        int max = Math.Max(n, w);
        int gradient = unchecked((int)((uint)n + (uint)w - (uint)l));
        int clampedMax = l < min ? max : gradient;
        return l > max ? min : clampedMax;
    }

    private static int MakePixel(uint value, int multiplier, long offset) =>
        unchecked((int)((JxlMaTree.UnpackSigned(value) * multiplier) + offset));

    // Depth is the count of splits above the leaf.
    private readonly record struct FlatLeaf(int Cluster, JxlPredictor Predictor, int Offset, int Multiplier, int Depth);

    // libjxl's FlatDecisionNode: a split and the two below it, decided at once; its four outcomes start at Child. A leaf has
    // the property -1 and its index in Child.
    private readonly record struct PackedNode(
        int Property,
        int Split,
        int Child,
        int LeftProperty,
        int LeftSplit,
        int RightProperty,
        int RightSplit
    );

    // FilterTree: the tree with the channel and stream properties decided, leaves holding their cluster. Nodes are
    // (property, split value, left, right) or, with property -1, a leaf whose index is in Left.
    private sealed class FlatTree
    {
        private readonly List<(int Property, int Split, int Left, int Right)> _nodes = [];
        private readonly List<FlatLeaf> _leaves = [];
        private PackedNode[] _packed = [];

        public int NumProperties { get; private set; }

        public bool UsesWeighted { get; private set; }

        public bool IsSingleLeaf => _nodes.Count == 1 && _nodes[0].Property < 0;

        // FilterTree's gradient_only and TreeToLookupTable: every split on the gradient property, every leaf the plain
        // gradient predictor, and every split inside the lookup table's range.
        public bool GradientOnly { get; private set; }

        public FlatLeaf Leaf(int node) => _leaves[_nodes[node].Left];

        public static FlatTree Filter(JxlMaTree tree, int channel, int streamId, out long visited)
        {
            visited = 0;
            var nodes = tree.Nodes;
            var flat = new FlatTree();
            int numProperties = 0;
            var pending = new Queue<(int Source, int Slot, int Depth)>();
            pending.Enqueue((0, flat.Add(), 0));
            while (pending.TryDequeue(out var item))
            {
                int source = item.Source;
                while (nodes[source].Property is >= 0 and < NumStaticProperties)
                {
                    var node = nodes[source];
                    visited++;
                    int value = node.Property == 0 ? channel : streamId;
                    source = value > node.SplitValue ? node.LeftChild : node.RightChild;
                }

                visited++;
                var resolved = nodes[source];
                if (resolved.IsLeaf)
                {
                    flat._leaves.Add(
                        new FlatLeaf(
                            tree.Code.Cluster(resolved.LeftChild),
                            resolved.Predictor,
                            unchecked((int)resolved.PredictorOffset),
                            (int)resolved.Multiplier,
                            item.Depth
                        )
                    );
                    flat._nodes[item.Slot] = (-1, 0, flat._leaves.Count - 1, 0);
                    flat.UsesWeighted |= resolved.Predictor == JxlPredictor.Weighted;
                    continue;
                }

                numProperties = Math.Max(numProperties, resolved.Property + 1);
                flat.UsesWeighted |= resolved.Property == WpProperty;
                int left = flat.Add();
                int right = flat.Add();
                flat._nodes[item.Slot] = (resolved.Property, resolved.SplitValue, left, right);
                pending.Enqueue((resolved.LeftChild, left, item.Depth + 1));
                pending.Enqueue((resolved.RightChild, right, item.Depth + 1));
            }

            flat.NumProperties =
                numProperties > NumNonrefProperties
                    ? (
                        (numProperties - NumNonrefProperties + ExtraPropsPerChannel - 1)
                        / ExtraPropsPerChannel
                        * ExtraPropsPerChannel
                    ) + NumNonrefProperties
                    : NumNonrefProperties;
            flat.GradientOnly = flat.FitsGradientTable();
            flat._packed = flat.Pack();
            return flat;
        }

        private bool FitsGradientTable()
        {
            // Ranges exclude their begin and include their end, as encoding.h's TreeRange.
            var ranges = new Stack<(long Begin, long End, int Node)>();
            ranges.Push((-PropRangeFast - 1, PropRangeFast - 1, 0));
            while (ranges.TryPop(out var range))
            {
                if (range.Begin < -PropRangeFast - 1 || range.Begin >= PropRangeFast - 1 || range.End > PropRangeFast - 1)
                {
                    return false;
                }

                var node = _nodes[range.Node];
                if (node.Property < 0)
                {
                    var leaf = _leaves[node.Left];
                    if (leaf.Predictor != JxlPredictor.Gradient || leaf.Offset != 0 || leaf.Multiplier != 1)
                    {
                        return false;
                    }

                    continue;
                }

                if (node.Property != GradientProperty)
                {
                    return false;
                }

                ranges.Push((node.Split, range.End, node.Left));
                ranges.Push((range.Begin, node.Split, node.Right));
            }

            return true;
        }

        // Every second level of splits with the one below it. A leaf right below a split is both outcomes of a split on
        // property 0, so there are at most two packed nodes for each node.
        private PackedNode[] Pack()
        {
            var packed = new List<PackedNode>(_nodes.Count);
            var order = new List<int>(_nodes.Count) { 0 };
            for (int i = 0; i < order.Count; i++)
            {
                var (property, split, left, right) = _nodes[order[i]];
                if (property < 0)
                {
                    packed.Add(new PackedNode(-1, 0, left, 0, 0, 0, 0));
                    continue;
                }

                int child = order.Count;
                (int leftProperty, int leftSplit) = Below(left);
                (int rightProperty, int rightSplit) = Below(right);
                packed.Add(new PackedNode(property, split, child, leftProperty, leftSplit, rightProperty, rightSplit));
            }

            return [.. packed];

            (int Property, int Split) Below(int node)
            {
                var (property, split, left, right) = _nodes[node];
                order.Add(property < 0 ? node : left);
                order.Add(property < 0 ? node : right);
                return property < 0 ? (0, 0) : (property, split);
            }
        }

        // The properties are NumProperties long, past the property of every split.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ref readonly FlatLeaf Lookup(int[] properties, ref long steps)
        {
            ref int values = ref MemoryMarshal.GetArrayDataReference(properties);
            ref PackedNode nodes = ref MemoryMarshal.GetArrayDataReference(_packed);
            ref readonly PackedNode node = ref nodes;
            while (node.Property >= 0)
            {
                int left = Unsafe.Add(ref values, node.LeftProperty) > node.LeftSplit ? 0 : 1;
                int right = Unsafe.Add(ref values, node.RightProperty) > node.RightSplit ? 2 : 3;
                int next = Unsafe.Add(ref values, node.Property) > node.Split ? left : right;
                node = ref Unsafe.Add(ref nodes, node.Child + next);
            }

            ref readonly FlatLeaf leaf = ref CollectionsMarshal.AsSpan(_leaves)[node.Child];
            steps += leaf.Depth;
            return ref leaf;
        }

        private int Add()
        {
            _nodes.Add(default);
            return _nodes.Count - 1;
        }
    }
}
