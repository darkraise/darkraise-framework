namespace Darkraise.Imaging.Codecs;

/// <summary>A colour description as ITU-T H.273 code points (CICP), as AV1, HEVC, HEIF, PNG and JPEG XL state it.</summary>
/// <param name="Primaries">The colour primaries code point (1 is BT.709, 9 is BT.2020, 12 is Display P3).</param>
/// <param name="Transfer">The transfer characteristics code point (13 is sRGB, 16 is PQ, 18 is HLG).</param>
/// <param name="Matrix">The matrix coefficients code point (0 is identity, 1 is BT.709, 6 is BT.601).</param>
/// <param name="FullRange">Whether the coded samples use the full range rather than the limited (video) range.</param>
public sealed record CicpColour(int Primaries, int Transfer, int Matrix, bool FullRange);
