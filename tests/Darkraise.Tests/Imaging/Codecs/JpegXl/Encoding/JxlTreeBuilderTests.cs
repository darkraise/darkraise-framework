using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Container;
using Darkraise.Imaging.Codecs.JpegXl.Encoding;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Modular;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl.Encoding;

public sealed class JxlTreeBuilderTests
{
    // The case whose groups have their own trees, for which libjxl records no streams.
    private const string LocalTrees = "lossless-wide-e7";

    private const int GroupDim = 256;

    public static TheoryData<string> CasesWithOneTree => [.. Cases().Where(id => id != LocalTrees)];

    public static TheoryData<string> LosslessCases =>
        [.. Cases().Where(id => id != LocalTrees && id.StartsWith("lossless", StringComparison.Ordinal))];

    // What cjxl 0.11.2 builds for the picture of FormulaStreams, as gray at distance 0, and as the alpha of a picture at
    // distance 1. The root of the second divides the global stream, the DC, the AC metadata and the groups.
    public static TheoryData<string, int, string> TreesOverGroups =>
        new()
        {
            {
                "Lossless",
                4,
                "9>255 Gradient 9>8 15>-15 9>0 15>-1 15>-31 Gradient Gradient 15>3 15>-7 Gradient 15>-63 Gradient "
                    + "Weighted Weighted Weighted Gradient Gradient"
            },
            {
                "Lossless",
                7,
                "10>0 9>255 15>-63 12>249 11>0 15>191 Gradient Weighted Gradient Gradient 15>-15 11>248 15>-23 15>-1 "
                    + "15>-63 Gradient 11>244 9>11 15>-47 15>0 15>-11 13>0 Gradient Gradient Gradient Weighted Weighted "
                    + "Gradient Gradient 13>-246 Weighted 15>-5 Weighted Gradient 15>-47 Gradient Weighted Weighted Weighted "
                    + "Weighted Gradient"
            },
            {
                "Lossy",
                3,
                "1>2 1>20 1>0 15>0 Left 15>0 15>0 15>47 15>-31 Weighted Weighted 15>47 15>-31 15>191 15>11 15>-7 15>-127 "
                    + "15>191 15>11 15>-7 15>-127 15>392 15>95 15>23 15>5 15>-3 15>-15 15>-63 15>-255 15>392 15>95 15>23 15>5 "
                    + "15>-3 15>-15 15>-63 15>-255 15>500 15>255 15>127 15>63 15>31 15>15 15>7 15>3 15>-1 15>-4 15>-11 15>-23 "
                    + "15>-47 15>-95 15>-191 15>-392 15>500 15>255 15>127 15>63 15>31 15>15 15>7 15>3 15>-1 15>-4 15>-11 15>-23 "
                    + "15>-47 15>-95 15>-191 15>-392 Weighted Weighted Weighted Weighted Weighted Weighted Weighted Weighted "
                    + "Weighted Weighted Weighted Weighted Weighted Weighted Weighted 15>1 Weighted Weighted Weighted Weighted "
                    + "Weighted Weighted Weighted Weighted Weighted Weighted Weighted Weighted Weighted Weighted Weighted "
                    + "15>-500 Weighted Weighted Weighted Weighted Weighted Weighted Weighted Weighted Weighted Weighted "
                    + "Weighted Weighted Weighted Weighted Weighted 15>1 Weighted Weighted Weighted Weighted Weighted Weighted "
                    + "Weighted Weighted Weighted Weighted Weighted Weighted Weighted Weighted Weighted 15>-500 Weighted "
                    + "Weighted Weighted Weighted Weighted Weighted Weighted Weighted"
            },
            {
                "Lossy",
                5,
                "1>2 1>20 1>0 10>0 Left 15>0 Gradient 9>255 15>-63 Weighted Weighted Gradient 15>-15 9>11 Gradient 15>-1 "
                    + "9>12 15>-31 9>0 9>9 9>204 15>-31 15>-127 Gradient Gradient Gradient Gradient 15>31 Gradient Gradient "
                    + "15>-7 Gradient 15>-63 Gradient Gradient Gradient Gradient 15>-3 Gradient Gradient Gradient Gradient 9>10 "
                    + "Gradient Gradient"
            },
        };

    [Theory]
    [MemberData(nameof(CasesWithOneTree))]
    public void The_tree_and_its_tokens_equal_the_reference_ones(string id)
    {
        JxlEncodeTrace trace = JxlEncodeCorpus.Trace(id);
        JxlStreamLayout layout = LayoutOf(id);
        JxlModularStream[] streams = Streams(trace, layout);

        JxlTreeNode[] tree = JxlTreeBuilder.Build(streams, ParametersOf(id), layout, localTree: false, default);
        var treeTokens = new JxlTokenBuffer();
        JxlTreeBuilder.AddTreeTokens(tree, treeTokens);
        var sampleTokens = new JxlTokenBuffer();
        foreach (JxlModularStream stream in streams)
        {
            JxlTreeBuilder.AddSampleTokens(stream, tree, sampleTokens, default);
        }

        Assert.Equal(
            trace
                .Values<int>("tree")
                .Chunk(7)
                .Select(n => new JxlTreeNode(n[0], n[1], n[2], n[3], (JxlPredictor)n[4], n[5], (uint)n[6])),
            tree
        );
        string[] codes = [.. ModularCodes(trace)];
        Assert.Equal(trace.Values<uint>($"{codes[0]}/tokens"), Pairs(treeTokens));
        Assert.Equal(trace.Values<uint>($"{codes[1]}/tokens"), Pairs(sampleTokens));
    }

    [Theory]
    [MemberData(nameof(TreesOverGroups))]
    public void A_frame_of_several_groups_gets_the_reference_tree(string frame, int effort, string expected)
    {
        JxlFrameKind kind = Enum.Parse<JxlFrameKind>(frame);
        (List<JxlModularStream> streams, JxlStreamLayout layout) = FormulaStreams();
        if (kind == JxlFrameKind.Lossy)
        {
            // Only how many samples there are decides the trees of these two.
            streams.Insert(0, Zeros(JxlStreamLayout.VarDctDc(0), JxlModularStreamKind.VarDctDc, 3 * 75 * 5));
            streams.Insert(1, Zeros(layout.AcMetadata(0), JxlModularStreamKind.AcMetadata, (2 * 10) + (2 * 66) + (75 * 5)));
        }

        var parameters = new JxlEncoderParameters(kind, kind == JxlFrameKind.Lossy ? 1 : 0, effort);
        JxlTreeNode[] tree = JxlTreeBuilder.Build(streams, parameters, layout, localTree: false, default);

        Assert.Equal(
            expected,
            string.Join(
                ' ',
                tree.Select(node =>
                    node.IsLeaf ? $"{node.Predictor}" : FormattableString.Invariant($"{node.Property}>{node.SplitValue}")
                )
            )
        );
    }

    // A lossless picture of one group is one section: the default dequantisation of the DC, the tree, the codes and the
    // global stream.
    [Theory]
    [MemberData(nameof(LosslessCases))]
    public void The_section_of_a_reference_file_is_written_back(string id)
    {
        JxlStreamLayout layout = LayoutOf(id);
        var modular = new JxlModularWriter(ParametersOf(id), layout, localTrees: false);
        foreach (JxlModularStream stream in Streams(JxlEncodeCorpus.Trace(id), layout))
        {
            modular.Add(stream);
        }

        var writer = new JxlBitWriter();
        writer.WriteBool(true);
        modular.Prepare(default);
        modular.WriteGlobal(writer, default);
        modular.WriteStream(writer, JxlStreamLayout.Global, default);
        writer.ZeroPadToByte();

        Assert.Equal(Assert.Single(Sections(JxlEncodeCorpus.Encoded(id))), writer.Written.ToArray());
    }

    // libjxl restricts the codes of such groups, because it writes them before it has seen the whole picture; the trees are
    // the same and the sections of this encoder no longer.
    [Fact]
    public void Groups_with_their_own_trees_get_the_reference_ones()
    {
        JxlStreamLayout layout = LayoutOf(LocalTrees);
        byte[][] groups = Sections(JxlEncodeCorpus.Encoded(LocalTrees))[^layout.Groups..];
        JxlEncodeImage[] images = [.. groups.Select((section, g) => Decode(section, g, layout))];
        var modular = new JxlModularWriter(ParametersOf(LocalTrees), layout, localTrees: true);
        for (int g = 0; g < layout.Groups; g++)
        {
            var stream = new JxlModularStream(layout.ModularAc(g), JxlModularStreamKind.Samples, images[g]);
            JxlTreeNode[] tree = JxlTreeBuilder.Build([stream], modular.Parameters, layout, localTree: true, default);
            Assert.Equal(TreeOf(groups[g]), tree);
            modular.Add(stream);
        }

        modular.Prepare(default);
        var writer = new JxlBitWriter();
        modular.WriteGlobal(writer, default);
        modular.WriteStream(writer, JxlStreamLayout.Global, default);
        writer.ZeroPadToByte();
        var reader = new JxlBitReader(writer.Written.ToArray());
        Assert.False(reader.ReadBool());
        Assert.False(JxlGroupHeader.Read(reader).UseGlobalTree);
        for (int g = 0; g < layout.Groups; g++)
        {
            writer = new JxlBitWriter();
            modular.WriteStream(writer, layout.ModularAc(g), default);
            writer.ZeroPadToByte();
            byte[] section = writer.Written.ToArray();
            Assert.Equal(TreeOf(groups[g]), TreeOf(section));
            Assert.InRange(section.Length, 1, groups[g].Length);
            JxlEncodeImage decoded = Decode(section, g, layout);
            Assert.Equal(images[g].Transforms, decoded.Transforms);
            Assert.Equal(images[g].Channels.Select(c => c.Samples), decoded.Channels.Select(c => c.Samples));
        }
    }

    [Fact]
    public void Every_transform_of_a_stream_is_read_back()
    {
        JxlEncodeTransform[] transforms =
        [
            // The values the decoder gives to the fields that the transform does not have.
            new(JxlTransformId.Rct, 0, RctType: 6, NumC: 3, NbColors: 256),
            new(JxlTransformId.Rct, 9, RctType: 41, NumC: 3, NbColors: 256),
            new(JxlTransformId.Palette, 2000, RctType: 6, NumC: 7, NbColors: 6000, NbDeltas: 0, Predictor: JxlPredictor.Zero),
            new(JxlTransformId.Palette, 0, RctType: 6, NumC: 3, NbColors: 300, NbDeltas: 20, Predictor: JxlPredictor.Weighted),
        ];
        var image = new JxlEncodeImage(1, 1, 8);
        image.Channels.Add(new JxlEncodeChannel(1, 1, 0, 0, [5]));
        image.Transforms.AddRange(transforms);
        var modular = new JxlModularWriter(Lossless(7), new(1, 1), localTrees: false);
        modular.Add(new JxlModularStream(JxlStreamLayout.Global, JxlModularStreamKind.Samples, image));
        modular.Prepare(default);
        modular.WriteGlobal(new JxlBitWriter(), default);
        var writer = new JxlBitWriter();
        modular.WriteStream(writer, JxlStreamLayout.Global, default);
        writer.ZeroPadToByte();

        var header = JxlGroupHeader.Read(new JxlBitReader(writer.Written.ToArray()));

        Assert.True(header.UseGlobalTree);
        Assert.Equal(transforms, header.Transforms.Select(Written));
    }

    [Fact]
    public void A_stream_without_channels_writes_nothing()
    {
        var modular = new JxlModularWriter(new(JxlFrameKind.Lossy, 1, 7), new(1, 1), localTrees: false);
        modular.Add(Zeros(JxlStreamLayout.VarDctDc(0), JxlModularStreamKind.VarDctDc, 4));
        modular.Add(new JxlModularStream(JxlStreamLayout.Global, JxlModularStreamKind.Samples, new JxlEncodeImage(8, 8, 8)));
        modular.Prepare(default);
        modular.WriteGlobal(new JxlBitWriter(), default);

        var writer = new JxlBitWriter();
        modular.WriteStream(writer, JxlStreamLayout.Global, default);
        modular.WriteStream(writer, modular.Layout.ModularAc(0), default);

        Assert.Equal(0, writer.Position);
    }

    [Fact]
    public void The_global_stream_of_a_frame_in_groups_has_a_header()
    {
        (List<JxlModularStream> streams, JxlStreamLayout layout) = FormulaStreams();
        var modular = new JxlModularWriter(Lossless(7), layout, localTrees: false);
        streams.ForEach(modular.Add);
        modular.Prepare(default);
        modular.WriteGlobal(new JxlBitWriter(), default);
        var writer = new JxlBitWriter();

        modular.WriteStream(writer, JxlStreamLayout.Global, default);

        writer.ZeroPadToByte();
        var header = JxlGroupHeader.Read(new JxlBitReader(writer.Written.ToArray()));
        Assert.True(header.UseGlobalTree);
        Assert.Empty(header.Transforms);
    }

    [Fact]
    public void A_writer_without_samples_signals_no_tree()
    {
        var modular = new JxlModularWriter(new(JxlFrameKind.Lossy, 1, 7), new(1, 1), localTrees: false);
        modular.Prepare(default);
        var writer = new JxlBitWriter();

        modular.WriteGlobal(writer, default);

        Assert.Equal(1, writer.Position);
        writer.ZeroPadToByte();
        Assert.Equal([0], writer.Written.ToArray());
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(7)]
    public void Cancellation_stops_the_tokens(int effort)
    {
        (List<JxlModularStream> streams, JxlStreamLayout layout) = FormulaStreams();
        JxlTreeNode[] tree = JxlTreeBuilder.Build(streams, Lossless(effort), layout, localTree: false, default);
        var cancelled = new CancellationToken(canceled: true);
        var output = new JxlTokenBuffer();

        Assert.ThrowsAny<OperationCanceledException>(() => JxlTreeBuilder.AddSampleTokens(streams[0], tree, output, cancelled));

        Assert.Equal(0, output.Count);
    }

    [Fact]
    public void Cancellation_stops_the_learning()
    {
        (List<JxlModularStream> streams, JxlStreamLayout layout) = FormulaStreams();
        var settings = JxlLearnerSettings.For(Lossless(7), layout);
        var cancelled = new CancellationToken(canceled: true);

        Assert.ThrowsAny<OperationCanceledException>(() => JxlTreeSamples.Collect(streams, settings, false, cancelled));
        var samples = JxlTreeSamples.Collect(streams, settings, false, default);
        Assert.ThrowsAny<OperationCanceledException>(() => JxlTreeLearner.Learn(samples, 100, 1, cancelled));
    }

    // The channels of a three-channel picture take twelve bytes a pixel, which are not counted.
    [Fact]
    [Trait("Category", "Corpus")]
    public void A_tree_is_learned_in_little_memory()
    {
        Assert.SkipWhen(
            typeof(JxlEncodeImage).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The bound holds for a Release build; unoptimised code allocates each time it reads a constant span."
        );
        const int Size = 512;
        const int BytesPerPixel = 75;
        (List<JxlModularStream> streams, JxlStreamLayout layout) = MosaicStreams(Size);

        long before = GC.GetAllocatedBytesForCurrentThread();
        JxlTreeBuilder.Build(streams, Lossless(7), layout, localTree: false, default);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.InRange(allocated, 1, (long)BytesPerPixel * Size * Size);
    }

    private static List<string> Cases()
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(JxlEncodeCorpus.Root, "encode.json")));
        return
        [
            .. document.RootElement.GetProperty("cases").EnumerateArray().Select(entry => entry.GetProperty("id").GetString()!),
        ];
    }

    private static JxlEncoderParameters Lossless(int effort) => new(JxlFrameKind.Lossless, 0, effort);

    private static JxlEncoderParameters ParametersOf(string id)
    {
        JsonElement entry = JxlEncodeCorpus.Case(id);
        return new JxlEncoderParameters(
            Enum.Parse<JxlFrameKind>(entry.GetProperty("kind").GetString()!, ignoreCase: true),
            entry.TryGetProperty("distance", out JsonElement distance) ? distance.GetSingle() : 0,
            entry.GetProperty("effort").GetInt32()
        );
    }

    // The wide picture has 2,056 columns, the others fit into a group.
    private static JxlStreamLayout LayoutOf(string id) => id.Contains("wide", StringComparison.Ordinal) ? new(2, 9) : new(1, 1);

    private static JxlModularStream[] Streams(JxlEncodeTrace trace, JxlStreamLayout layout) =>
        [
            .. Enumerable
                .Range(0, layout.Count)
                .Where(id => trace.Has($"stream/{id}/transforms"))
                .Select(id => new JxlModularStream(id, KindOf(id, layout), Image(trace, id))),
        ];

    private static JxlEncodeImage Image(JxlEncodeTrace trace, int id)
    {
        var image = new JxlEncodeImage(0, 0, 8);
        image.Transforms.AddRange(
            trace
                .Values<int>($"stream/{id}/transforms")
                .Chunk(7)
                .Select(t => new JxlEncodeTransform((JxlTransformId)t[0], t[1], t[2], t[3], t[4], t[5], (JxlPredictor)t[6]))
        );
        for (int c = 0; trace.Has($"stream/{id}/channel/{c}"); c++)
        {
            int[] size = trace.Dims($"stream/{id}/channel/{c}");
            image.Channels.Add(new JxlEncodeChannel(size[1], size[0], 0, 0, trace.Values<int>($"stream/{id}/channel/{c}")));
        }

        return image;
    }

    private static JxlModularStreamKind KindOf(int id, JxlStreamLayout layout) =>
        id == JxlStreamLayout.Global || id >= layout.ModularAc(0) ? JxlModularStreamKind.Samples
        : id >= layout.QuantTable(0) ? JxlModularStreamKind.QuantTable
        : id >= layout.AcMetadata(0) ? JxlModularStreamKind.AcMetadata
        : JxlModularStreamKind.VarDctDc;

    // The codes a frame writes with approximate histograms, first the tree's and then the samples'; the others are of
    // context maps and coefficient orders, or are only measured.
    private static IEnumerable<string> ModularCodes(JxlEncodeTrace trace) =>
        Enumerable
            .Range(0, int.MaxValue)
            .Select(n => $"code/{n}")
            .TakeWhile(name => trace.Has($"{name}/params"))
            .Where(name =>
                trace.Values<uint>($"{name}/params") is var values
                && values[4] == (uint)JxlHistogramStrategy.Approximate
                && values[6] == 1
            );

    private static uint[] Pairs(JxlTokenBuffer tokens) => MemoryMarshal.Cast<JxlToken, uint>(tokens.Tokens).ToArray();

    // The sections of a file's only frame, in the order of their numbers.
    private static byte[][] Sections(byte[] encoded)
    {
        var limits = new JxlReadLimits(DecodeLimits.Default.MaxMetadataBytes, DecodeLimits.Default.MaxItems);
        using IByteSource source = ByteSource.FromMemory(encoded);
        JxlCodestream codestream = JxlCodestream.Open(source, limits, CancellationToken.None);
        byte[] file = new byte[codestream.Length];
        codestream.Fetch(0, file);
        JxlHeaderInfo info = JxlHeader.Read(file, limits);
        var reader = new JxlBitReader(file.AsMemory((int)info.FirstFrameOffset));
        JxlFrameHeader header = JxlFrameHeader.Read(JxlFields.Reading(reader), info.Codec, isPreview: false);
        long entries = JxlToc.Entries(header.Dimensions(info.Codec), header.Passes.NumPasses);
        JxlToc toc = JxlToc.Read(reader, entries, new JxlDecodeBudget(DecodeLimits.Default));
        int start = (int)(info.FirstFrameOffset + (reader.Position / 8));
        byte[][] sections = new byte[entries][];
        for (int i = 0; i < sections.Length; i++)
        {
            int size = (int)toc.Sizes[i];
            sections[toc.Ids[i]] = file[start..(start + size)];
            start += size;
        }

        return sections;
    }

    // The channels of one group of the wide picture as its section holds them, the transforms applied.
    private static JxlEncodeImage Decode(byte[] section, int group, JxlStreamLayout layout)
    {
        const int Width = 2056;
        const int Height = 8;
        int width = Math.Min(GroupDim, Width - (group * GroupDim));
        var decoded = new JxlModularImage(width, Height, 8);
        for (int c = 0; c < 3; c++)
        {
            decoded.Channels.Add(JxlChannel.Placeholder(width, Height, 0, 0));
        }

        JxlModularDecoder.Decode(
            new JxlBitReader(section),
            decoded,
            layout.ModularAc(group),
            0xFFFFFF,
            GroupDim,
            null,
            new JxlDecodeBudget(DecodeLimits.Default),
            default
        );
        var image = new JxlEncodeImage(width, Height, 8);
        image.Transforms.AddRange(decoded.Transforms.Select(Written));
        image.Channels.AddRange(
            decoded.Channels.Select(channel => new JxlEncodeChannel(
                channel.Width,
                channel.Height,
                channel.HShift,
                channel.VShift,
                channel.Pixels[..(channel.Width * channel.Height)]
            ))
        );
        return image;
    }

    // The tree of a section that has its own.
    private static JxlTreeNode[] TreeOf(byte[] section)
    {
        var reader = new JxlBitReader(section);
        JxlGroupHeader.Read(reader);
        return JxlMaTree.Read(reader, JxlMaTree.MaxTreeSize, new JxlDecodeBudget(DecodeLimits.Default), default).Nodes;
    }

    private static JxlEncodeTransform Written(JxlTransform transform) =>
        new(
            transform.Id,
            transform.BeginC,
            transform.RctType,
            transform.NumC,
            transform.NbColors,
            transform.NbDeltas,
            transform.Predictor
        );

    private static JxlModularStream Zeros(int id, JxlModularStreamKind kind, int samples)
    {
        var image = new JxlEncodeImage(samples, 1, 8);
        image.Channels.Add(new JxlEncodeChannel(samples, 1, 0, 0, new int[samples]));
        return new JxlModularStream(id, kind, image);
    }

    // A channel of 600 by 40 samples in three groups.
    private static (List<JxlModularStream> Streams, JxlStreamLayout Layout) FormulaStreams() =>
        Cut(600, 40, channels: 1, (_, x, y) => ((x * x / 97) + (y * 5) + (x / 40 % 3 * 30)) & 255);

    private static (List<JxlModularStream> Streams, JxlStreamLayout Layout) MosaicStreams(int size)
    {
        using PixelBuffer mosaic = JxlEncodeCorpus.Mosaic(size);
        return Cut(size, size, channels: 3, (c, x, y) => mosaic.GetRow(0, y)[(3 * x) + c]);
    }

    private static (List<JxlModularStream> Streams, JxlStreamLayout Layout) Cut(
        int width,
        int height,
        int channels,
        Func<int, int, int, int> sample
    )
    {
        int across = (width + GroupDim - 1) / GroupDim;
        int down = (height + GroupDim - 1) / GroupDim;
        var layout = new JxlStreamLayout(1, across * down);
        var streams = new List<JxlModularStream>();
        for (int g = 0; g < across * down; g++)
        {
            int left = g % across * GroupDim;
            int top = g / across * GroupDim;
            int columns = Math.Min(GroupDim, width - left);
            int rows = Math.Min(GroupDim, height - top);
            var image = new JxlEncodeImage(columns, rows, 8);
            for (int c = 0; c < channels; c++)
            {
                int[] samples = new int[columns * rows];
                for (int i = 0; i < samples.Length; i++)
                {
                    samples[i] = sample(c, left + (i % columns), top + (i / columns));
                }

                image.Channels.Add(new JxlEncodeChannel(columns, rows, 0, 0, samples));
            }

            streams.Add(new JxlModularStream(layout.ModularAc(g), JxlModularStreamKind.Samples, image));
        }

        return (streams, layout);
    }
}
