using System.Globalization;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Coefficients;
using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// quant.json: libaom's av1_quantize_fp_facade and av1_quantize_b_facade (highbd above 8 bits) over every size at
// qindex 0, 1, 60, 128 and 255 and depths 8, 10 and 12; optimize-b.json: av1_optimize_txb on seeded fp-quantised
// blocks with the coefficient costs libaom derives from the default CDFs. Both draw their residuals as fwd-txfm does.
public sealed class QuantizerTests
{
    public static TheoryData<int> QuantCases => Av1Vectors.Indexes("quant");

    public static TheoryData<int> TrellisCases => Av1Vectors.Indexes("optimize-b");

    [Theory]
    [MemberData(nameof(QuantCases))]
    public void Quantize_matches_libaom(int index)
    {
        JsonElement vector = Av1Vectors.Load("quant")[index];
        JsonElement input = vector.GetProperty("in");
        var size = (TxSize)input.GetProperty("size").GetInt32();
        var type = (TxType)input.GetProperty("type").GetInt32();
        int depth = input.GetProperty("depth").GetInt32();
        int[] coeffs = Coefficients(input, size, type, depth, input.GetProperty("wht").GetInt32() == 1);
        var qcoeffs = new int[coeffs.Length];
        var dqcoeffs = new int[coeffs.Length];
        QuantizerKind kind = input.GetProperty("kind").GetString() == "fp" ? QuantizerKind.Fp : QuantizerKind.B;

        int eob = Quantizer
            .For(input.GetProperty("qindex").GetInt32(), depth)
            .Quantize(coeffs, qcoeffs, dqcoeffs, size, type, kind);

        AssertCoefficients(vector.GetProperty("out"), eob, qcoeffs, dqcoeffs);
    }

    [Theory]
    [MemberData(nameof(TrellisCases))]
    public void Trellis_matches_libaom(int index)
    {
        JsonElement vector = Av1Vectors.Load("optimize-b")[index];
        JsonElement input = vector.GetProperty("in");
        var size = (TxSize)input.GetProperty("size").GetInt32();
        var type = (TxType)input.GetProperty("type").GetInt32();
        int depth = input.GetProperty("depth").GetInt32();
        int plane = input.GetProperty("plane").GetInt32();
        int sharpness = input.GetProperty("sharpness").GetInt32();
        int[] coeffs = Coefficients(input, size, type, depth, wht: false);
        var qcoeffs = new int[coeffs.Length];
        var dqcoeffs = new int[coeffs.Length];
        var quantizer = Quantizer.For(input.GetProperty("qindex").GetInt32(), depth);
        int eob = quantizer.Quantize(coeffs, qcoeffs, dqcoeffs, size, type, QuantizerKind.Fp);
        Assert.Equal(input.GetProperty("quant_eob").GetInt32(), eob);
        JsonElement costs = input.GetProperty("costs");
        var table = new TxbCosts(
            Ints(costs.GetProperty("txb_skip")),
            Ints(costs.GetProperty("base_eob")),
            Ints(costs.GetProperty("base")),
            Ints(costs.GetProperty("eob_extra")),
            Ints(costs.GetProperty("dc_sign")),
            Ints(costs.GetProperty("lps")),
            Ints(costs.GetProperty("eob"))
        );
        long rdmult = Trellis.RdMult(
            input.GetProperty("rdmult").GetInt32(),
            sharpness,
            plane,
            depth,
            input.GetProperty("chroma_rd_mult").GetInt32() == 1
        );

        int optimized = Trellis.Optimize(
            coeffs,
            qcoeffs,
            dqcoeffs,
            eob,
            size,
            type,
            quantizer,
            table,
            input.GetProperty("txb_skip_ctx").GetInt32(),
            input.GetProperty("dc_sign_ctx").GetInt32(),
            rdmult,
            sharpness,
            input.GetProperty("tx_type_cost").GetInt32(),
            out int rate
        );

        JsonElement output = vector.GetProperty("out");
        AssertCoefficients(output, optimized, qcoeffs, dqcoeffs);
        Assert.Equal(output.GetProperty("rate").GetInt32(), rate);
        Assert.Equal(
            output.GetProperty("entropy_ctx").GetInt32(),
            CoefficientWriter.EntropyContextByte(qcoeffs, TxSizes.Scan(size, type), optimized)
        );
    }

    [Fact]
    public void Lossless_round_trips()
    {
        using PixelBuffer rgb = PixelBuffer.Allocate(33, 17, PixelFormat.Rgb8);
        for (int y = 0; y < rgb.Height; y++)
        {
            Span<byte> row = rgb.GetRow(0, y);
            for (int i = 0; i < row.Length; i++)
                row[i] = (byte)((i * 37 + y * 101 + (i * y % 7) * 29) & 0xFF);
        }

        var options = new AvifEncoderOptions { Lossless = true };
        (Av1Picture expected, _, Av1EncodeSettings settings) = AvifColourInput.ToPicture(rgb, options);
        AvifEncodeResult result = AvifCodec.EncodeForTest([new EncodeFrame(rgb)], options, CancellationToken.None);

        Assert.Equal(0, settings.MatrixCoefficients);
        Av1Picture reconstruction = Assert.Single(result.Colour);
        Assert.Equal(Av1ChromaLayout.Y444, reconstruction.Layout);
        Assert.Equal(expected.Y.Samples, reconstruction.Y.Samples);
        Assert.Equal(expected.U!.Samples, reconstruction.U!.Samples);
        Assert.Equal(expected.V!.Samples, reconstruction.V!.Samples);
        Assert.Contains(expected.U.Samples, s => s != expected.U.Samples[0]);
    }

    // The forward transform of residual_block(pattern) after seed(seed), as the harness computes it.
    private static int[] Coefficients(JsonElement input, TxSize size, TxType type, int depth, bool wht)
    {
        int stride = input.GetProperty("stride").GetInt32();
        var random = new TransformTests.VectorRandom(input.GetProperty("seed").GetUInt64());
        short[] residual = TransformTests.Residual(
            random,
            TxSizes.Width(size),
            TxSizes.Height(size),
            stride,
            depth,
            input.GetProperty("pattern").GetInt32()
        );
        var coeffs = new int[TxSizes.CodedArea(size)];
        if (wht)
            ForwardTransform.Wht(residual, stride, coeffs);
        else
            ForwardTransform.Apply(residual, stride, coeffs, size, type, depth);
        return coeffs;
    }

    private static void AssertCoefficients(JsonElement output, int eob, int[] qcoeffs, int[] dqcoeffs)
    {
        Assert.Equal(output.GetProperty("eob").GetInt32(), eob);
        Assert.Equal(Ints(output.GetProperty("qhead")), qcoeffs[..8]);
        Assert.Equal(Ints(output.GetProperty("dqhead")), dqcoeffs[..8]);
        Assert.Equal(output.GetProperty("qfnv").GetString(), Hash(qcoeffs));
        Assert.Equal(output.GetProperty("dqfnv").GetString(), Hash(dqcoeffs));
    }

    private static string Hash(int[] values)
    {
        ulong hash = TransformTests.Fnv.Offset;
        foreach (int value in values)
            hash = TransformTests.Fnv.Add(hash, (uint)value, 4);
        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    private static int[] Ints(JsonElement array) => [.. array.EnumerateArray().Select(e => e.GetInt32())];
}
