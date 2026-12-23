using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Container;
using Darkraise.Imaging.Codecs.JpegXl.Encoding;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl.Encoding;

// The writer over states filled from the reference's traces. What JxlTraceState takes from a stream's own channels proves
// how that stream is laid out, not where its values come from.
public sealed class JxlVarDctWriterTests
{
    private const uint NaturalOrders = 0;

    public static TheoryData<string> Cases => [.. JxlTraceState.Ids()];

    // A frame of one group has one section for everything.
    public static TheoryData<string> CasesOfSeveralGroups =>
        [.. JxlTraceState.Ids().Where(id => JxlTraceState.Sections(id).Count > 1)];

    public static TheoryData<string> LossyCasesOfSeveralGroups =>
        [
            .. JxlTraceState
                .Ids()
                .Where(id => id.StartsWith("lossy-", StringComparison.Ordinal) && JxlTraceState.Sections(id).Count > 1),
        ];

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_streams_hold_the_reference_channels(string id)
    {
        var (state, trace, writer) = JxlTraceState.Load(id);

        IReadOnlyList<JxlModularStream> streams = writer.CreateStreams(TestContext.Current.CancellationToken);

        JxlStreamLayout layout = writer.Modular.Layout;
        Assert.Equal(
            Enumerable.Range(1, layout.ModularAc(0) - 1).Where(stream => trace.Has($"stream/{stream}/transforms")),
            streams.Select(stream => stream.Id).Order()
        );
        foreach (JxlModularStream stream in streams)
        {
            Assert.Empty(stream.Image.Transforms);
            Assert.Equal(0, stream.Image.MetaChannels);
            Assert.False(trace.Has($"stream/{stream.Id}/channel/{stream.Image.Channels.Count}"));
            for (int c = 0; c < stream.Image.Channels.Count; c++)
            {
                JxlEncodeChannel channel = stream.Image.Channels[c];
                Assert.Equal<int[]>(trace.Dims($"stream/{stream.Id}/channel/{c}"), [channel.Height, channel.Width]);
                Assert.Equal(trace.Values<int>($"stream/{stream.Id}/channel/{c}"), channel.Samples);
            }
        }

        Assert.Equal((int)state.Dimensions.NumDcGroups, streams.Count(stream => stream.Kind == JxlModularStreamKind.VarDctDc));
        Assert.Equal((int)state.Dimensions.NumDcGroups, streams.Count(stream => stream.Kind == JxlModularStreamKind.AcMetadata));
        Assert.Equal(state.QuantTables.Count, streams.Count(stream => stream.Kind == JxlModularStreamKind.QuantTable));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_coefficient_orders_are_the_reference_ones(string id)
    {
        var (_, trace, writer) = JxlTraceState.Load(id);

        var (used, orders) = writer.ChooseOrders(TestContext.Current.CancellationToken);

        Assert.Equal(trace.Values<uint>("used_orders")[0], used);
        uint[] expected = trace.Values<uint>("coefficient_orders");
        Assert.Equal(expected[..orders.Length], Array.ConvertAll(orders, position => (uint)position));
        Assert.All(expected[orders.Length..], position => Assert.Equal(0u, position));
    }

    // The coder's calls are numbered over a whole encode; the orders' has the 8 contexts of a permutation.
    [Theory]
    [MemberData(nameof(Cases))]
    public void The_orders_are_written_as_the_reference_permutations(string id)
    {
        var (_, trace, writer) = JxlTraceState.Load(id);
        var (used, orders) = writer.ChooseOrders(TestContext.Current.CancellationToken);

        JxlTokenBuffer tokens = JxlCoefficientOrders.Tokenize(used, orders);

        int call = JxlTraceState
            .WrittenCalls(trace)
            .SingleOrDefault(call => trace.Values<uint>($"code/{call}/params")[0] == 8, -1);
        Assert.Equal(used == NaturalOrders, call < 0);
        Assert.Equal(call < 0 ? [] : trace.Values<uint>($"code/{call}/tokens"), JxlTraceState.Flatten(tokens));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_groups_give_the_reference_tokens(string id)
    {
        var (state, trace, writer) = JxlTraceState.Load(id);
        uint[] orders = trace.Values<uint>("coefficient_orders");
        int call = JxlTraceState
            .WrittenCalls(trace)
            .Last(call => trace.Values<uint>($"code/{call}/params")[4] == (uint)JxlHistogramStrategy.Approximate);
        uint[] expected = trace.Values<uint>($"code/{call}/tokens");
        uint[] lengths = trace.Values<uint>($"code/{call}/stream_lengths");

        Assert.Equal((uint)state.BlockContexts.AcContexts, trace.Values<uint>($"code/{call}/params")[0]);
        Assert.Equal(state.Coefficients.Length, lengths.Length);
        int start = 0;
        for (int group = 0; group < lengths.Length; group++)
        {
            JxlTokenBuffer tokens = writer.TokenizeGroup(
                group,
                Array.ConvertAll(orders, position => (int)position),
                TestContext.Current.CancellationToken
            );

            int end = start + (2 * (int)lengths[group]);
            Assert.Equal(expected[start..end], JxlTraceState.Flatten(tokens));
            start = end;
        }

        Assert.Equal(expected.Length, start);
    }

    // Up to the modular global data. The first section of a frame begins with it, whether the frame has others or not.
    [Theory]
    [MemberData(nameof(Cases))]
    public void The_dc_global_section_begins_as_the_reference_one(string id)
    {
        var (_, _, writer) = JxlTraceState.Load(id);
        var bits = new JxlBitWriter();

        writer.WriteDcGlobal(bits);

        long length = bits.Position;
        bits.ZeroPadToByte();
        var expected = new JxlBitReader(JxlTraceState.Sections(id)[0].ToArray());
        var actual = new JxlBitReader(bits.Written.ToArray());
        for (long i = 0; i < length; i++)
        {
            Assert.True(expected.ReadBool() == actual.ReadBool(), $"Bit {i} of {length} differs.");
        }
    }

    // A JPEG's quantisation table is a modular stream inside its section, so the lossy frames alone.
    [Theory]
    [MemberData(nameof(LossyCasesOfSeveralGroups))]
    public void The_ac_global_section_is_the_reference_one(string id)
    {
        var (state, _, writer) = JxlTraceState.Load(id);
        writer.Prepare(TestContext.Current.CancellationToken);
        var bits = new JxlBitWriter();

        writer.WriteAcGlobal(bits, TestContext.Current.CancellationToken);

        bits.ZeroPadToByte();
        Assert.Equal(JxlTraceState.Sections(id)[1 + (int)state.Dimensions.NumDcGroups].ToArray(), bits.Written.ToArray());
    }

    [Theory]
    [MemberData(nameof(CasesOfSeveralGroups))]
    public void The_ac_group_sections_are_the_reference_ones(string id)
    {
        var (state, _, writer) = JxlTraceState.Load(id);
        IReadOnlyList<ReadOnlyMemory<byte>> sections = JxlTraceState.Sections(id);
        writer.Prepare(TestContext.Current.CancellationToken);

        Assert.Equal(2 + (int)state.Dimensions.NumDcGroups + state.Coefficients.Length, sections.Count);
        for (int group = 0; group < state.Coefficients.Length; group++)
        {
            var bits = new JxlBitWriter();
            writer.WriteAcGroup(bits, group, TestContext.Current.CancellationToken);
            bits.ZeroPadToByte();
            Assert.Equal(sections[2 + (int)state.Dimensions.NumDcGroups + group].ToArray(), bits.Written.ToArray());
        }
    }

    // The corpus has no picture large enough for thresholds, so the decoder's own arithmetic is the reference here.
    [Fact]
    public void Block_contexts_with_thresholds_are_the_decoders()
    {
        int[][] dcThresholds =
        [
            [-3],
            [-40, 25],
            [2],
        ];
        uint[] quantFieldThresholds = [4, 11];
        byte[] map = [.. Enumerable.Range(0, 3 * JxlCoeffOrder.NumOrders * 12 * 3).Select(i => (byte)(i * 7 % 8))];
        var contexts = new JxlBlockContexts(dcThresholds, quantFieldThresholds, map, 8);
        var decoded = ReadBlockContexts(dcThresholds, quantFieldThresholds, map);

        Assert.Equal(decoded.NumAcContexts, contexts.AcContexts);
        for (int channel = 0; channel < 3; channel++)
        {
            for (int order = 0; order < JxlCoeffOrder.NumOrders; order++)
            {
                foreach (int quantField in (int[])[1, 4, 5, 11, 12, 256])
                {
                    for (int dcBucket = 0; dcBucket < 12; dcBucket++)
                    {
                        Assert.Equal(
                            decoded.Context(dcBucket, quantField, order, channel),
                            contexts.Context(dcBucket, quantField, order, channel)
                        );
                    }
                }
            }
        }

        for (int blockContext = 0; blockContext < 8; blockContext++)
        {
            Assert.Equal(decoded.ZeroDensityContextsOffset(blockContext), contexts.ZeroDensityOffset(blockContext));
            for (int nonZeros = 0; nonZeros <= 70; nonZeros++)
            {
                Assert.Equal(decoded.NonZeroContext(nonZeros, blockContext), contexts.NonZeroContext(nonZeros, blockContext));
            }
        }

        int[] x = [-4, -3, -2, 9];
        int[] y = [-41, -40, 25, 26];
        int[] b = [1, 2, 3, -7];
        byte[] buckets = new byte[4];
        JxlDcDequant.Dequantize(
            [new float[4], new float[4], new float[4]],
            buckets,
            stride: 4,
            x0: 0,
            y0: 0,
            groupWidth: 4,
            groupHeight: 1,
            quantY: y,
            quantX: x,
            quantB: b,
            dcFactors: [1, 1, 1],
            mul: 1,
            cflFactors: [0, 0, 0],
            decoded,
            JxlChromaSubsampling.Full
        );
        Assert.Equal(buckets, Enumerable.Range(0, 4).Select(i => (byte)contexts.DcBucket(x[i], y[i], b[i])));
    }

    [Theory]
    [InlineData("lossy-photo-d1-e7")]
    [InlineData("jpeg-photo-444-e7")]
    public void The_dc_global_fields_are_read_back(string id)
    {
        var (state, _, writer) = JxlTraceState.Load(id);
        state.BlockContexts = JxlBlockContexts.Default;
        state.GlobalScale = 4513;
        state.QuantDc = 23;
        var bits = new JxlBitWriter();
        writer.WriteDcGlobal(bits);
        long end = bits.Position;
        bits.ZeroPadToByte();

        var reader = new JxlBitReader(bits.Written.ToArray());
        var matrices = new JxlQuantWeights();
        matrices.DecodeDc(reader);
        JxlQuantizer quantizer = JxlQuantizer.Read(reader, matrices);
        JxlBlockContextMap contexts = JxlBlockContextMap.Read(reader);
        JxlColorCorrelation correlation = JxlColorCorrelation.Read(reader);

        Assert.Equal(end, reader.Position);
        Assert.Equal(65536f / 4513, quantizer.InvGlobalScale);
        Assert.Equal(65536f / 4513 / 23, quantizer.InvQuantDc);
        Assert.Equal(contexts.NumAcContexts, state.BlockContexts.AcContexts);
        bool isJpeg = writer.Parameters.Kind == JxlFrameKind.Jpeg;
        Assert.Equal(isJpeg, correlation.IsJpegCompatible);
        Assert.Equal(isJpeg ? [0f, 0f, 0f] : [0f, 0f, 1f], correlation.DcFactors);

        // Half floats of 128 times the step, which hold the default steps and the ones the state cut to them.
        Assert.Equal(isJpeg ? state.DcQuant! : [1f / 4096, 1f / 512, 1f / 256], matrices.DcQuant);
    }

    // A subsampled JPEG's chroma may be held without the zeros after its last block.
    [Fact]
    public void Chroma_arrays_may_end_after_their_last_block()
    {
        var (state, _, writer) = JxlTraceState.Load("jpeg-photo-420-e7");
        var (used, orders) = writer.ChooseOrders(TestContext.Current.CancellationToken);
        uint[] tokens = JxlTraceState.Flatten(writer.TokenizeGroup(1, orders, TestContext.Current.CancellationToken));
        foreach (int[][] group in state.Coefficients)
        {
            group[0] = group[0][..(group[1].Length / 4)];
            group[2] = group[2][..(group[1].Length / 4)];
        }

        var (shortUsed, shortOrders) = writer.ChooseOrders(TestContext.Current.CancellationToken);

        Assert.Equal(used, shortUsed);
        Assert.Equal(orders, shortOrders);
        Assert.Equal(tokens, JxlTraceState.Flatten(writer.TokenizeGroup(1, orders, TestContext.Current.CancellationToken)));
    }

    [Fact]
    public void A_cancelled_token_stops_each_stage()
    {
        var (_, _, writer) = JxlTraceState.Load("lossy-photo-d1-e7");
        var (_, orders) = writer.ChooseOrders(TestContext.Current.CancellationToken);
        var cancelled = new CancellationToken(canceled: true);

        Assert.Throws<OperationCanceledException>(() => writer.CreateStreams(cancelled));
        Assert.Throws<OperationCanceledException>(() => writer.ChooseOrders(cancelled));
        Assert.Throws<OperationCanceledException>(() => writer.TokenizeGroup(0, orders, cancelled));
    }

    [Fact]
    public void A_table_that_is_not_raw_is_refused()
    {
        var (state, _, writer) = JxlTraceState.Load("lossy-photo-d1-e7");
        state.QuantTables[0] = new JxlQuantEncoding(JxlQuantMode.Dct);

        Assert.Throws<ArgumentException>(() => writer.CreateStreams(TestContext.Current.CancellationToken));
    }

    // The map in its simple form, three bits an entry, so that no entropy coder takes part.
    private static JxlBlockContextMap ReadBlockContexts(int[][] dcThresholds, uint[] quantFieldThresholds, byte[] map)
    {
        var bits = new JxlBitWriter();
        bits.WriteBool(false);
        foreach (int[] thresholds in dcThresholds)
        {
            bits.WriteBits((ulong)thresholds.Length, 4);
            foreach (int threshold in thresholds)
            {
                // The distribution of 16 bits from 272 or, below 16, of 4 bits, over the sign in the lowest bit.
                uint packed = threshold < 0 ? (uint)(-2 * threshold) - 1 : 2 * (uint)threshold;
                bits.WriteBits(packed < 16 ? 0u : 1u, 2);
                bits.WriteBits(packed < 16 ? packed : packed - 16, packed < 16 ? 4 : 8);
            }
        }

        bits.WriteBits((ulong)quantFieldThresholds.Length, 4);
        foreach (uint threshold in quantFieldThresholds)
        {
            bits.WriteBits(threshold <= 4 ? 0u : 1u, 2);
            bits.WriteBits(threshold <= 4 ? threshold - 1 : threshold - 5, threshold <= 4 ? 2 : 3);
        }

        bits.WriteBits(1, 1);
        bits.WriteBits(3, 2);
        foreach (byte entry in map)
        {
            bits.WriteBits(entry, 3);
        }

        bits.ZeroPadToByte();
        return JxlBlockContextMap.Read(new JxlBitReader(bits.Written.ToArray()));
    }
}

// A VarDCT frame's state as the reference had it, from the records of a case's trace.
internal static class JxlTraceState
{
    private static readonly JxlReadLimits Limits = new(DecodeLimits.Default.MaxMetadataBytes, DecodeLimits.Default.MaxItems);

    public static IEnumerable<string> Ids()
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(JxlEncodeCorpus.Root, "encode.json")));
        return
        [
            .. document
                .RootElement.GetProperty("cases")
                .EnumerateArray()
                .Where(entry => entry.GetProperty("kind").GetString() != "lossless")
                .Select(entry => entry.GetProperty("id").GetString()!),
        ];
    }

    public static (JxlVarDctState State, JxlEncodeTrace Trace, JxlVarDctWriter Writer) Load(string id)
    {
        JsonElement entry = JxlEncodeCorpus.Case(id);
        JxlEncodeTrace trace = JxlEncodeCorpus.Trace(id);
        var parameters = new JxlEncoderParameters(
            Enum.Parse<JxlFrameKind>(entry.GetProperty("kind").GetString()!, ignoreCase: true),
            entry.TryGetProperty("distance", out JsonElement distance) ? distance.GetSingle() : 0,
            entry.GetProperty("effort").GetInt32()
        );
        var (header, dimensions, _, _) = ReadHeader(id);
        var state = new JxlVarDctState(header, dimensions);
        var layout = new JxlStreamLayout((int)dimensions.NumDcGroups, (int)dimensions.NumGroups);
        for (int group = 0; group < state.Coefficients.Length; group++)
        {
            state.Coefficients[group] = [.. Enumerable.Range(0, 3).Select(c => trace.Values<int>($"coefficients/{group}/{c}"))];
        }

        trace.Values<byte>("epf_sharpness").CopyTo(state.EpfSharpness, 0);
        byte[] map = trace.Values<byte>("block_context/map");
        state.BlockContexts = new JxlBlockContexts(
            [.. Enumerable.Range(0, 3).Select(c => trace.Values<int>($"block_context/dc_thresholds/{c}"))],
            trace.Values<uint>("block_context/qf_thresholds"),
            map,
            map.Max() + 1
        );
        FillDc(state, trace);
        if (parameters.Kind == JxlFrameKind.Lossy)
        {
            trace.Values<byte>("ac_strategy").CopyTo(state.Strategy, 0);
            trace.Values<int>("raw_quant_field").CopyTo(state.QuantField, 0);
            trace.Values<sbyte>("ytox").CopyTo(state.YToX, 0);
            trace.Values<sbyte>("ytob").CopyTo(state.YToB, 0);
            state.GlobalScale = trace.Values<int>("quantizer")[0];
            state.QuantDc = trace.Values<int>("quantizer")[1];
            FillQuantisedField(state, trace, layout);
        }
        else
        {
            FillJpeg(state, trace, layout);
        }

        return (
            state,
            trace,
            new JxlVarDctWriter(state, parameters, new JxlModularWriter(parameters, layout, localTrees: false))
        );
    }

    // The numbers of the entropy coder's calls that wrote, not only estimated.
    public static IEnumerable<int> WrittenCalls(JxlEncodeTrace trace)
    {
        for (int call = 0; trace.Has($"code/{call}/params"); call++)
        {
            if (trace.Values<uint>($"code/{call}/params")[6] == 1)
            {
                yield return call;
            }
        }
    }

    public static uint[] Flatten(JxlTokenBuffer tokens)
    {
        uint[] values = new uint[2 * tokens.Count];
        for (int i = 0; i < tokens.Count; i++)
        {
            values[2 * i] = tokens.Tokens[i].Context;
            values[(2 * i) + 1] = tokens.Tokens[i].Value;
        }

        return values;
    }

    // The sections of the reference file's frame, by number.
    public static IReadOnlyList<ReadOnlyMemory<byte>> Sections(string id)
    {
        var (header, dimensions, reader, frame) = ReadHeader(id);
        var toc = JxlToc.Read(
            reader,
            JxlToc.Entries(dimensions, header.Passes.NumPasses),
            new JxlDecodeBudget(DecodeLimits.Default)
        );
        var sections = new ReadOnlyMemory<byte>[toc.Ids.Length];
        int position = (int)(reader.Position / 8);
        for (int i = 0; i < sections.Length; i++)
        {
            sections[toc.Ids[i]] = frame.Slice(position, (int)toc.Sizes[i]);
            position += (int)toc.Sizes[i];
        }

        return sections;
    }

    private static (
        JxlFrameHeader Header,
        JxlFrameDimensions Dimensions,
        JxlBitReader Reader,
        ReadOnlyMemory<byte> Frame
    ) ReadHeader(string id)
    {
        using IByteSource source = ByteSource.FromMemory(JxlEncodeCorpus.Encoded(id));
        JxlCodestream codestream = JxlCodestream.Open(source, Limits, CancellationToken.None);
        byte[] file = new byte[codestream.Length];
        codestream.Fetch(0, file);
        JxlHeaderInfo info = JxlHeader.Read(file, Limits);
        ReadOnlyMemory<byte> frame = file.AsMemory((int)info.FirstFrameOffset);
        var reader = new JxlBitReader(frame);
        JxlFrameHeader header = JxlFrameHeader.Read(JxlFields.Reading(reader), info.Codec, isPreview: false);
        return (header, header.Dimensions(info.Codec), reader, frame);
    }

    // No record holds the quantised DC but the streams' channels Y, X and B.
    private static void FillDc(JxlVarDctState state, JxlEncodeTrace trace)
    {
        for (int c = 0; c < 3; c++)
        {
            int hshift = state.Header.ChromaSubsampling.HShift(c);
            int vshift = state.Header.ChromaSubsampling.VShift(c);
            int width = state.XBlocks >> hshift;
            int[] plane = new int[width * (state.YBlocks >> vshift)];
            for (int group = 0; group < state.Dimensions.NumDcGroups; group++)
            {
                JxlBlockRect blocks = state.DcGroupBlocks(group);
                string name = $"stream/{JxlStreamLayout.VarDctDc(group)}/channel/{(c < 2 ? c ^ 1 : c)}";
                int[] dims = trace.Dims(name);
                int[] values = trace.Values<int>(name);
                for (int y = 0; y < dims[0]; y++)
                {
                    int target = (((blocks.Y >> vshift) + y) * width) + (blocks.X >> hshift);
                    values.AsSpan(y * dims[1], dims[1]).CopyTo(plane.AsSpan(target));
                }
            }

            state.Dc[c] = plane;
        }
    }

    // The record of the quant field is older than the quantisation, which may change the value at a transform's first
    // block; only the stream has the last one.
    private static void FillQuantisedField(JxlVarDctState state, JxlEncodeTrace trace, JxlStreamLayout layout)
    {
        for (int group = 0; group < state.Dimensions.NumDcGroups; group++)
        {
            int[] metadata = trace.Values<int>($"stream/{layout.AcMetadata(group)}/channel/2");
            JxlBlockRect blocks = state.DcGroupBlocks(group);
            int next = metadata.Length / 2;
            for (int i = 0; i < blocks.Width * blocks.Height; i++)
            {
                int at = ((blocks.Y + (i / blocks.Width)) * state.XBlocks) + blocks.X + (i % blocks.Width);
                if ((state.Strategy[at] & 1) != 0)
                {
                    state.QuantField[at] = metadata[next++] + 1;
                }
            }
        }
    }

    // A JPEG's trace has its metadata and table only as streams. Every transform is an 8x8 one. One DC group.
    private static void FillJpeg(JxlVarDctState state, JxlEncodeTrace trace, JxlStreamLayout layout)
    {
        string metadata = $"stream/{layout.AcMetadata(0)}/channel/";
        int[] transforms = trace.Values<int>(metadata + "2");
        int blocks = state.XBlocks * state.YBlocks;
        Assert.Equal(2 * blocks, transforms.Length);
        for (int i = 0; i < blocks; i++)
        {
            state.Strategy[i] = (byte)((transforms[i] << 1) | 1);
            state.QuantField[i] = transforms[blocks + i] + 1;
        }

        Array.ConvertAll(trace.Values<int>(metadata + "0"), value => (sbyte)value).CopyTo(state.YToX, 0);
        Array.ConvertAll(trace.Values<int>(metadata + "1"), value => (sbyte)value).CopyTo(state.YToB, 0);
        string table = $"stream/{layout.QuantTable(0)}/channel/";
        int[] values = [.. Enumerable.Range(0, 3).SelectMany(c => trace.Values<int>(table + c))];
        state.QuantTables[0] = new JxlQuantEncoding(JxlQuantMode.Raw, RawTable: values, RawDenominator: 1f / 2040);

        // As a half float of 128 times the step, cut off, gives them back.
        state.DcQuant = [.. Enumerable.Range(0, 3).Select(c => Cut(values[64 * c] * 128 / 2040f) / 128)];
        state.GlobalScale = 65536;
        state.QuantDc = 1;
    }

    private static float Cut(float value) => BitConverter.UInt32BitsToSingle(BitConverter.SingleToUInt32Bits(value) & ~0x1FFFu);
}
