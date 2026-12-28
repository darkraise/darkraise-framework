using Darkraise.Audio.Mpeg;

namespace Darkraise.Audio.Aac;

/// <summary>How a frame is cut into windows, and which of them share their scale factors.</summary>
internal sealed class AacWindows
{
    internal const int Long = 0,
        Start = 1,
        Short = 2,
        Stop = 3;

    private readonly int _rate;
    private readonly byte[] _lengths = new byte[8];

    internal AacWindows(int rateIndex) => (_rate, Bands) = (rateIndex, AacTables.LongBands[rateIndex]);

    internal int Sequence { get; private set; }

    /// <summary>1 for the window after Kaiser and Bessel, 0 for a sine.</summary>
    internal int Shape { get; private set; }

    internal bool IsShort => Sequence == Short;

    /// <summary>How many bands have values.</summary>
    internal int BandCount { get; private set; }

    /// <summary>Where the bands of a window begin.</summary>
    internal short[] Bands { get; private set; }

    /// <summary>How many windows each group has.</summary>
    internal ReadOnlySpan<byte> Groups => _lengths.AsSpan(0, GroupCount);

    internal int GroupCount { get; private set; } = 1;

    internal int ShapedBands => IsShort ? AacTables.ShortShaped[_rate] : AacTables.LongShaped[_rate];

    internal bool TryRead(ref MpegBits bits)
    {
        bits.Position++;
        Sequence = bits.Read(2);
        Shape = bits.Read(1);
        GroupCount = 1;
        _lengths[0] = 1;
        if (IsShort)
        {
            BandCount = bits.Read(4);
            Bands = AacTables.ShortBands[_rate];
            for (int i = 0; i < 7; i++)
            {
                if (bits.Read(1) != 0)
                    _lengths[GroupCount - 1]++;
                else
                    _lengths[GroupCount++] = 1;
            }
        }
        else
        {
            BandCount = bits.Read(6);
            Bands = AacTables.LongBands[_rate];
            // Prediction from the frames before, which only other object types have.
            if (bits.Read(1) != 0)
                return false;
        }

        return BandCount < Bands.Length && !bits.IsOver;
    }
}
