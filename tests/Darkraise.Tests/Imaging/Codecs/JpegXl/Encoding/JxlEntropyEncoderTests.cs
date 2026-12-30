using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Container;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl.Encoding;

public sealed class JxlEntropyEncoderTests
{
    private static readonly JxlReadLimits Limits = new(DecodeLimits.Default.MaxMetadataBytes, DecodeLimits.Default.MaxItems);

    public static TheoryData<string> Cases
    {
        get
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(JxlEncodeCorpus.Root, "encode.json")));
            return
            [
                .. document
                    .RootElement.GetProperty("cases")
                    .EnumerateArray()
                    .Select(entry => entry.GetProperty("id").GetString()!),
            ];
        }
    }

    // Every call libjxl makes for a case, nested ones included, gives its context map, configurations, prefix or ANS choice,
    // LZ77 choice, cost and count of bits. What is written is read back, and libjxl's file holds the same bits.
    [Theory]
    [MemberData(nameof(Cases))]
    public void The_codes_of_a_reference_encode_are_built_again(string id)
    {
        JxlEncodeTrace trace = JxlEncodeCorpus.Trace(id);
        byte[] file = ReadCodestream(id);
        int call = 0;
        for (; trace.Has($"code/{call}/params"); call++)
        {
            string record = $"code/{call}/";
            uint[] search = trace.Values<uint>(record + "params");
            uint[] flat = trace.Values<uint>(record + "tokens");
            var streams = new List<(uint, uint)[]>();
            int position = 0;
            foreach (uint length in trace.Values<uint>(record + "stream_lengths"))
            {
                var stream = new (uint, uint)[length];
                for (int i = 0; i < length; i++, position += 2)
                {
                    stream[i] = (flat[position], flat[position + 1]);
                }

                streams.Add(stream);
            }

            // cjxl streams a picture over 2048 pixels. The codes of its samples and trees then keep the default
            // configuration instead of trying the fast ones, and an ANS code is written for eight-bit symbols, not seven,
            // which takes one bit more for each histogram's configuration.
            bool isStreamed = id == "lossless-wide-e7" && (JxlUintMethod)search[2] == JxlUintMethod.Fast;
            var parameters = new JxlHistogramParameters
            {
                Clustering = (JxlClustering)search[1],
                UintMethod = isStreamed ? JxlUintMethod.None : (JxlUintMethod)search[2],
                Lz77 = (JxlLz77Method)search[3],
                Strategy = (JxlHistogramStrategy)search[4],
                ForceHuffman = search[5] != 0,
                ImageWidths = Array.ConvertAll(trace.Values<uint>(record + "image_widths"), width => (int)width),
            };
            int contexts = (int)search[0];

            JxlEntropyCodes codes;
            long bits = 0;
            if (search[6] != 0)
            {
                // libjxl writes a JPEG's quantization tables twice, first only to read them back itself (calls 0 and 1).
                bool isInFile = !isStreamed && (call > 1 || !id.StartsWith("jpeg-", StringComparison.Ordinal));
                (codes, bits) = AssertReadBack(parameters, contexts, streams, isInFile ? file : null);
                bits += isStreamed && !codes.UsePrefixCode ? codes.UintConfigs.Length : 0;
            }
            else
            {
                codes = JxlEntropyEncoder.BuildCodes(
                    parameters,
                    contexts,
                    [.. streams.Select(Buffer)],
                    null,
                    TestContext.Current.CancellationToken
                );
            }

            uint[] expected = trace.Values<uint>(record + "result");
            Assert.Equal(
                (call, expected[0] != 0, expected[1] != 0, expected[2], (long)expected[4], (long)expected[5]),
                (call, codes.UsePrefixCode, codes.Lz77, codes.Lz77MinSymbol, codes.Cost, bits)
            );
            Assert.Equal(JxlLz77.MinLength, expected[3]);
            Assert.Equal(trace.Values<byte>(record + "context_map"), codes.ContextMap);
            Assert.Equal(
                trace.Values<uint>(record + "uint_configs"),
                codes.UintConfigs.SelectMany(config =>
                    new[] { (uint)config.SplitExponent, (uint)config.MsbInToken, (uint)config.LsbInToken }
                )
            );
        }

        Assert.True(call > 0);
    }

    private static Dictionary<
        string,
        (JxlHistogramParameters Parameters, int Contexts, (uint, uint)[][] Streams, bool UsePrefixCode, bool Lz77)
    > Streams { get; } = MakeStreams();

    private static Dictionary<
        string,
        (JxlHistogramParameters Parameters, int Contexts, (uint, uint)[][] Streams, bool UsePrefixCode, bool Lz77)
    > MakeStreams()
    {
        var plain = new JxlHistogramParameters { Lz77 = JxlLz77Method.None };
        var fast = new JxlHistogramParameters
        {
            Clustering = JxlClustering.Fast,
            UintMethod = JxlUintMethod.Fast,
            Lz77 = JxlLz77Method.None,
            Strategy = JxlHistogramStrategy.Approximate,
        };
        (uint, uint)[] rows = Repeat(4096, i => (0, (uint)((i % 64 * 7919 % 251) + (i / 1024))));
        (uint, uint)[] runs = Repeat(5000, i => ((uint)(i % 3), (uint)(i / 100 % 2 * 9)));
        (uint, uint)[] noise = Noise(200_000, 300);

        // Counts by the Fibonacci numbers, whose Huffman code is as long as it can be: 21 bits, cut to 15.
        uint[] values = [.. Enumerable.Range(0, 16).Select(i => (uint)i), 16, 20, 24, 28, 32, 40];
        var steep = new List<(uint, uint)>();
        for (int i = 0, count = 1, last = 0; i < values.Length; i++, (count, last) = (count + last, count))
        {
            steep.AddRange(Enumerable.Repeat((0u, values[i]), count));
        }

        return new()
        {
            ["no streams"] = (plain, 3, [], true, false),
            ["streams without tokens"] = (
                fast,
                2,
                [
                    [],
                    [],
                ],
                true,
                false
            ),
            ["one symbol in each context"] = (plain, 2, [Repeat(300, i => ((uint)(i % 2), (uint)(i % 2)))], true, false),
            ["one symbol in one of two contexts"] = (
                fast,
                2,
                [Repeat(3000, i => ((uint)(i % 2), i % 2 == 0 ? 5 : (uint)(i * i % 13)))],
                false,
                false
            ),
            ["two symbols"] = (plain, 1, [Repeat(300, i => (0, (uint)(i * i % 3)))], false, false),
            ["all symbols alike"] = (plain, 1, [Repeat(4096, i => (0, (uint)(i % 256)))], false, false),
            ["the greatest values"] = (
                plain,
                1,
                [Repeat(320, i => (0, i % 2 == 0 ? uint.MaxValue >> (i / 2 % 32) : 1u << (i / 2 % 32)))],
                false,
                false
            ),
            ["few contexts allowed"] = (plain with { MaxHistograms = 2 }, 300, [noise[..5000]], false, false),
            ["the fastest search"] = (
                new() { Clustering = JxlClustering.Fastest, UintMethod = JxlUintMethod.Fastest },
                300,
                [noise[..5000]],
                true,
                false
            ),
            ["many tokens and contexts"] = (fast, 300, [noise[..70_000], [], noise[70_000..]], false, false),
            ["a prefix code cut to 15 bits"] = (
                new()
                {
                    ForceHuffman = true,
                    Lz77 = JxlLz77Method.None,
                    UintMethod = JxlUintMethod.None,
                },
                1,
                [
                    [.. steep],
                ],
                true,
                false
            ),
            ["runs"] = (new(), 3, [runs], false, true),
            ["runs in rows"] = (new() { ImageWidths = [50] }, 3, [runs, runs], false, true),
            ["rows, greedily"] = (new() { Lz77 = JxlLz77Method.BackwardReferences }, 1, [rows], false, true),
            ["rows of a known length, greedily"] = (
                new() { Lz77 = JxlLz77Method.BackwardReferences, ImageWidths = [64] },
                1,
                [rows],
                false,
                true
            ),
            ["rows, at least cost"] = (new() { Lz77 = JxlLz77Method.Optimal }, 1, [rows], false, true),
            ["rows of a known length, at least cost"] = (
                new() { Lz77 = JxlLz77Method.Optimal, ImageWidths = [64] },
                1,
                [rows],
                false,
                true
            ),

            // The matches leave fewer than the hundred tokens ANS needs.
            ["runs, at least cost"] = (new() { Lz77 = JxlLz77Method.Optimal }, 3, [runs], true, true),

            // Length symbols start at 512 here.
            ["matches in a prefix code"] = (new() { Lz77 = JxlLz77Method.Optimal, ForceHuffman = true }, 1, [rows], true, true),
        };
    }

    public static TheoryData<string> StreamNames => [.. Streams.Keys];

    [Theory]
    [MemberData(nameof(StreamNames))]
    public void Tokens_are_read_back(string name)
    {
        var (parameters, contexts, streams, usePrefixCode, lz77) = Streams[name];

        var (codes, _) = AssertReadBack(parameters, contexts, streams);

        Assert.Equal((usePrefixCode, lz77), (codes.UsePrefixCode, codes.Lz77));
        Assert.True(codes.UintConfigs.Length <= Math.Min(parameters.MaxHistograms, 128));
    }

    [Fact]
    public void The_same_input_gives_the_same_bits()
    {
        var (parameters, contexts, streams, _, _) = Streams["many tokens and contexts"];

        Assert.Equal(Write(), Write());

        byte[] Write()
        {
            JxlTokenBuffer[] buffers = [.. streams.Select(Buffer)];
            var writer = new JxlBitWriter();
            CancellationToken cancellation = TestContext.Current.CancellationToken;
            JxlEntropyCodes codes = JxlEntropyEncoder.BuildCodes(parameters, contexts, buffers, writer, cancellation);
            foreach (JxlTokenBuffer buffer in buffers)
            {
                JxlEntropyEncoder.WriteTokens(buffer.Tokens, codes, 0, writer, cancellation);
            }

            writer.ZeroPadToByte();
            return writer.Written.ToArray();
        }
    }

    // The two references that embed a profile: one searched for its best matches, one of over 4,096 bytes greedily.
    [Theory]
    [InlineData("lossless-odd-p3-e7")]
    [InlineData("lossless-tiny-srgb-table-e7")]
    public void A_reference_profile_is_written_to_the_bit(string id)
    {
        byte[] file = ReadCodestream(id);
        JxlHeaderInfo info = JxlHeader.Read(file, Limits);

        var writer = new JxlBitWriter();
        JxlHeaderFields.WriteImageHeader(writer, info.Codec);
        JxlIccWriter.Write(writer, JxlEncodeCorpus.Profile(id), TestContext.Current.CancellationToken);
        writer.ZeroPadToByte();

        Assert.Equal(JxlEncodeCorpus.Profile(id), info.Icc);
        Assert.Equal(file[..(int)info.FirstFrameOffset], writer.Written.ToArray());
    }

    [Fact]
    public void Every_profile_of_the_corpus_is_read_back()
    {
        string folder = Path.Combine(JxlEncodeCorpus.Root, "cases");
        string[] files = Directory.GetFiles(folder, "*.icc");
        JxlHeaderInfo info = JxlHeader.Read(JxlEncodeCorpus.Encoded("lossless-odd-p3-e7"), Limits);
        byte[] noise = new byte[100_000];
        new Random(4).NextBytes(noise);
        foreach (byte[] profile in files.Select(File.ReadAllBytes).Append([1]).Append(noise))
        {
            var writer = new JxlBitWriter();
            JxlHeaderFields.WriteImageHeader(writer, info.Codec);
            JxlIccWriter.Write(writer, profile, TestContext.Current.CancellationToken);
            writer.ZeroPadToByte();

            Assert.Equal(profile, JxlHeader.Read(writer.Written, Limits).Icc);
        }

        Assert.NotEmpty(files);
    }

    [Fact]
    public void An_empty_profile_is_refused() =>
        Assert.Throws<ArgumentException>(() => JxlIccWriter.Write(new JxlBitWriter(), [], CancellationToken.None));

    [Fact]
    public void Block_contexts_are_read_back()
    {
        byte[] map = [.. Enumerable.Range(0, 3 * JxlCoeffOrder.NumOrders * 18).Select(i => (byte)(i % 16))];
        var writer = new JxlBitWriter();
        JxlContextMapEncoder.WriteBlockContexts(writer, JxlBlockContexts.Default, TestContext.Current.CancellationToken);
        JxlContextMapEncoder.WriteBlockContexts(
            writer,
            new JxlBlockContexts(
                [
                    [-3],
                    [0, 70_000],
                    [],
                ],
                [1, 200],
                map,
                16
            ),
            TestContext.Current.CancellationToken
        );
        long end = writer.Position;
        JxlBitReader reader = Read(writer);
        JxlBlockContextMap standard = JxlBlockContextMap.Read(reader);
        JxlBlockContextMap custom = JxlBlockContextMap.Read(reader);

        Assert.Equal(end, reader.Position);
        Assert.Equal(Entries(JxlBlockContextMap.Default, [0]), Entries(standard, [0]));
        Assert.Equal(
            [
                [-3],
                [0, 70_000],
                [],
            ],
            custom.DcThresholds
        );
        Assert.Equal([1u, 200u], custom.QfThresholds);
        Assert.Equal(map, Entries(custom, [1, 2, 201]));

        static byte[] Entries(JxlBlockContextMap map, int[] quantFields) =>
            [
                .. from channel in new[] { 1, 0, 2 }
                from order in Enumerable.Range(0, JxlCoeffOrder.NumOrders)
                from quantField in quantFields
                from dc in Enumerable.Range(0, map.NumDcCtxs)
                select (byte)map.Context(dc, quantField, order, channel),
            ];
    }

    [Fact]
    public void A_cancelled_token_stops_every_stage()
    {
        var cancelled = new CancellationToken(canceled: true);
        var (parameters, contexts, streams, _, _) = Streams["runs"];
        JxlTokenBuffer[] buffers = [.. streams.Select(Buffer)];
        JxlEntropyCodes codes = JxlEntropyEncoder.BuildCodes(parameters, contexts, buffers, null, CancellationToken.None);
        var histograms = new JxlHistogram[contexts];
        for (int i = 0; i < contexts; i++)
        {
            histograms[i] = new JxlHistogram();
            histograms[i].Add((uint)i);
        }

        var writer = new JxlBitWriter();
        Assert.Throws<OperationCanceledException>(() =>
            JxlHistogramClustering.Cluster(parameters, histograms, new byte[contexts], cancelled)
        );
        foreach (
            JxlLz77Method method in new[] { JxlLz77Method.RunLength, JxlLz77Method.BackwardReferences, JxlLz77Method.Optimal }
        )
        {
            Assert.Throws<OperationCanceledException>(() =>
                JxlLz77.Apply(parameters with { Lz77 = method }, contexts, buffers, 224, cancelled)
            );
        }

        Assert.Throws<OperationCanceledException>(() =>
            JxlEntropyEncoder.BuildCodes(parameters, contexts, buffers, writer, cancelled)
        );
        Assert.Throws<OperationCanceledException>(() =>
            JxlEntropyEncoder.WriteTokens(buffers[0].Tokens, codes, 0, writer, cancelled)
        );
    }

    // Writes the codes and each stream of its own, and reads the values back in the contexts they were given. The bits of
    // each are looked for in reference, when it is given.
    private static (JxlEntropyCodes Codes, long HeaderBits) AssertReadBack(
        JxlHistogramParameters parameters,
        int contexts,
        IReadOnlyList<(uint Context, uint Value)[]> streams,
        byte[]? reference = null
    )
    {
        JxlTokenBuffer[] buffers = [.. streams.Select(Buffer)];
        var header = new JxlBitWriter();
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        JxlEntropyCodes codes = JxlEntropyEncoder.BuildCodes(parameters, contexts, buffers, header, cancellation);
        long headerBits = header.Position;
        long symbols = contexts + streams.Sum(stream => (long)stream.Length);
        JxlBitReader reader = Read(header);
        var code = JxlEntropyCode.Read(reader, contexts, symbols);
        Assert.Equal(headerBits, reader.Position);
        Assert.True(reference is null || Holds(reference, header.Written, headerBits), "The reference has other codes.");
        for (int i = 0; i < streams.Count; i++)
        {
            var writer = new JxlBitWriter();
            JxlEntropyEncoder.WriteTokens(buffers[i].Tokens, codes, 0, writer, cancellation);
            long end = writer.Position;
            reader = Read(writer);
            int width = i < parameters.ImageWidths.Count ? parameters.ImageWidths[i] : 0;
            var decoder = JxlEntropyDecoder.Create(code, reader, symbols, width);
            for (int j = 0; j < streams[i].Length; j++)
            {
                uint value = decoder.ReadHybridUint((int)streams[i][j].Context);
                if (value != streams[i][j].Value)
                {
                    Assert.Fail($"Value {j} of stream {i} is read as {value}, not {streams[i][j].Value}.");
                }
            }

            decoder.CheckFinalState();
            Assert.Equal(end, reader.Position);
            Assert.True(
                reference is null || streams[i].Length == 0 || Holds(reference, writer.Written, end),
                $"The reference has another stream {i}."
            );
        }

        return (codes, headerBits);
    }

    // Whether the first count bits of bits are somewhere in file, at any bit.
    private static bool Holds(ReadOnlySpan<byte> file, ReadOnlySpan<byte> bits, long count)
    {
        // For each count of bits before the first whole byte of file: the whole bytes are searched, then the ends compared.
        for (int lead = 0; lead < 8 && lead <= count; lead++)
        {
            byte[] whole = new byte[(count - lead) / 8];
            for (int i = 0; i < whole.Length; i++)
            {
                int next = i + 1 < bits.Length ? bits[i + 1] << 8 : 0;
                whole[i] = (byte)((bits[i] | next) >> lead);
            }

            for (int from = 0; file[from..].IndexOf(whole) is >= 0 and int found; from++)
            {
                from += found;
                long start = (from * 8L) - lead;
                bool isSame = start >= 0 && start + count <= file.Length * 8L;
                for (long i = 0; isSame && i < count; i = i == lead - 1 ? lead + (whole.Length * 8L) : i + 1)
                {
                    isSame = BitAt(file, start + i) == BitAt(bits, i);
                }

                if (isSame)
                {
                    return true;
                }
            }
        }

        return false;

        static int BitAt(ReadOnlySpan<byte> bytes, long position) => (bytes[(int)(position / 8)] >> (int)(position % 8)) & 1;
    }

    private static byte[] ReadCodestream(string id)
    {
        using IByteSource source = ByteSource.FromMemory(JxlEncodeCorpus.Encoded(id));
        JxlCodestream codestream = JxlCodestream.Open(source, Limits, CancellationToken.None);
        byte[] bytes = new byte[codestream.Length];
        codestream.Fetch(0, bytes);
        return bytes;
    }

    private static JxlTokenBuffer Buffer((uint Context, uint Value)[] tokens)
    {
        var buffer = new JxlTokenBuffer();
        buffer.Reserve(tokens.Length);
        foreach (var (context, value) in tokens)
        {
            buffer.Add(context, value);
        }

        return buffer;
    }

    private static (uint, uint)[] Repeat(int count, Func<int, (uint, uint)> token) =>
        [.. Enumerable.Range(0, count).Select(token)];

    // Values that halve in number from one to the next, more slowly in later contexts.
    private static (uint, uint)[] Noise(int count, int contexts)
    {
        var random = new Random(3);
        return Repeat(
            count,
            _ =>
            {
                int context = random.Next(contexts);
                return ((uint)context, (uint)(-Math.Log(1 - random.NextDouble()) * (1 + (context / 4))));
            }
        );
    }

    private static JxlBitReader Read(JxlBitWriter writer)
    {
        writer.ZeroPadToByte();
        return new JxlBitReader(writer.Written.ToArray());
    }
}
