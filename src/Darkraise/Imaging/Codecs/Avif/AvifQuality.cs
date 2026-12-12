// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/codec_aom.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Quant;

namespace Darkraise.Imaging.Codecs.Avif;

// How libavif's aom codec turns a quality into libaom's base qindex at tune=psnr, the tune the encoder follows.
internal static class AvifQuality
{
    // aomQualityToQuantizer without tune=iq, whose own table libavif picks only by default and never at tune=psnr;
    // libaom codes quantizer 0 losslessly (AV1E_SET_LOSSLESS).
    internal static int QuantizerFor(int quality)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(quality, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quality, 100);
        return ((100 - quality) * 63 + 50) / 100;
    }

    // The quantizer as libaom's cq-level, which an all-intra end-usage-Q frame codes as its base qindex.
    internal static int QIndex(int quality) => Quantizer.QIndexFromQuantizer(QuantizerFor(quality));
}
