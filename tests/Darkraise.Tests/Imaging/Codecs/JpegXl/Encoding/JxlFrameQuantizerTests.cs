using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Codecs.JpegXl.Encoding;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl.Encoding;

public sealed class JxlFrameQuantizerTests
{
    private const string Photo = "lossy-photo-d1-e7";

    public static TheoryData<string> Cases =>
        [.. JxlTraceState.Ids().Where(id => JxlEncodeCorpus.Case(id).GetProperty("kind").GetString() == "lossy")];

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_matrix_scales_are_the_reference_ones(string id)
    {
        var (reference, trace, _) = JxlTraceState.Load(id);

        var (x, b) = JxlFrameQuantizer.ChooseMatrixScales(Image(reference, trace, "xyb"), Parameters(id));

        Assert.Equal<int[]>(trace.Values<int>("qm_scale"), [x, b]);
    }

    // One step between two columns: 0.015, 0.022 and 0.026 of X, 0.33 and 0.38 of blue less luma. Blue over 1.2 times the
    // luma beside it, times its step, counts one more from 0.13 on when the step is over 0.28.
    [Theory]
    [InlineData(0.014f, 0f, 0f, 3, 2)]
    [InlineData(0.021f, 0f, 0f, 3, 2)]
    [InlineData(0.023f, 0f, 0f, 4, 2)]
    [InlineData(-0.027f, 0f, 0f, 5, 2)]
    [InlineData(0f, 0f, 0.27f, 3, 2)]
    [InlineData(0f, 0f, 0.35f, 3, 3)]
    [InlineData(0f, 0f, 0.37f, 3, 4)]
    [InlineData(0f, 0f, 0.39f, 3, 5)]
    [InlineData(0f, 0.35f, 0f, 3, 3)]
    [InlineData(0f, 0.39f, 0f, 3, 4)]
    public void An_edge_of_colour_raises_the_matrix_scales(float edgeX, float edgeY, float edgeB, int x, int b)
    {
        var image = new JxlXybImage(16, 8);
        foreach (var (plane, edge) in image.Planes.Zip([edgeX, edgeY, edgeB]))
        {
            for (int i = 0; i < plane.Length; i++)
            {
                plane[i] = i % 16 < 8 ? 0 : edge;
            }
        }

        Assert.Equal((x, b), JxlFrameQuantizer.ChooseMatrixScales(image, new JxlEncoderParameters(JxlFrameKind.Lossy, 1, 7)));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_block_contexts_are_the_reference_ones(string id)
    {
        var (reference, trace, _) = JxlTraceState.Load(id);
        JxlVarDctState state = Searched(reference, trace);

        JxlFrameQuantizer.ChooseBlockContexts(state, Parameters(id));

        JxlBlockContexts expected = reference.BlockContexts;
        Assert.Equal(expected.Count, state.BlockContexts.Count);
        Assert.Equal(expected.DcThresholds, state.BlockContexts.DcThresholds);
        Assert.Equal(expected.QuantFieldThresholds, state.BlockContexts.QuantFieldThresholds);
        foreach (int quant in (int[])[1, .. expected.QuantFieldThresholds.Select(threshold => (int)threshold + 1)])
        {
            for (int entry = 0; entry < 3 * JxlCoeffOrder.NumOrders; entry++)
            {
                var (c, order) = (entry / JxlCoeffOrder.NumOrders, entry % JxlCoeffOrder.NumOrders);
                Assert.Equal(expected.Context(0, quant, order, c), state.BlockContexts.Context(0, quant, order, c));
            }
        }
    }

    // Last group first: no group may depend on another. The quant field may change at a transform's first block; the
    // others keep the value of the record before the quantisation.
    [Theory]
    [MemberData(nameof(Cases))]
    public void The_coefficients_the_quant_field_and_the_dc_are_the_reference_ones(string id)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var (reference, trace, _) = JxlTraceState.Load(id);
        JxlEncoderParameters parameters = Parameters(id);
        JxlVarDctState state = Searched(reference, trace);
        JxlXybImage image = Image(reference, trace, "xyb_sharpened");
        float[][] dc = Planes(state);
        var weights = new JxlQuantWeights(encoder: true);

        for (int group = state.Coefficients.Length - 1; group >= 0; group--)
        {
            JxlFrameQuantizer.QuantizeGroup(state, image, weights, new JxlForwardTransforms(), parameters, group, dc, token);
        }

        for (int group = (int)state.Dimensions.NumDcGroups - 1; group >= 0; group--)
        {
            JxlFrameQuantizer.QuantizeDc(state, dc, parameters, group, token);
        }

        Assert.Equal(reference.QuantField, state.QuantField);
        Assert.Equal(reference.Dc, state.Dc);
        Assert.Equal(reference.Coefficients, state.Coefficients);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_sharpness_is_the_reference_one(string id)
    {
        var (reference, trace, _) = JxlTraceState.Load(id);
        byte[] expected = [.. reference.EpfSharpness];
        Array.Clear(reference.EpfSharpness);

        ChooseSharpness(reference, trace, Parameters(id), TestContext.Current.CancellationToken);

        Assert.Equal(expected, reference.EpfSharpness);
    }

    // The decoder's transforms make a block whose every coefficient is 0.45 of a step. The quant value of 100 rises by one
    // where an 8x8 DCT holds little, and by two where a larger one loses much.
    [Theory]
    [InlineData(nameof(JxlAcStrategyType.Dct), 101)]
    [InlineData(nameof(JxlAcStrategyType.Identity), 100)]
    [InlineData(nameof(JxlAcStrategyType.Dct2X2), 100)]
    [InlineData(nameof(JxlAcStrategyType.Dct4X4), 100)]
    [InlineData(nameof(JxlAcStrategyType.Dct16X16), 102)]
    [InlineData(nameof(JxlAcStrategyType.Dct32X32), 102)]
    [InlineData(nameof(JxlAcStrategyType.Dct16X8), 102)]
    [InlineData(nameof(JxlAcStrategyType.Dct8X16), 102)]
    [InlineData(nameof(JxlAcStrategyType.Dct32X8), 102)]
    [InlineData(nameof(JxlAcStrategyType.Dct8X32), 102)]
    [InlineData(nameof(JxlAcStrategyType.Dct32X16), 102)]
    [InlineData(nameof(JxlAcStrategyType.Dct16X32), 102)]
    [InlineData(nameof(JxlAcStrategyType.Dct4X8), 100)]
    [InlineData(nameof(JxlAcStrategyType.Dct8X4), 100)]
    [InlineData(nameof(JxlAcStrategyType.Afv0), 100)]
    [InlineData(nameof(JxlAcStrategyType.Afv1), 100)]
    [InlineData(nameof(JxlAcStrategyType.Afv2), 100)]
    [InlineData(nameof(JxlAcStrategyType.Afv3), 100)]
    [InlineData(nameof(JxlAcStrategyType.Dct64X64), 102)]
    [InlineData(nameof(JxlAcStrategyType.Dct64X32), 102)]
    [InlineData(nameof(JxlAcStrategyType.Dct32X64), 102)]
    public void A_block_under_the_threshold_keeps_only_its_dc(string name, int quant)
    {
        var strategy = Enum.Parse<JxlAcStrategyType>(name);
        JxlVarDctState state = Single(strategy);
        var weights = new JxlQuantWeights(encoder: true);
        weights.EnsureComputed(1u << (int)strategy);
        var decoder = new JxlTransforms();
        var image = new JxlXybImage(64, 64);
        float[][] expected = Planes(state);
        int size = 64 << JxlAcStrategy.Log2CoveredBlocks(strategy);
        float[] block = new float[size];
        for (int c = 0; c < 3; c++)
        {
            // The header's matrix scale of X, 3, makes its steps 1.25 times finer.
            float part = c == 0 ? 0.45f / 1.25f : 0.45f;
            var (table, offset) = weights.Matrix(strategy, c);
            for (int k = 0; k < size; k++)
            {
                block[k] = (k * 7 % 5 < 2 ? part : -part) * table[offset + k];
            }

            for (int i = 0; i < expected[c].Length; i++)
            {
                bool inside = i % 8 < JxlAcStrategy.CoveredBlocksX(strategy) && i / 8 < JxlAcStrategy.CoveredBlocksY(strategy);
                expected[c][i] = inside ? 0.25f + (0.1f * c) + (0.001f * i) : 0;
            }

            decoder.LowestFrequenciesFromDc(strategy, expected[c], 0, 8, block, 0);
            decoder.ToPixels(strategy, block, 0, image.Planes[c], 0, image.Stride);
        }

        float[][] dc = Planes(state);
        JxlFrameQuantizer.QuantizeGroup(
            state,
            image,
            weights,
            new JxlForwardTransforms(),
            new JxlEncoderParameters(JxlFrameKind.Lossy, 1, 7),
            0,
            dc,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(quant, state.QuantField[0]);
        Assert.All(state.Coefficients[0], channel => Assert.DoesNotContain(channel, level => level != 0));
        Assert.All(
            expected.SelectMany(plane => plane).Zip(dc.SelectMany(plane => plane)),
            v => Assert.Equal(v.First, v.Second, 1e-5f)
        );
    }

    [Fact]
    public void A_quant_value_is_not_raised_past_the_largest_a_file_can_state()
    {
        const int Coefficient = (9 * 16) + 9;
        JxlVarDctState state = Single(JxlAcStrategyType.Dct16X16);
        Array.Fill(state.QuantField, 256);
        var weights = new JxlQuantWeights(encoder: true);
        weights.EnsureComputed(1u << (int)JxlAcStrategyType.Dct16X16);
        var (table, offset) = weights.Matrix(JxlAcStrategyType.Dct16X16, 1);
        float[] block = new float[256];
        block[Coefficient] = 0.55f * 65536 / (656 * 256) * table[offset + Coefficient];
        var image = new JxlXybImage(64, 64);
        new JxlTransforms().ToPixels(JxlAcStrategyType.Dct16X16, block, 0, image.Planes[1], 0, image.Stride);

        JxlFrameQuantizer.QuantizeGroup(
            state,
            image,
            weights,
            new JxlForwardTransforms(),
            new JxlEncoderParameters(JxlFrameKind.Lossy, 1, 7),
            0,
            Planes(state),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(256, state.QuantField[0]);
        Assert.Equal(1, state.Coefficients[0][1][Coefficient]);
    }

    [Fact]
    public void A_cancelled_token_stops_every_stage()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var (reference, trace, _) = JxlTraceState.Load(Photo);
        JxlEncoderParameters parameters = Parameters(Photo);
        JxlVarDctState state = Searched(reference, trace);
        JxlXybImage image = Image(state, trace, "xyb_sharpened");

        Assert.Throws<OperationCanceledException>(() =>
            JxlFrameQuantizer.QuantizeGroup(
                state,
                image,
                new JxlQuantWeights(encoder: true),
                new JxlForwardTransforms(),
                parameters,
                0,
                Planes(state),
                source.Token
            )
        );
        Assert.Throws<OperationCanceledException>(() =>
            JxlFrameQuantizer.QuantizeDc(state, Planes(state), parameters, 0, source.Token)
        );
        Assert.Throws<OperationCanceledException>(() => ChooseSharpness(reference, trace, parameters, source.Token));
    }

    [Theory]
    [InlineData(nameof(JxlCheckpoint.Gaborish))]
    [InlineData(nameof(JxlCheckpoint.Epf))]
    public void A_cancelled_token_stops_a_filter_at_its_next_row(string site)
    {
        using var source = new CancellationTokenSource();
        var (reference, trace, _) = JxlTraceState.Load(Photo);
        var after = new List<(JxlCheckpoint, long)>();
        JxlCheckpoints.Hook = (checkpoint, row) =>
        {
            if (source.IsCancellationRequested)
            {
                after.Add((checkpoint, row));
            }

            if (checkpoint.ToString() == site && row == 5)
            {
                source.Cancel();
            }
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() => ChooseSharpness(reference, trace, Parameters(Photo), source.Token));
        }
        finally
        {
            JxlCheckpoints.Hook = null;
        }

        Assert.True(source.IsCancellationRequested);
        Assert.Empty(after);
    }

    private static JxlEncoderParameters Parameters(string id) =>
        new(
            JxlFrameKind.Lossy,
            JxlEncodeCorpus.Case(id).GetProperty("distance").GetSingle(),
            JxlEncodeCorpus.Case(id).GetProperty("effort").GetInt32()
        );

    // The records are as wide and high as the blocks, the picture is not.
    private static JxlXybImage Image(JxlVarDctState state, JxlEncodeTrace trace, string record)
    {
        var image = new JxlXybImage((int)state.Dimensions.XSize, (int)state.Dimensions.YSize);
        for (int c = 0; c < 3; c++)
        {
            trace.Values<float>($"{record}/{c}").CopyTo(image.Planes[c], 0);
        }

        return image;
    }

    private static float[][] Planes(JxlVarDctState state) =>
        [.. Enumerable.Range(0, 3).Select(_ => new float[state.XBlocks * state.YBlocks])];

    // The state as the tile searches leave it.
    private static JxlVarDctState Searched(JxlVarDctState reference, JxlEncodeTrace trace)
    {
        var state = new JxlVarDctState(reference.Header, reference.Dimensions)
        {
            GlobalScale = reference.GlobalScale,
            QuantDc = reference.QuantDc,
        };
        reference.Strategy.CopyTo(state.Strategy, 0);
        reference.YToX.CopyTo(state.YToX, 0);
        reference.YToB.CopyTo(state.YToB, 0);
        trace.Values<int>("raw_quant_field").CopyTo(state.QuantField, 0);
        return state;
    }

    // A frame of 64x64 with one transform at its first block. The quant value of 100 makes a step 1.00098 of the table's.
    private static JxlVarDctState Single(JxlAcStrategyType strategy)
    {
        var state = new JxlVarDctState(
            JxlTraceState.Load(Photo).State.Header,
            JxlFrameDimensions.Create(64, 64, 1, maxHShift: 0, maxVShift: 0, modular: false, upsampling: 1)
        )
        {
            GlobalScale = 656,
            QuantDc = 16,
        };
        Array.Clear(state.Strategy);
        state.Strategy[0] = (byte)(((int)strategy << 1) | 1);
        Array.Fill(state.QuantField, 100);
        return state;
    }

    private static void ChooseSharpness(
        JxlVarDctState state,
        JxlEncodeTrace trace,
        JxlEncoderParameters parameters,
        CancellationToken cancellationToken
    )
    {
        var weights = new JxlQuantWeights(encoder: true);
        for (int strategy = 0; strategy <= (int)JxlAcStrategyType.Dct32X64; strategy++)
        {
            weights.EnsureComputed(1u << strategy);
        }

        float[] mask = trace.Has("masking1x1") ? trace.Values<float>("masking1x1") : [];
        JxlFrameQuantizer.ChooseSharpness(
            state,
            Image(state, trace, "xyb"),
            weights,
            new JxlQuantAnalysis([], [], mask),
            Planes(state),
            parameters,
            cancellationToken
        );
    }
}
