// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/loop_filter.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;

namespace Darkraise.Imaging.Codecs.JpegXl.Frames;

// The loop filter bundle: Gaborish smoothing and the edge-preserving filter's iterations and parameters.
internal sealed record JxlLoopFilter(
    bool Gaborish,
    float[] GaborishWeights,
    int EpfIterations,
    float[] EpfSharpLut,
    float[] EpfChannelScale,
    float EpfPass1ZeroFlush,
    float EpfPass2ZeroFlush,
    float EpfQuantMul,
    float EpfPass0SigmaScale,
    float EpfPass2SigmaScale,
    float EpfBorderSadMul,
    float EpfSigmaForModular
)
{
    private const int EpfSharpEntries = 8;

    public static JxlLoopFilter Read(JxlFields fields, bool isModular)
    {
        if (fields.AllDefault())
        {
            fields = JxlFields.Defaults;
        }

        bool gaborish = fields.Bool(true);
        var custom = gaborish && fields.Bool(false) ? fields : JxlFields.Defaults;
        float[] weights = new float[6];
        for (int c = 0; c < 3; c++)
        {
            weights[2 * c] = custom.F16((float)(1.1 * 0.104699568f));
            weights[(2 * c) + 1] = custom.F16((float)(1.1 * 0.055680538f));
            if (Math.Abs(1.0f + ((weights[2 * c] + weights[(2 * c) + 1]) * 4)) < 1e-8)
            {
                throw new MalformedFileException("A JPEG XL frame's Gaborish weights make a near-zero kernel.");
            }
        }

        int iterations = (int)fields.Bits(2, 2);
        var epf = iterations > 0 ? fields : JxlFields.Defaults;
        var sharp = !isModular && epf.Bool(false) ? epf : JxlFields.Defaults;
        float[] sharpLut = new float[EpfSharpEntries];
        for (int i = 0; i < sharpLut.Length; i++)
        {
            sharpLut[i] = sharp.F16(i / (float)(EpfSharpEntries - 1));
        }

        var weight = epf.Bool(false) ? epf : JxlFields.Defaults;
        float[] channelScale = [weight.F16(40.0f), weight.F16(5.0f), weight.F16(3.5f)];
        float pass1ZeroFlush = weight.F16(0.45f);
        float pass2ZeroFlush = weight.F16(0.6f);
        var sigma = epf.Bool(false) ? epf : JxlFields.Defaults;
        float quantMul = (isModular ? JxlFields.Defaults : sigma).F16(0.46f);
        float pass0SigmaScale = sigma.F16(0.9f);
        float pass2SigmaScale = sigma.F16(6.5f);
        float borderSadMul = sigma.F16(0.6666666666666666f);
        float sigmaForModular = (isModular ? epf : JxlFields.Defaults).F16(1.0f);
        if (sigmaForModular < 1e-8)
        {
            throw new MalformedFileException("A JPEG XL frame's edge-preserving filter has too small a sigma.");
        }

        fields.SkipExtensions();
        return new JxlLoopFilter(
            gaborish,
            weights,
            iterations,
            sharpLut,
            channelScale,
            pass1ZeroFlush,
            pass2ZeroFlush,
            quantMul,
            pass0SigmaScale,
            pass2SigmaScale,
            borderSadMul,
            sigmaForModular
        );
    }
}
