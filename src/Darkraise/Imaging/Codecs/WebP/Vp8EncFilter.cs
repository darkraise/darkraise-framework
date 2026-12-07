// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/enc/filter_enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.WebP;

// The filter strength libwebp settles on after coding. Its SSIM search (VP8InitFilter, VP8StoreFilterStats, DoFilter,
// GetMBSSIM and dsp/ssim.c) runs only when lf_stats is allocated, which InitVP8Encoder does only for autofilter, and
// WebPConfigInit leaves autofilter 0; it is not ported. VP8FilterStrengthFromDelta is in Vp8EncQuant.
internal static class Vp8EncFilter
{
    // VP8AdjustFilterStrength without lf_stats.
    public static void AdjustFilterStrength(Vp8EncContext enc)
    {
        ArgumentNullException.ThrowIfNull(enc);
        if (enc.FilterStrength > 0)
        {
            int maxLevel = 0;
            for (int s = 0; s < Vp8EncContext.NumMbSegments; s++)
            {
                Vp8SegmentInfo dqm = enc.Dqm[s];
                // this '>> 3' accounts for some inverse WHT scaling
                int delta = (dqm.MaxEdge * dqm.Y2.Q[1]) >> 3;
                int level = Vp8EncQuant.FilterStrengthFromDelta(enc.FilterHdr.Sharpness, delta);
                if (level > dqm.FStrength)
                {
                    dqm.FStrength = level;
                }
                if (maxLevel < dqm.FStrength)
                {
                    maxLevel = dqm.FStrength;
                }
            }
            enc.FilterHdr.Level = maxLevel;
        }
    }
}
