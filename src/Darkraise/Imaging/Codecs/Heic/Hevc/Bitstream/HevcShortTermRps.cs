namespace Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;

// st_ref_pic_set(stRpsIdx), 7.3.7, with the derivation of 7.4.8. They tell a video which pictures are kept. Intra pictures reference
// nothing, but the sets are read to reach the syntax after them. A later set may be predicted from an earlier one.
internal sealed class HevcShortTermRps
{
    private const int MaxDeltaPoc = 1 << 15;

    private HevcShortTermRps(int[] deltaPocS0, bool[] usedS0, int[] deltaPocS1, bool[] usedS1)
    {
        DeltaPocS0 = deltaPocS0;
        UsedByCurrPicS0 = usedS0;
        DeltaPocS1 = deltaPocS1;
        UsedByCurrPicS1 = usedS1;
    }

    internal int[] DeltaPocS0 { get; }

    internal bool[] UsedByCurrPicS0 { get; }

    internal int[] DeltaPocS1 { get; }

    internal bool[] UsedByCurrPicS1 { get; }

    internal int NumDeltaPocs => DeltaPocS0.Length + DeltaPocS1.Length;

    // sets: the SPS's sets before this one, all of them for a slice header's set, whose stRpsIdx is spsSetCount.
    // maxDecPicBufferingMinus1: sps_max_dec_pic_buffering_minus1 of the highest sub-layer, which bounds a set.
    internal static HevcShortTermRps Read(
        ref HevcBitReader reader,
        int stRpsIdx,
        int spsSetCount,
        ReadOnlySpan<HevcShortTermRps> sets,
        int maxDecPicBufferingMinus1
    )
    {
        if (stRpsIdx != 0 && reader.Flag("inter_ref_pic_set_prediction_flag"))
            return ReadPredicted(ref reader, stRpsIdx, stRpsIdx == spsSetCount, sets, maxDecPicBufferingMinus1);

        uint negative = reader.Ue("num_negative_pics");
        if (negative > (uint)maxDecPicBufferingMinus1)
            throw new MalformedFileException("An HEVC reference picture set's num_negative_pics is above the DPB size.");
        uint positive = reader.Ue("num_positive_pics");
        if (positive > (uint)maxDecPicBufferingMinus1 - negative)
            throw new MalformedFileException("An HEVC reference picture set's num_positive_pics is above the DPB size.");

        var s0 = new int[negative];
        var used0 = new bool[negative];
        int poc = 0;
        for (int i = 0; i < s0.Length; i++)
        {
            poc -= DeltaPoc(ref reader, "delta_poc_s0_minus1");
            s0[i] = poc;
            used0[i] = reader.Flag("used_by_curr_pic_s0_flag");
        }

        var s1 = new int[positive];
        var used1 = new bool[positive];
        poc = 0;
        for (int i = 0; i < s1.Length; i++)
        {
            poc += DeltaPoc(ref reader, "delta_poc_s1_minus1");
            s1[i] = poc;
            used1[i] = reader.Flag("used_by_curr_pic_s1_flag");
        }

        return new HevcShortTermRps(s0, used0, s1, used1);
    }

    private static int DeltaPoc(ref HevcBitReader reader, string name)
    {
        uint minus1 = reader.Ue(name);
        if (minus1 >= MaxDeltaPoc)
            throw new MalformedFileException($"An HEVC reference picture set's {name} is above 2^15 - 1.");
        return (int)minus1 + 1;
    }

    private static HevcShortTermRps ReadPredicted(
        ref HevcBitReader reader,
        int stRpsIdx,
        bool inSliceHeader,
        ReadOnlySpan<HevcShortTermRps> sets,
        int maxDecPicBufferingMinus1
    )
    {
        int deltaIdx = 1;
        if (inSliceHeader)
        {
            uint deltaIdxMinus1 = reader.Ue("delta_idx_minus1");
            if (deltaIdxMinus1 >= (uint)stRpsIdx)
                throw new MalformedFileException("An HEVC reference picture set predicts from a set before the first.");
            deltaIdx = (int)deltaIdxMinus1 + 1;
        }

        HevcShortTermRps reference = sets[stRpsIdx - deltaIdx];
        bool sign = reader.Flag("delta_rps_sign");
        uint absMinus1 = reader.Ue("abs_delta_rps_minus1");
        if (absMinus1 >= MaxDeltaPoc)
            throw new MalformedFileException("An HEVC reference picture set's abs_delta_rps_minus1 is above 2^15 - 1.");
        int deltaRps = (sign ? -1 : 1) * ((int)absMinus1 + 1);

        int count = reference.NumDeltaPocs + 1;
        var used = new bool[count];
        var useDelta = new bool[count];
        for (int j = 0; j < count; j++)
        {
            used[j] = reader.Flag("used_by_curr_pic_flag");
            useDelta[j] = used[j] || reader.Flag("use_delta_flag");
        }

        // (7-61) and (7-62): the reference set's pictures moved by deltaRps, and the reference picture itself.
        int negativeCount = reference.DeltaPocS0.Length;
        int positiveCount = reference.DeltaPocS1.Length;
        var s0 = new List<int>();
        var used0 = new List<bool>();
        for (int j = positiveCount - 1; j >= 0; j--)
            Add(s0, used0, reference.DeltaPocS1[j] + deltaRps, negativeCount + j, negative: true);
        Add(s0, used0, deltaRps, reference.NumDeltaPocs, negative: true);
        for (int j = 0; j < negativeCount; j++)
            Add(s0, used0, reference.DeltaPocS0[j] + deltaRps, j, negative: true);

        var s1 = new List<int>();
        var used1 = new List<bool>();
        for (int j = negativeCount - 1; j >= 0; j--)
            Add(s1, used1, reference.DeltaPocS0[j] + deltaRps, j, negative: false);
        Add(s1, used1, deltaRps, reference.NumDeltaPocs, negative: false);
        for (int j = 0; j < positiveCount; j++)
            Add(s1, used1, reference.DeltaPocS1[j] + deltaRps, negativeCount + j, negative: false);

        if (s0.Count + s1.Count > maxDecPicBufferingMinus1)
            throw new MalformedFileException("An HEVC predicted reference picture set holds more pictures than the DPB.");
        return new HevcShortTermRps([.. s0], [.. used0], [.. s1], [.. used1]);

        void Add(List<int> pocs, List<bool> flags, int deltaPoc, int j, bool negative)
        {
            if ((negative ? deltaPoc < 0 : deltaPoc > 0) && useDelta[j])
            {
                pocs.Add(deltaPoc);
                flags.Add(used[j]);
            }
        }
    }
}
