using System.Text.Json;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Hevc;

// cabac-init.json: HM's ContextModel::init for every initValue at slice QPs -12 to 51. cabac.json: HM's TDecBinCABAC
// reading seeded runs of regular, bypass and terminating bins that its TEncBinCABAC wrote. binarization.json: TDecSbac's
// truncated unary, Exp-Golomb, coeff_abs_level_remaining and last-position readers on values TEncSbac wrote, each run
// ending in a terminating bin of 1.
public sealed class CabacVectorTests
{
    public static TheoryData<int> InitCases => HevcVectors.Indexes("cabac-init");

    [Theory]
    [MemberData(nameof(InitCases))]
    public void Context_initialization_matches_HM(int index)
    {
        JsonElement vector = HevcVectors.Load("cabac-init")[index];
        JsonElement input = vector.GetProperty("in");
        int initValue = input.GetProperty("initValue").GetInt32();
        int qpFrom = input.GetProperty("qpFrom").GetInt32();
        byte[] expected = Convert.FromHexString(vector.GetProperty("out").GetProperty("states").GetString()!);
        byte[] states = new byte[expected.Length];

        for (int i = 0; i < states.Length; i++)
            states[i] = HevcContexts.InitialState(qpFrom + i, initValue);

        Assert.Equal(expected, states);
    }

    [Fact]
    public void Initialization_vectors_cover_every_init_value_and_slice_qp()
    {
        IReadOnlyList<JsonElement> cases = HevcVectors.Load("cabac-init");
        Assert.Equal(
            Enumerable.Range(0, 256),
            cases.Select(v => v.GetProperty("in").GetProperty("initValue").GetInt32()).Order()
        );
        foreach (JsonElement vector in cases)
        {
            // From the lowest SliceQpY (-QpBdOffsetY at depth 10) through 51.
            Assert.Equal(-12, vector.GetProperty("in").GetProperty("qpFrom").GetInt32());
            Assert.Equal(64 * 2, vector.GetProperty("out").GetProperty("states").GetString()!.Length);
        }
    }

    [Fact]
    public void Slice_initialization_sets_every_context_from_its_table()
    {
        byte[] low = new byte[HevcContexts.Count];
        byte[] high = new byte[HevcContexts.Count];

        HevcContexts.Initialize(low, -12);
        HevcContexts.Initialize(high, 51);

        // HM's I-slice initValues: split_cu_flag 139, 141, 157; sao_type_idx 200; the luma
        // last_sig_coeff_x_prefix starts 110 and its chroma contexts 108, 123, 63.
        Assert.Equal(HevcContexts.InitialState(0, 139), low[HevcContexts.SplitCuFlag]);
        Assert.Equal(HevcContexts.InitialState(51, 157), high[HevcContexts.SplitCuFlag + 2]);
        Assert.Equal(HevcContexts.InitialState(51, 200), high[HevcContexts.SaoTypeIdx]);
        Assert.Equal(HevcContexts.InitialState(51, 110), high[HevcContexts.LastX]);
        Assert.Equal(HevcContexts.InitialState(51, 63), high[HevcContexts.LastY + 17]);
        Assert.Equal(HevcContexts.AbsFlag + 6, HevcContexts.Count);
    }

    public static TheoryData<int> EngineCases => HevcVectors.Indexes("cabac");

    [Theory]
    [MemberData(nameof(EngineCases))]
    public void Engine_matches_HM(int index)
    {
        JsonElement vector = HevcVectors.Load("cabac")[index];
        JsonElement input = vector.GetProperty("in");
        JsonElement output = vector.GetProperty("out");
        int qp = input.GetProperty("qp").GetInt32();
        byte[] contexts =
        [
            .. input.GetProperty("initValues").EnumerateArray().Select(e => HevcContexts.InitialState(qp, e.GetInt32())),
        ];
        byte[] ops = Convert.FromHexString(input.GetProperty("ops").GetString()!);
        byte[] bytes = Convert.FromHexString(input.GetProperty("bytes").GetString()!);
        char[] bins = new char[ops.Length];
        var decoder = new HevcCabacDecoder();

        decoder.Start(bytes, 0, bytes.Length);
        for (int i = 0; i < ops.Length; i++)
        {
            int bin = ops[i] switch
            {
                9 => decoder.DecodeTerminate(),
                8 => decoder.DecodeBypass(),
                _ => decoder.DecodeBin(ref contexts[ops[i]]),
            };
            bins[i] = (char)('0' + bin);
        }
        decoder.Finish();

        Assert.Equal(output.GetProperty("bins").GetString(), new string(bins));
        Assert.Equal(Convert.FromHexString(output.GetProperty("states").GetString()!), contexts);
        Assert.Equal(bytes.Length, decoder.Position);
    }

    [Fact]
    public void Engine_vectors_cover_every_bin_kind_and_long_runs()
    {
        IReadOnlyList<JsonElement> cases = HevcVectors.Load("cabac");
        var ops = cases.SelectMany(v => Convert.FromHexString(v.GetProperty("in").GetProperty("ops").GetString()!)).ToHashSet();
        Assert.Equal(Enumerable.Range(0, 10).Select(i => (byte)i), ops.Order());
        Assert.Contains(cases, v => v.GetProperty("out").GetProperty("bins").GetString()!.Length >= 2000);
        // A terminating bin of 0 inside a run, as each CTU's end_of_slice_segment_flag is.
        Assert.Contains(
            cases,
            v =>
                Convert
                    .FromHexString(v.GetProperty("in").GetProperty("ops").GetString()!)
                    .Zip(v.GetProperty("out").GetProperty("bins").GetString()!)
                    .SkipLast(1)
                    .Any(p => p.First == 9 && p.Second == '0')
        );
    }

    public static TheoryData<int> BinarizationCases => HevcVectors.Indexes("binarization");

    [Theory]
    [MemberData(nameof(BinarizationCases))]
    public void Binarization_matches_HM(int index)
    {
        JsonElement vector = HevcVectors.Load("binarization")[index];
        JsonElement input = vector.GetProperty("in");
        string kind = input.GetProperty("kind").GetString()!;
        int qp = input.GetProperty("qp").GetInt32();
        byte[] bytes = Convert.FromHexString(input.GetProperty("bytes").GetString()!);
        int[] expected = [.. vector.GetProperty("out").GetProperty("values").EnumerateArray().Select(e => e.GetInt32())];
        var read = new List<int>();
        var decoder = new HevcCabacDecoder();
        decoder.Start(bytes, 0, bytes.Length);

        switch (kind)
        {
            case "unary-max":
                byte[] unary =
                [
                    .. input.GetProperty("initValues").EnumerateArray().Select(e => HevcContexts.InitialState(qp, e.GetInt32())),
                ];
                int maximum = input.GetProperty("maximum").GetInt32();
                for (int i = 0; i < expected.Length; i++)
                    read.Add(HevcBinarization.ReadUnaryMax(decoder, unary, 1, maximum));
                break;
            case "exp-golomb":
                int order = input.GetProperty("order").GetInt32();
                for (int i = 0; i < expected.Length; i++)
                    read.Add(HevcBinarization.ReadExpGolomb(decoder, order));
                break;
            case "coeff-remain":
                int rice = input.GetProperty("rice").GetInt32();
                for (int i = 0; i < expected.Length; i++)
                    read.Add(HevcBinarization.ReadCoeffAbsLevelRemaining(decoder, rice));
                break;
            case "last-position":
                byte[] contexts = new byte[HevcContexts.Count];
                HevcContexts.Initialize(contexts, qp);
                Span<byte> lastX = contexts.AsSpan(HevcContexts.LastX, 30);
                Span<byte> lastY = contexts.AsSpan(HevcContexts.LastY, 30);
                int log2Size = input.GetProperty("log2Size").GetInt32();
                bool chroma = input.GetProperty("chroma").GetInt32() == 1;
                int scan = input.GetProperty("scan").GetInt32();
                for (int i = 0; i < expected.Length / 2; i++)
                {
                    (int x, int y) = HevcBinarization.ReadLastSignificantPosition(decoder, lastX, lastY, log2Size, chroma, scan);
                    read.Add(x);
                    read.Add(y);
                }
                break;
            default:
                Assert.Fail($"Unknown binarization kind {kind}.");
                break;
        }

        Assert.Equal(expected, read);
        Assert.Equal(1, decoder.DecodeTerminate());
        decoder.Finish();
        Assert.Equal(bytes.Length, decoder.Position);
    }

    [Fact]
    public void Binarization_vectors_cover_every_parameter_and_the_escape_limit()
    {
        IReadOnlyList<JsonElement> cases = HevcVectors.Load("binarization");
        IEnumerable<JsonElement> Inputs(string kind) =>
            cases.Select(v => v.GetProperty("in")).Where(i => i.GetProperty("kind").GetString() == kind);

        Assert.Equal(
            Enumerable.Range(1, 8),
            Inputs("unary-max").Select(i => i.GetProperty("maximum").GetInt32()).Distinct().Order()
        );
        Assert.Equal(
            Enumerable.Range(0, 5),
            Inputs("exp-golomb").Select(i => i.GetProperty("order").GetInt32()).Distinct().Order()
        );
        Assert.Equal(
            Enumerable.Range(0, 5),
            Inputs("coeff-remain").Select(i => i.GetProperty("rice").GetInt32()).Distinct().Order()
        );
        var positions = Inputs("last-position")
            .Select(i =>
                (i.GetProperty("log2Size").GetInt32(), i.GetProperty("chroma").GetInt32(), i.GetProperty("scan").GetInt32())
            )
            .ToHashSet();
        foreach (int log2Size in (int[])[2, 3, 4, 5])
            Assert.Contains(positions, p => p.Item1 == log2Size && p.Item2 == 0);
        foreach (int log2Size in (int[])[2, 3, 4])
            Assert.Contains(positions, p => p.Item1 == log2Size && p.Item2 == 1);
        foreach (int scan in (int[])[0, 1, 2])
            Assert.Contains(positions, p => p.Item3 == scan);

        // Some coeff_abs_level_remaining uses the longest prefix the reader accepts, MaxEscapePrefix ones.
        Assert.Contains(
            cases.Where(v => v.GetProperty("in").GetProperty("kind").GetString() == "coeff-remain"),
            v =>
            {
                int rice = v.GetProperty("in").GetProperty("rice").GetInt32();
                int longest = ((1 << (HevcBinarization.MaxEscapePrefix - 3)) + 2) << rice;
                return v.GetProperty("out").GetProperty("values").EnumerateArray().Any(e => e.GetInt32() >= longest);
            }
        );
    }

    // 0xFEFF is the largest offset the engine can start with (510 << 7, less one); with every later bit 1 every
    // bypass bin decodes as 1, so a run of these bytes is an endless prefix of ones.
    private static HevcCabacDecoder Ones(int bytes)
    {
        byte[] data = new byte[bytes];
        data.AsSpan().Fill(0xFF);
        data[0] = 0xFE;
        var decoder = new HevcCabacDecoder();
        decoder.Start(data, 0, data.Length);
        return decoder;
    }

    [Fact]
    public void An_escape_prefix_past_its_limit_is_malformed()
    {
        HevcCabacDecoder decoder = Ones(16);
        var error = Assert.Throws<MalformedFileException>(() => HevcBinarization.ReadCoeffAbsLevelRemaining(decoder, 0));
        Assert.Contains("coeff_abs_level_remaining", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_exp_golomb_prefix_past_a_31_bit_value_is_malformed()
    {
        HevcCabacDecoder decoder = Ones(16);
        var error = Assert.Throws<MalformedFileException>(() => HevcBinarization.ReadExpGolomb(decoder, 0));
        Assert.Contains("Exp-Golomb", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_read_past_the_substream_is_malformed()
    {
        HevcCabacDecoder decoder = Ones(2);
        for (int i = 0; i < 7; i++)
            Assert.Equal(1, decoder.DecodeBypass());
        Assert.Throws<MalformedFileException>(() => decoder.DecodeBypass());
        Assert.Throws<MalformedFileException>(() => new HevcCabacDecoder().Start([0xFE, 0x80], 1, 2));
    }

    [Fact]
    public void A_substream_ends_at_its_stop_bit_and_alignment()
    {
        byte[] data = [0x00, 0xFE, 0x80, 0xFF];
        var decoder = new HevcCabacDecoder();
        decoder.Start(data, 1, 3);

        Assert.Equal(1, decoder.DecodeTerminate());
        decoder.Finish();
        Assert.Equal(3, decoder.Position);

        decoder.Start([0xFE, 0xFF], 0, 2);
        Assert.Equal(1, decoder.DecodeTerminate());
        Assert.Throws<MalformedFileException>(decoder.Finish);
    }
}
