using System.Text.Json;
using Darkraise.Imaging.Codecs.JpegXl.Encoding;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl.Encoding;

public sealed class JxlQuantAnalysisTests
{
    // libjxl analyses tiles of 8x8 blocks and adds the four neighbours of a sample in another order at a tile's border
    // than inside it; the field and the block mask therefore differ from its values in the last bits of some blocks.
    private const double Tolerance = 1.0 / (1 << 18);

    public static TheoryData<string> Cases => [.. LossyCases().Select(entry => entry.Id)];

    public static TheoryData<string> AnalysedCases =>
        [.. LossyCases().Where(entry => entry.Parameters.Effort >= 5).Select(entry => entry.Id)];

    public static TheoryData<string> SharpenedCases =>
        [.. LossyCases().Where(entry => entry.Parameters.Gaborish).Select(entry => entry.Id)];

    [Theory]
    [MemberData(nameof(AnalysedCases))]
    public void The_field_and_the_masks_are_the_reference_ones(string id)
    {
        JxlEncodeTrace trace = JxlEncodeCorpus.Trace(id);

        JxlQuantAnalysis analysis = Analyse(id, trace);

        AssertClose(trace.Values<float>("quant_field_initial"), analysis.Field);
        AssertClose(trace.Values<float>("masking"), analysis.Mask);
        Assert.Equal(trace.Values<float>("masking1x1"), analysis.Mask1X1);
    }

    // 1 / (0.79 + 0.001) and 1 / (0.395 + 0.001).
    [Theory]
    [InlineData(4, 1f, 0.79f, 1.2642225f)]
    [InlineData(3, 2f, 0.395f, 2.5252525f)]
    public void Below_effort_five_the_field_is_one_constant(int effort, float distance, float quant, float mask)
    {
        var parameters = new JxlEncoderParameters(JxlFrameKind.Lossy, distance, effort);

        JxlQuantAnalysis analysis = JxlAdaptiveQuantization.Analyse(
            new JxlXybImage(17, 9),
            parameters,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(Enumerable.Repeat(quant, 6), analysis.Field);
        Assert.Equal(6, analysis.Mask.Length);
        Assert.All(analysis.Mask, value => Assert.Equal(mask, value, 1e-6f));
        Assert.Empty(analysis.Mask1X1);
    }

    [Theory]
    [MemberData(nameof(SharpenedCases))]
    public void The_sharpened_planes_are_the_reference_ones(string id)
    {
        JxlEncodeTrace trace = JxlEncodeCorpus.Trace(id);
        JxlXybImage image = Image(trace);

        JxlAdaptiveQuantization.InverseGaborish(image, TestContext.Current.CancellationToken);

        for (int c = 0; c < 3; c++)
        {
            Assert.Equal(trace.Values<float>($"xyb_sharpened/{c}"), image.Planes[c]);
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_global_scale_is_the_reference_one(string id)
    {
        JxlEncodeTrace trace = JxlEncodeCorpus.Trace(id);
        JxlVarDctState state = State(trace);

        JxlAdaptiveQuantization.SetGlobalScale(state, Parameters(id));

        Assert.Equal<int[]>(trace.Values<int>("quantizer"), [state.GlobalScale, state.QuantDc]);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_transform_gets_the_reference_value(string id)
    {
        JxlEncodeTrace trace = JxlEncodeCorpus.Trace(id);
        JxlEncoderParameters parameters = Parameters(id);
        JxlVarDctState state = State(trace);
        float[] field = trace.Has("quant_field_initial")
            ? trace.Values<float>("quant_field_initial")
            : [.. Enumerable.Repeat(0.79f / parameters.Distance, state.QuantField.Length)];
        (state.GlobalScale, state.QuantDc) = (trace.Values<int>("quantizer")[0], trace.Values<int>("quantizer")[1]);

        Finish(state, new JxlQuantAnalysis(field, [], []), parameters);

        Assert.Equal(trace.Values<float>("quant_field_adjusted"), field);
        Assert.Equal(trace.Values<int>("raw_quant_field"), state.QuantField);
    }

    // The whole part from the image: the last bits the analysis differs in move no integer.
    [Theory]
    [MemberData(nameof(Cases))]
    public void The_raw_field_of_our_own_analysis_is_the_reference_one(string id)
    {
        JxlEncodeTrace trace = JxlEncodeCorpus.Trace(id);
        JxlEncoderParameters parameters = Parameters(id);
        JxlVarDctState state = State(trace);
        JxlQuantAnalysis analysis = Analyse(id, trace);
        JxlAdaptiveQuantization.SetGlobalScale(state, parameters);

        Finish(state, analysis, parameters);

        int[] raw = trace.Values<int>("raw_quant_field");
        float[] adjusted = trace.Values<float>("quant_field_adjusted");
        Assert.Empty(
            Enumerable
                .Range(0, raw.Length)
                .Where(i => raw[i] != state.QuantField[i])
                .Select(i => $"block {i}: {raw[i]} from {adjusted[i]:R}, ours {state.QuantField[i]} from {analysis.Field[i]:R}")
        );
    }

    [Fact]
    public void A_cancelled_token_stops_the_analysis_and_the_filter()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var image = new JxlXybImage(8, 8);
        var parameters = new JxlEncoderParameters(JxlFrameKind.Lossy, 1, 7);

        Assert.Throws<OperationCanceledException>(() => JxlAdaptiveQuantization.Analyse(image, parameters, source.Token));
        Assert.Throws<OperationCanceledException>(() => JxlAdaptiveQuantization.InverseGaborish(image, source.Token));
    }

    private static IEnumerable<(string Id, JxlEncoderParameters Parameters)> LossyCases()
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(JxlEncodeCorpus.Root, "encode.json")));
        return
        [
            .. document
                .RootElement.GetProperty("cases")
                .EnumerateArray()
                .Where(entry => entry.GetProperty("kind").GetString() == "lossy")
                .Select(entry => (entry.GetProperty("id").GetString()!, Parameters(entry))),
        ];
    }

    private static JxlEncoderParameters Parameters(string id) => Parameters(JxlEncodeCorpus.Case(id));

    private static JxlEncoderParameters Parameters(JsonElement entry) =>
        new(JxlFrameKind.Lossy, entry.GetProperty("distance").GetSingle(), entry.GetProperty("effort").GetInt32());

    private static JxlXybImage Image(JxlEncodeTrace trace)
    {
        int[] dims = trace.Dims("xyb/1");
        var image = new JxlXybImage(dims[1], dims[0]);
        for (int c = 0; c < 3; c++)
        {
            trace.Values<float>($"xyb/{c}").CopyTo(image.Planes[c], 0);
        }

        return image;
    }

    private static JxlQuantAnalysis Analyse(string id, JxlEncodeTrace trace) =>
        JxlAdaptiveQuantization.Analyse(Image(trace), Parameters(id), TestContext.Current.CancellationToken);

    // The analysis reads the frame's size and strategies, never its header.
    private static JxlVarDctState State(JxlEncodeTrace trace)
    {
        int[] dims = trace.Dims("xyb/1");
        var state = new JxlVarDctState(
            null!,
            JxlFrameDimensions.Create(dims[1], dims[0], 1, maxHShift: 0, maxVShift: 0, modular: false, upsampling: 1)
        );
        trace.Values<byte>("ac_strategy").CopyTo(state.Strategy, 0);
        return state;
    }

    private static void Finish(JxlVarDctState state, JxlQuantAnalysis analysis, JxlEncoderParameters parameters)
    {
        for (int y = 0; y < state.TilesY; y++)
        {
            for (int x = 0; x < state.TilesX; x++)
            {
                JxlAdaptiveQuantization.FinishTile(state, analysis, parameters, x, y);
            }
        }
    }

    private static void AssertClose(float[] expected, float[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        Assert.Empty(
            Enumerable
                .Range(0, expected.Length)
                .Where(i => !(Math.Abs((double)expected[i] - actual[i]) <= Tolerance * Math.Abs(expected[i])))
                .Select(i => $"{i}: {expected[i]:R}, ours {actual[i]:R}")
        );
    }
}
