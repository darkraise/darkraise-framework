namespace Darkraise.Audio.Aac;

/// <summary>How the encoder cuts a frame into windows, and which of them share their scale factors.</summary>
internal sealed class AacWindowPlan(int rateIndex)
{
    /// <summary>One of <see cref="AacWindows"/>.</summary>
    internal int Sequence { get; private set; }

    internal bool IsShort => Sequence == AacWindows.Short;

    internal short[] Bands { get; private set; } = AacTables.LongBands[rateIndex];

    /// <summary>How many bands of each window can have values.</summary>
    internal int BandCount { get; private set; }

    internal int GroupCount { get; private set; }

    /// <summary>How many windows each group has.</summary>
    internal byte[] Groups { get; } = new byte[8];

    /// <summary>How many parts with a scale factor of their own there are.</summary>
    internal int PartCount => GroupCount * BandCount;

    internal int WindowCount => IsShort ? 8 : 1;

    /// <param name="sequence">The windows, each a group of its own.</param>
    /// <param name="end">Where the frequencies end that are encoded, for a long window.</param>
    internal void Set(int sequence, int end)
    {
        Sequence = sequence;
        Bands = IsShort ? AacTables.ShortBands[rateIndex] : AacTables.LongBands[rateIndex];
        int last = IsShort ? (end + 7) / 8 : end;
        BandCount = 0;
        while (BandCount < Bands.Length - 1 && Bands[BandCount] < last)
            BandCount++;
        GroupCount = WindowCount;
        Array.Fill(Groups, (byte)1);
    }

    /// <summary>Makes groups of neighbours whose loudness is alike.</summary>
    internal void Group(ReadOnlySpan<float> loudness)
    {
        const float Alike = 3;
        GroupCount = 0;
        float sum = 0;
        for (int i = 0; i < loudness.Length; i++)
        {
            float own = loudness[i] + 1;
            if (i > 0)
            {
                float mean = sum / Groups[GroupCount - 1];
                if (own < mean * Alike && mean < own * Alike)
                {
                    Groups[GroupCount - 1]++;
                    sum += own;
                    continue;
                }
            }

            Groups[GroupCount++] = 1;
            sum = own;
        }
    }
}
