// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/stage_spot.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// SpotColorStage: a spot colour channel mixed into the colour planes, by its amount times the colour's solidity, after
// the colour transform (in linear light for an XYB frame).
internal static class JxlSpotStage
{
    // spotColor holds the channel's red, green, blue and solidity.
    public static void Apply(float[][] color, float[] spot, float[] spotColor, CancellationToken cancellationToken)
    {
        float scale = spotColor[3];
        for (int c = 0; c < color.Length; c++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.Spot, c, cancellationToken);
            float[] p = color[c];
            float target = spotColor[c];
            for (int x = 0; x < p.Length; x++)
            {
                float mix = scale * spot[x];
                p[x] = (mix * target) + ((1.0f - mix) * p[x]);
            }
        }
    }
}
