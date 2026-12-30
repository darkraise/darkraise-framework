using Darkraise.Audio.Mpeg;

namespace Darkraise.Audio.Aac;

/// <summary>What all frames of added high frequencies (SBR) have in common until the next header.</summary>
/// <param name="Bands">What the bands depend on.</param>
/// <param name="IsCoarse">Whether levels are in steps of 3 dB, not 1.5 dB.</param>
/// <param name="LimiterBands">How fine the bands are in which the gain is limited.</param>
/// <param name="LimiterGain">To what it is limited.</param>
/// <param name="IsSmoothInFrequency">Whether each frequency has a gain of its own.</param>
/// <param name="IsSmoothInTime">Whether gains change slowly.</param>
internal sealed record SbrHeader(
    SbrBandChoice Bands,
    bool IsCoarse,
    int LimiterBands,
    int LimiterGain,
    bool IsSmoothInFrequency,
    bool IsSmoothInTime
)
{
    internal static SbrHeader Read(ref MpegBits bits)
    {
        bool isCoarse = bits.Read(1) != 0;
        (int start, int stop, int crossover) = (bits.Read(4), bits.Read(4), bits.Read(3));
        bits.Position += 2;
        bool hasBands = bits.Read(1) != 0,
            hasLimits = bits.Read(1) != 0;
        (int scale, bool isAltered, int noise) = hasBands ? (bits.Read(2), bits.Read(1) != 0, bits.Read(2)) : (2, true, 2);
        (int limiter, int gain, bool isFine, bool isSmooth) = hasLimits
            ? (bits.Read(2), bits.Read(2), bits.Read(1) != 0, bits.Read(1) == 0)
            : (2, 2, true, false);
        return new SbrHeader(
            new SbrBandChoice(start, stop, crossover, scale, isAltered, noise),
            isCoarse,
            limiter,
            gain,
            isFine,
            isSmooth
        );
    }
}

/// <summary>What the bands of added frequencies depend on, in the words of the header.</summary>
internal readonly record struct SbrBandChoice(int Start, int Stop, int Crossover, int Scale, bool IsAltered, int Noise);
