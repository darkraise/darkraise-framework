// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_frame.cc, enc_cache.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// The stages after the tile searches, each filling a part of the state. They run in the order they are declared.
internal static class JxlFrameQuantizer
{
    // The quant matrix scales of the frame header, from the image before the inverse Gaborish.
    public static (int X, int B) ChooseMatrixScales(JxlXybImage image, JxlEncoderParameters parameters)
    {
        int x = 3;
        foreach (float limit in (ReadOnlySpan<float>)[2.5f, 5.5f, 9.5f])
        {
            x += parameters.Distance > limit ? 1 : 0;
        }

        if (parameters.Effort < 7)
        {
            return (x, 2);
        }

        float edgeX = LargestStep(image.Planes[0], image.Stride);
        int pixelatedX =
            edgeX >= 0.026 ? 3
            : edgeX >= 0.022 ? 2
            : edgeX >= 0.015 ? 1
            : 0;
        var (edgeB, exposed) = BlueEdges(image.Planes[1], image.Planes[2], image.Stride);
        int pixelatedB =
            edgeB > 0.38 ? 2
            : edgeB > 0.33 ? 1
            : 0;
        if (edgeB > 0.28 && exposed >= 0.13)
        {
            pixelatedB++;
        }

        return (Math.Max(x, 2 + pixelatedX), 2 + pixelatedB);
    }

    // The block context map; effort and picture size decide whether it is the default one.
    public static void ChooseBlockContexts(JxlVarDctState state, JxlEncoderParameters parameters) =>
        state.BlockContexts = JxlBlockContextSearch.Choose(state, parameters);

    // One group's coefficients, quantised into the state. May raise or lower the QuantField entry of a transform's first
    // block. dc receives the group's unquantised DC: three planes of XBlocks x YBlocks.
    public static void QuantizeGroup(
        JxlVarDctState state,
        JxlXybImage image,
        JxlQuantWeights weights,
        JxlForwardTransforms transforms,
        JxlEncoderParameters parameters,
        int group,
        float[][] dc,
        CancellationToken cancellationToken
    ) => new JxlAcQuantizer(state, image, weights, transforms, parameters).Quantize(group, dc, cancellationToken);

    // The DC of one DC group, quantised against its prediction with libjxl's fixed weighted predictor.
    public static void QuantizeDc(
        JxlVarDctState state,
        float[][] dc,
        JxlEncoderParameters parameters,
        int dcGroup,
        CancellationToken cancellationToken
    ) => JxlDcQuantizer.Quantize(state, dc, parameters, dcGroup, cancellationToken);

    // The edge-preserving filter's sharpness per block, by decoding the frame at two or three strengths and comparing; one
    // constant where the effort or distance does not search. A search writes the DC the decoder restores over dc.
    public static void ChooseSharpness(
        JxlVarDctState state,
        JxlXybImage original,
        JxlQuantWeights weights,
        JxlQuantAnalysis analysis,
        float[][] dc,
        JxlEncoderParameters parameters,
        CancellationToken cancellationToken
    ) => new JxlSharpnessSearch(state, original, weights, analysis, parameters).Choose(dc, cancellationToken);

    // CalcPlane: the largest difference of a sample to the one before it or above it. The first row and column are only
    // looked at from the next ones.
    private static float LargestStep(float[] plane, int stride)
    {
        float largest = 0;
        for (int row = stride; row < plane.Length; row += stride)
        {
            ReadOnlySpan<float> above = plane.AsSpan(row - stride, stride);
            ReadOnlySpan<float> current = plane.AsSpan(row, stride);
            for (int x = 1; x < current.Length; x++)
            {
                float across = MathF.Abs(current[x] - current[x - 1]);
                float down = MathF.Abs(current[x] - above[x]);
                largest = across > largest ? across : largest;
                largest = down > largest ? down : largest;
            }
        }

        return largest;
    }

    // CalcExposedBlue: the largest step of blue less luma, and the largest product of a sample's blue that luma does not
    // hide and its steps of blue.
    private static (float Largest, float Exposed) BlueEdges(float[] luma, float[] blue, int stride)
    {
        float largest = 0;
        float exposed = 0;
        for (int row = stride; row < blue.Length; row += stride)
        {
            for (int at = row + 1; at < row + stride; at++)
            {
                float difference = blue[at] - luma[at];
                float across = MathF.Abs(difference - (blue[at - 1] - luma[at - 1]));
                float down = MathF.Abs(difference - (blue[at - stride] - luma[at - stride]));
                largest = across > largest ? across : largest;
                largest = down > largest ? down : largest;
                float bare = (float)(blue[at] - (luma[at] * 1.2));
                if (bare >= 0)
                {
                    bare *= MathF.Abs(blue[at] - blue[at - 1]) + MathF.Abs(blue[at] - blue[at - stride]);
                    exposed = bare > exposed ? bare : exposed;
                }
            }
        }

        return (largest, exposed);
    }
}
