namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// How the CTU search spends its time. Both code CUs of 64 to 8 samples and, at 8, four 4x4 luma units. A CU of 64 samples
// is never searched: it is only tried by merging four CUs of 32 (Kvazaar's combine_intra_cus, on by default), and has
// four 32x32 transform units, whose split is inferred.
internal enum HevcSearchEffort
{
    // Kvazaar's --rd 1 --pu-depth-intra 1-4: one mode per CU is reconstructed, the best of the rough SATD search.
    Fast,

    // Kvazaar's --rd 2 --pu-depth-intra 1-4: several of the rough search's modes are transformed, quantised and costed.
    Slow,
}

// The settings of one picture. BitDepth is 8 or 10 for every plane; Qp is 0 to 51 and holds for the whole picture.
internal sealed record HevcEncoderSettings(int BitDepth, int Qp, HevcSearchEffort Effort);
