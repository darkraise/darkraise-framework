using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Darkraise.Imaging.Codecs.JpegXl.Encoding;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl.Encoding;

public sealed class JxlTileSearchTests
{
    public static TheoryData<string> Cases => [.. LossyCases()];

    public static TheoryData<int> Strategies => [.. Enumerable.Range(0, (int)JxlAcStrategyType.Dct32X64 + 1)];

    // Each tile's X and B factors before its strategies are chosen; at efforts 3 to 6 that pass does not run.
    [Theory]
    [MemberData(nameof(Cases))]
    public void The_first_correlation_is_the_reference_one(string id)
    {
        JxlEncodeTrace trace = JxlEncodeCorpus.Trace(id);
        JxlVarDctState state = State(trace);
        JxlTileSearch search = Search(id, trace, state);

        ForEachTile(state, (x, y) => search.ChooseCorrelation(x, y, final: false));

        Assert.Equal(trace.Values<sbyte>("cfl_first"), Interleaved(state));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_strategies_are_the_reference_ones(string id)
    {
        JxlEncodeTrace trace = JxlEncodeCorpus.Trace(id);
        JxlVarDctState state = State(trace);
        SetFirstCorrelation(trace, state);
        JxlTileSearch search = Search(id, trace, state);

        ForEachTile(state, search.ChooseStrategies);

        AssertStrategies(trace.Values<byte>("ac_strategy"), state);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_final_correlation_is_the_reference_one(string id)
    {
        JxlEncodeTrace trace = JxlEncodeCorpus.Trace(id);
        JxlVarDctState state = State(trace);
        trace.Values<byte>("ac_strategy").CopyTo(state.Strategy, 0);
        trace.Values<int>("raw_quant_field").CopyTo(state.QuantField, 0);
        JxlTileSearch search = Search(id, trace, state);

        ForEachTile(state, (x, y) => search.ChooseCorrelation(x, y, final: true));

        Assert.Equal(trace.Values<sbyte>("ytox"), state.YToX);
        Assert.Equal(trace.Values<sbyte>("ytob"), state.YToB);
    }

    // The searches of a tile one after another, as the encoder runs them, the last tile first: no tile reads what another
    // left in the scratch.
    [Theory]
    [InlineData("lossy-photo-d1-e5")]
    [InlineData("lossy-photo-d1-e7")]
    [InlineData("lossy-wide-d1-e7")]
    public void Tiles_searched_in_reverse_give_the_reference_values(string id)
    {
        JxlEncodeTrace trace = JxlEncodeCorpus.Trace(id);
        JxlVarDctState state = State(trace);
        JxlTileSearch search = Search(id, trace, state);

        for (int y = state.TilesY - 1; y >= 0; y--)
        {
            for (int x = state.TilesX - 1; x >= 0; x--)
            {
                search.ChooseCorrelation(x, y, final: false);
                search.ChooseStrategies(x, y);
                JxlAdaptiveQuantization.FinishTile(state, search.Analysis, search.Parameters, x, y);
                search.ChooseCorrelation(x, y, final: true);
            }
        }

        AssertStrategies(trace.Values<byte>("ac_strategy"), state);
        Assert.Equal(trace.Values<int>("raw_quant_field"), state.QuantField);
        Assert.Equal(trace.Values<sbyte>("ytox"), state.YToX);
        Assert.Equal(trace.Values<sbyte>("ytob"), state.YToB);
    }

    [Fact]
    public void A_searched_tile_allocates_nothing()
    {
        Assert.SkipWhen(
            typeof(JxlTileSearch).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The bound holds for a Release build; unoptimised code allocates each time it reads a constant span."
        );
        JxlEncodeTrace trace = JxlEncodeCorpus.Trace("lossy-photo-d1-e7");
        JxlVarDctState state = State(trace);
        JxlTileSearch search = Search("lossy-photo-d1-e7", trace, state);
        SearchTile();

        long before = GC.GetAllocatedBytesForCurrentThread();
        SearchTile();

        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());

        void SearchTile()
        {
            search.ChooseCorrelation(0, 0, final: false);
            search.ChooseStrategies(0, 0);
            search.ChooseCorrelation(0, 0, final: true);
        }
    }

    [Theory]
    [MemberData(nameof(Strategies))]
    public void Every_transform_up_to_64x64_gives_its_samples_back(int strategy)
    {
        var type = (JxlAcStrategyType)strategy;
        int columns = JxlAcStrategy.CoveredBlocksX(type) * 8;
        int rows = JxlAcStrategy.CoveredBlocksY(type) * 8;
        const int stride = 70;
        var random = new Random(strategy);
        float[] samples = new float[stride * rows];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = (2 * random.NextSingle()) - 1;
        }

        float[] coefficients = new float[columns * rows];
        float[] back = new float[stride * rows];
        new JxlForwardTransforms().FromPixels(type, samples, 0, stride, coefficients);
        new JxlInverseTransforms().ToPixels(type, coefficients, back, stride);

        for (int i = 0; i < back.Length; i++)
        {
            Assert.Equal(i % stride < columns ? samples[i] : 0, back[i], 1e-5f);
        }
    }

    private static IEnumerable<string> LossyCases()
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(JxlEncodeCorpus.Root, "encode.json")));
        return
        [
            .. document
                .RootElement.GetProperty("cases")
                .EnumerateArray()
                .Where(entry => entry.GetProperty("kind").GetString() == "lossy")
                .Select(entry => entry.GetProperty("id").GetString()!),
        ];
    }

    private static JxlEncoderParameters Parameters(string id)
    {
        JsonElement entry = JxlEncodeCorpus.Case(id);
        return new(JxlFrameKind.Lossy, entry.GetProperty("distance").GetSingle(), entry.GetProperty("effort").GetInt32());
    }

    // The searches read the frame's size, never its header.
    private static JxlVarDctState State(JxlEncodeTrace trace)
    {
        int[] dims = trace.Dims("xyb/1");
        int[] quantizer = trace.Values<int>("quantizer");
        return new JxlVarDctState(
            null!,
            JxlFrameDimensions.Create(dims[1], dims[0], 1, maxHShift: 0, maxVShift: 0, modular: false, upsampling: 1)
        )
        {
            GlobalScale = quantizer[0],
            QuantDc = quantizer[1],
        };
    }

    private static JxlTileSearch Search(string id, JxlEncodeTrace trace, JxlVarDctState state)
    {
        int[] dims = trace.Dims("xyb/1");
        var image = new JxlXybImage(dims[1], dims[0]);
        for (int c = 0; c < 3; c++)
        {
            string plane = trace.Has($"xyb_sharpened/{c}") ? $"xyb_sharpened/{c}" : $"xyb/{c}";
            trace.Values<float>(plane).CopyTo(image.Planes[c], 0);
        }

        JxlQuantAnalysis analysis = trace.Has("quant_field_initial")
            ? new(trace.Values<float>("quant_field_initial"), trace.Values<float>("masking"), trace.Values<float>("masking1x1"))
            : new([], [], []);
        return new JxlTileSearch(state, image, analysis, new JxlQuantWeights(encoder: true), Parameters(id));
    }

    private static void SetFirstCorrelation(JxlEncodeTrace trace, JxlVarDctState state)
    {
        sbyte[] factors = trace.Values<sbyte>("cfl_first");
        for (int i = 0; i < state.YToX.Length; i++)
        {
            state.YToX[i] = factors[2 * i];
            state.YToB[i] = factors[(2 * i) + 1];
        }
    }

    private static sbyte[] Interleaved(JxlVarDctState state) =>
        [.. state.YToX.Zip(state.YToB).SelectMany(pair => new[] { pair.First, pair.Second })];

    private static void ForEachTile(JxlVarDctState state, Action<int, int> action)
    {
        for (int y = 0; y < state.TilesY; y++)
        {
            for (int x = 0; x < state.TilesX; x++)
            {
                action(x, y);
            }
        }
    }

    private static void AssertStrategies(byte[] expected, JxlVarDctState state)
    {
        Assert.Equal(expected.Length, state.Strategy.Length);
        Assert.Empty(
            Enumerable
                .Range(0, expected.Length)
                .Where(i => expected[i] != state.Strategy[i])
                .Select(i =>
                    $"block ({i % state.XBlocks}, {i / state.XBlocks}): {Name(expected[i])}, ours {Name(state.Strategy[i])}"
                )
        );

        static string Name(byte strategy) => (JxlAcStrategyType)(strategy >> 1) + ((strategy & 1) != 0 ? "*" : "");
    }
}
