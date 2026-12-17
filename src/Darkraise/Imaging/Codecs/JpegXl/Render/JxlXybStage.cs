// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/stage_xyb.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Color;

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// XYBStage: XYB samples to linear samples of the output encoding (dec_xyb-inl.h's XybToRgb), with the opsin parameters
// OutputEncodingInfo::SetFromMetadata and SetColorEncoding build (dec_xyb.cc) for an sRGB-primaries or gray output.
internal sealed class JxlXybStage
{
    // kSRGBLuminances.
    private static ReadOnlySpan<float> SrgbLuminances => [0.2126f, 0.7152f, 0.0722f];

    private readonly float[] _matrix;
    private readonly float[] _biases;
    private readonly float[] _biasesCbrt;

    public JxlXybStage(JxlCodecMetadata codec)
    {
        var transform = codec.Transform;
        _biases = [.. transform.OpsinBiases];
        _biasesCbrt = [.. _biases.Select(MathF.Cbrt)];
        float[] inverse = [.. transform.InverseMatrix];
        if (codec.Image.ColorEncoding.ColorSpace == JxlColorSpace.Gray)
        {
            ReadOnlySpan<float> l = SrgbLuminances;
            inverse = JxlMatrix.Mul3x3Matrix([l[0], l[1], l[2], l[0], l[1], l[2], l[0], l[1], l[2]], inverse);
        }

        // InitSIMDInverseMatrix.
        float scale = 255.0f / codec.Image.ToneMapping.IntensityTarget;
        _matrix = [.. inverse.Select(entry => entry * scale)];
    }

    // The three planes, X, Y and B, to linear R, G and B in place.
    public void Apply(float[][] planes, int count, CancellationToken cancellationToken)
    {
        float[] p0 = planes[0];
        float[] p1 = planes[1];
        float[] p2 = planes[2];
        float[] m = _matrix;
        for (int i = 0; i < count; i++)
        {
            if ((i & 0xFFFF) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            float x = p0[i];
            float y = p1[i];
            float b = p2[i];
            float gammaR = y + x - _biasesCbrt[0];
            float gammaG = y - x - _biasesCbrt[1];
            float gammaB = b - _biasesCbrt[2];
            float mixedR = MathF.FusedMultiplyAdd(gammaR * gammaR, gammaR, _biases[0]);
            float mixedG = MathF.FusedMultiplyAdd(gammaG * gammaG, gammaG, _biases[1]);
            float mixedB = MathF.FusedMultiplyAdd(gammaB * gammaB, gammaB, _biases[2]);
            float r = m[0] * mixedR;
            float g = m[3] * mixedR;
            float bl = m[6] * mixedR;
            r = MathF.FusedMultiplyAdd(m[1], mixedG, r);
            g = MathF.FusedMultiplyAdd(m[4], mixedG, g);
            bl = MathF.FusedMultiplyAdd(m[7], mixedG, bl);
            p0[i] = MathF.FusedMultiplyAdd(m[2], mixedB, r);
            p1[i] = MathF.FusedMultiplyAdd(m[5], mixedB, g);
            p2[i] = MathF.FusedMultiplyAdd(m[8], mixedB, bl);
        }
    }
}
