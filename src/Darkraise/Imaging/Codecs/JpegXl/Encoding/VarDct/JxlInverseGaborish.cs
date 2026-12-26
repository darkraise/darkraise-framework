// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_gaborish.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// GaborishInverse, with the full weight libjxl's encoder gives each channel.
internal static class JxlInverseGaborish
{
    private static ReadOnlySpan<float> Weights =>
        [
            (float)-0.09495815671340026,
            (float)-0.041031725066768575,
            (float)0.013710004822696948,
            (float)0.006510206083837737,
            (float)-0.0014789063378272242,
        ];

    public static void Apply(JxlXybImage image, CancellationToken cancellationToken)
    {
        foreach (float[] plane in image.Planes)
        {
            JxlSymmetricFilter.Apply(plane, image.Stride, image.PaddedHeight, Weights, cancellationToken);
        }
    }
}
