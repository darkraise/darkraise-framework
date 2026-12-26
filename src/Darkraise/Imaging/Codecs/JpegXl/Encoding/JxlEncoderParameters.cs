// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_frame.cc, enc_cache.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding;

internal enum JxlFrameKind
{
    // Modular, every sample exact.
    Lossless,

    // VarDCT of a picture, with its alpha as an exact modular channel.
    Lossy,

    // VarDCT that carries a JPEG's own coefficients.
    Jpeg,
}

// What one frame is encoded with, fixed before the first pixel is read. Effort runs from 3 to 7 (libjxl's Falcon to
// Squirrel tiers). Distance is libjxl's butteraugli distance of a lossy frame and 0 for the other kinds, whose code reads
// Kind and never the distance.
internal sealed record JxlEncoderParameters(JxlFrameKind Kind, float Distance, int Effort)
{
    public const int MinEffort = 3;
    public const int MaxEffort = 7;

    // Over this size on either side, a lossless frame gives each group its own tree instead of one tree learned from
    // every group: the learner then holds one group's samples at a time.
    public const int GlobalTreeMaxSide = 2048;

    // libjxl's numeric speed tier, which its formulas use: 3 at effort 7, 7 at effort 3.
    public int SpeedTier => 10 - Effort;

    // The filters the frame header signals, as LoopFilterFromParams sets them.
    public bool Gaborish => Kind == JxlFrameKind.Lossy && Effort >= 5 && Distance > 0.5f;

    public int EpfIterations =>
        Kind != JxlFrameKind.Lossy ? 0
        : Distance >= 4.0f ? 3
        : Distance >= 1.5f ? 2
        : Distance >= 0.7f ? 1
        : 0;

    // The bits below the DC step that the quantised DC of every DC group keeps.
    public int ExtraDcPrecision => Kind == JxlFrameKind.Lossy && Effort >= 4 ? 1 : 0;
}
