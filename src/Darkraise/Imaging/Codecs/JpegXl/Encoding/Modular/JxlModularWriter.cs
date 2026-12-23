// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_modular.cc, modular/encoding/enc_encoding.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Modular;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;

// Writes a frame's modular streams. Order of calls: Add for every stream, Prepare once, WriteGlobal in the DC global
// section, then WriteStream once per stream in any order, which releases that stream's samples and tokens.
// With local trees, WriteGlobal signals no tree and each stream carries its own tree and codes, built when it is
// written, so only one stream's samples are analysed at a time. A stream may then be added as late as right before it is
// written, but the global stream and one group's go in before WriteGlobal. Only a lossless frame has local trees.
internal sealed class JxlModularWriter(JxlEncoderParameters parameters, JxlStreamLayout layout, bool localTrees)
{
    private readonly SortedDictionary<int, JxlModularStream> _streams = [];
    private readonly Dictionary<int, JxlTokenBuffer> _tokens = [];
    private JxlTreeNode[] _tree = [];
    private int[] _widths = [];
    private JxlEntropyCodes? _codes;
    private bool _hasSampleChannels;

    public JxlEncoderParameters Parameters { get; } = parameters;

    public JxlStreamLayout Layout { get; } = layout;

    public bool LocalTrees { get; } = localTrees;

    // The writer owns the stream from here on.
    public void Add(JxlModularStream stream)
    {
        _streams.Add(stream.Id, stream);
        _hasSampleChannels |= stream.Kind == JxlModularStreamKind.Samples && stream.Image.Channels.Count > 0;
    }

    // Builds the frame's tree and every stream's tokens, dropping the samples of each stream once it has its tokens.
    public void Prepare(CancellationToken cancellationToken)
    {
        if (LocalTrees)
        {
            return;
        }

        _tree = JxlTreeBuilder.Build([.. _streams.Values], Parameters, Layout, localTree: false, cancellationToken);
        if (_tree.Length == 0)
        {
            return;
        }

        var widths = new List<int>();
        foreach (JxlModularStream stream in _streams.Values)
        {
            var tokens = new JxlTokenBuffer();
            JxlTreeBuilder.AddSampleTokens(stream, _tree, tokens, cancellationToken);
            _tokens.Add(stream.Id, tokens);
            widths.Add(Width(stream));
            List<JxlEncodeChannel> channels = stream.Image.Channels;
            for (int c = 0; c < channels.Count; c++)
            {
                channels[c] = channels[c] with { Samples = [] };
            }
        }

        _widths = [.. widths];
    }

    public void WriteGlobal(JxlBitWriter writer, CancellationToken cancellationToken)
    {
        writer.WriteBool(_tree.Length > 0);
        if (_tree.Length > 0)
        {
            WriteTree(writer, _tree, cancellationToken);
            _codes = BuildCodes(writer, _tree, [.. _tokens.Values], _widths, cancellationToken);
        }
    }

    // Writes the stream's header (weighted predictor, transforms) and samples; nothing for a stream without channels. The
    // global stream of a frame whose samples are all in group streams is not one of these: a decoder counts the frame's
    // channels there and reads a header, though no samples.
    public void WriteStream(JxlBitWriter writer, int streamId, CancellationToken cancellationToken)
    {
        _streams.Remove(streamId, out JxlModularStream? stream);
        bool hasChannels = stream is not null && stream.Image.Channels.Count > 0;
        if (!hasChannels && (streamId != JxlStreamLayout.Global || !_hasSampleChannels))
        {
            return;
        }

        WriteHeader(writer, usesGlobalTree: !LocalTrees, stream?.Image.Transforms ?? []);
        if (!LocalTrees)
        {
            // Without samples libjxl still writes the end of their code, which no decoder reads.
            _tokens.Remove(streamId, out JxlTokenBuffer? tokens);
            JxlEntropyEncoder.WriteTokens(tokens is null ? [] : tokens.Tokens, _codes!, 0, writer, cancellationToken);
        }
        else if (hasChannels)
        {
            WriteLocal(writer, stream!, cancellationToken);
        }
    }

    // ModularEncode without a tree of the frame.
    private void WriteLocal(JxlBitWriter writer, JxlModularStream stream, CancellationToken cancellationToken)
    {
        JxlTreeNode[] tree = JxlTreeBuilder.Build([stream], Parameters, Layout, localTree: true, cancellationToken);
        WriteTree(writer, tree, cancellationToken);
        var tokens = new JxlTokenBuffer();
        JxlTreeBuilder.AddSampleTokens(stream, tree, tokens, cancellationToken);
        JxlEntropyCodes codes = BuildCodes(writer, tree, [tokens], [Width(stream)], cancellationToken);
        JxlEntropyEncoder.WriteTokens(tokens.Tokens, codes, 0, writer, cancellationToken);
    }

    private void WriteTree(JxlBitWriter writer, JxlTreeNode[] tree, CancellationToken cancellationToken)
    {
        var tokens = new JxlTokenBuffer();
        JxlTreeBuilder.AddTreeTokens(tree, tokens);
        JxlEntropyCodes codes = JxlEntropyEncoder.BuildCodes(
            JxlHistogramParameters.ForModular(Parameters),
            JxlTreeBuilder.TreeContexts,
            [tokens],
            writer,
            cancellationToken
        );
        JxlEntropyEncoder.WriteTokens(tokens.Tokens, codes, 0, writer, cancellationToken);
    }

    private JxlEntropyCodes BuildCodes(
        JxlBitWriter writer,
        JxlTreeNode[] tree,
        IReadOnlyList<JxlTokenBuffer> streams,
        IReadOnlyList<int> widths,
        CancellationToken cancellationToken
    ) =>
        JxlEntropyEncoder.BuildCodes(
            JxlHistogramParameters.ForModular(Parameters) with
            {
                ImageWidths = widths,
            },
            (tree.Length + 1) / 2,
            streams,
            writer,
            cancellationToken
        );

    private static int Width(JxlModularStream stream) =>
        stream.Image.Channels.Select(channel => channel.Width).DefaultIfEmpty().Max();

    // The writing side of JxlGroupHeader.Read: the tree's place, the weighted predictor's defaults and the transforms.
    private static void WriteHeader(JxlBitWriter writer, bool usesGlobalTree, List<JxlEncodeTransform> transforms)
    {
        var fields = new JxlFieldWriter(writer);
        fields.Bool(false, usesGlobalTree);
        fields.Bool(true, true);
        fields.U32(JxlU32.Val(0), JxlU32.Val(1), JxlU32.BitsOffset(4, 2), JxlU32.BitsOffset(8, 18), 0, (uint)transforms.Count);
        foreach (JxlEncodeTransform transform in transforms)
        {
            fields.U32(JxlU32.Val(0), JxlU32.Val(1), JxlU32.Val(2), JxlU32.Val(3), 0, (uint)transform.Id);
            fields.U32(
                JxlU32.BitsOffset(3, 0),
                JxlU32.BitsOffset(6, 8),
                JxlU32.BitsOffset(10, 72),
                JxlU32.BitsOffset(13, 1096),
                0,
                (uint)transform.BeginC
            );
            if (transform.Id == JxlTransformId.Rct)
            {
                fields.U32(
                    JxlU32.Val(6),
                    JxlU32.BitsOffset(2, 0),
                    JxlU32.BitsOffset(4, 2),
                    JxlU32.BitsOffset(6, 10),
                    6,
                    (uint)transform.RctType
                );
                continue;
            }

            fields.U32(JxlU32.Val(1), JxlU32.Val(3), JxlU32.Val(4), JxlU32.BitsOffset(13, 1), 3, (uint)transform.NumC);
            fields.U32(
                JxlU32.BitsOffset(8, 0),
                JxlU32.BitsOffset(10, 256),
                JxlU32.BitsOffset(12, 1280),
                JxlU32.BitsOffset(16, 5376),
                256,
                (uint)transform.NbColors
            );
            fields.U32(
                JxlU32.Val(0),
                JxlU32.BitsOffset(8, 1),
                JxlU32.BitsOffset(10, 257),
                JxlU32.BitsOffset(16, 1281),
                0,
                (uint)transform.NbDeltas
            );
            fields.Bits(4, 0, (uint)transform.Predictor);
        }
    }
}
