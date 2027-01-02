// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/quantizer.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Simd;

namespace Darkraise.Imaging.Codecs.JpegXl.VarDct;

// Quantizer: the global scale and the DC quantiser (QuantizerParams), the DC steps they give with the dequantisation
// matrices' DC factors, and quantizer-inl.h's AdjustQuantBias.
internal sealed class JxlQuantizer
{
    public const int QuantMax = 256;
    private const int GlobalScaleDenom = 1 << 16;

    private int _globalScale;
    private int _quantDc;

    private JxlQuantizer(int globalScale, int quantDc, JxlQuantWeights matrices)
    {
        _globalScale = globalScale;
        _quantDc = quantDc;
        Recompute(matrices);
    }

    public float InvGlobalScale { get; private set; }

    public float GlobalScaleFloat { get; private set; }

    public float InvQuantDc { get; private set; }

    // mul_dc_: the step of each channel's quantised DC.
    public float[] MulDc { get; } = new float[3];

    // Quantizer::Decode, after DequantMatrices::DecodeDC.
    public static JxlQuantizer Read(JxlBitReader reader, JxlQuantWeights matrices)
    {
        var fields = JxlFields.Reading(reader);
        uint globalScale = fields.U32(
            JxlU32.BitsOffset(11, 1),
            JxlU32.BitsOffset(11, 2049),
            JxlU32.BitsOffset(12, 4097),
            JxlU32.BitsOffset(16, 8193),
            1
        );
        uint quantDc = fields.U32(JxlU32.Val(16), JxlU32.BitsOffset(5, 1), JxlU32.BitsOffset(8, 1), JxlU32.BitsOffset(16, 1), 1);
        return new JxlQuantizer((int)globalScale, (int)quantDc, matrices);
    }

    // AdjustQuantBias: a quantised value of magnitude below 1.125 becomes its channel's bias, negated for a negative value
    // (0 stays 0), any other one
    // q - bias[3] / q. libjxl's x86 build divides through an approximate reciprocal; the port divides exactly, as its
    // scalar target does.
    public static float AdjustQuantBias(int c, int quantized, ReadOnlySpan<float> biases)
    {
        float quant = quantized;
        float absQuant = MathF.Abs(quant);
        if (absQuant < 1.125f)
        {
            return absQuant > 0 ? (quant < 0 ? -biases[c] : biases[c]) : 0f;
        }

        return MathF.FusedMultiplyAdd(-biases[3], 1.0f / quant, quant);
    }

    // The same over lanes. A value of magnitude below 1.125 is 0, 1 or -1 there, so the product is the bias and its sign.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T AdjustQuantBias<T>(T quant, T bias, T reciprocalBias)
        where T : unmanaged, IJxlLane<T>
    {
        T zero = T.Splat(0);
        T absolute = T.Abs(quant);
        T small = T.IfLess(zero, absolute, quant * bias, zero);
        return T.IfLess(absolute, T.Splat(1.125f), small, T.MulAdd(reciprocalBias, T.Splat(1.0f) / quant, quant));
    }

    // ClearDCMul: a frame rebuilt as a JPEG keeps its DC quantised.
    public void ClearDcMul() => Array.Fill(MulDc, 1.0f);

    // RecomputeFromGlobalScale.
    private void Recompute(JxlQuantWeights matrices)
    {
        GlobalScaleFloat = (float)(_globalScale * (1.0 / GlobalScaleDenom));
        InvGlobalScale = (float)(1.0 * GlobalScaleDenom / _globalScale);
        InvQuantDc = InvGlobalScale / _quantDc;
        for (int c = 0; c < 3; c++)
        {
            MulDc[c] = InvQuantDc * matrices.DcQuant[c];
        }
    }
}
