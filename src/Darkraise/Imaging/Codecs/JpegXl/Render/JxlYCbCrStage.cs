// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/stage_ycbcr.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// kYCbCrStage: full-range BT.601 as JFIF defines it (Clause 7), from the planes Cb, Y and Cr to R, G and B in place, Y
// offset by 128/255.
internal static class JxlYCbCrStage
{
    private const float C128 = 128.0f / 255;
    private const float CrCr = 1.402f;
    private const float CgCb = -0.114f * 1.772f / 0.587f;
    private const float CgCr = -0.299f * 1.402f / 0.587f;
    private const float CbCb = 1.772f;

    public static void Apply(float[][] planes, int count, CancellationToken cancellationToken)
    {
        float[] p0 = planes[0];
        float[] p1 = planes[1];
        float[] p2 = planes[2];
        for (int i = 0; i < count; i++)
        {
            if ((i & 0xFFFF) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            float y = p1[i] + C128;
            float cb = p0[i];
            float cr = p2[i];
            p0[i] = MathF.FusedMultiplyAdd(CrCr, cr, y);
            p1[i] = MathF.FusedMultiplyAdd(CgCr, cr, MathF.FusedMultiplyAdd(CgCb, cb, y));
            p2[i] = MathF.FusedMultiplyAdd(CbCb, cb, y);
        }
    }
}
