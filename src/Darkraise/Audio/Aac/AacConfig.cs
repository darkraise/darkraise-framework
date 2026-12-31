using Darkraise.Audio.Mpeg;
using Darkraise.Imaging;

namespace Darkraise.Audio.Aac;

/// <summary>What the head of a track says about its sound of AAC (the AudioSpecificConfig of ISO/IEC 14496-3).</summary>
/// <param name="SampleRate">The rate of the sound without the high frequencies that are added.</param>
/// <param name="RateIndex">Its index, or that of the nearest rate.</param>
/// <param name="FullRate">The rate with them; 0 when there are none, or the head does not say.</param>
/// <param name="HasHigh">Whether high frequencies are added (SBR); null when the head does not say.</param>
/// <param name="HasStereo">Whether a second channel is made from the first (parametric stereo); null when the head does not say.</param>
/// <param name="Layout">The channels; null when only the packets tell them.</param>
internal sealed record AacConfig(int SampleRate, int RateIndex, int FullRate, bool? HasHigh, bool? HasStereo, AacLayout? Layout)
{
    private const int LowComplexity = 2,
        High = 5,
        Stereo = 29;

    internal static AacConfig Read(ReadOnlySpan<byte> data)
    {
        var bits = new MpegBits(data);
        int kind = ReadKind(ref bits);
        (int rate, int channels) = (ReadRate(ref bits), bits.Read(4));
        int fullRate = 0;
        bool? hasHigh = null,
            hasStereo = null;
        if (kind is High or Stereo)
        {
            (hasHigh, hasStereo) = (true, kind == Stereo ? true : null);
            fullRate = ReadRate(ref bits);
            kind = ReadKind(ref bits);
        }

        if (kind != LowComplexity)
            throw new UnsupportedFormatException($"The AAC sound has the object type {kind}; only 2, 5 and 29 are supported.");
        bool isShorter = bits.Read(1) != 0;
        if (bits.Read(1) != 0)
            bits.Position += 14;
        bits.Position++;
        AacLayout? layout =
            channels == 0
                ? AacLayout.TryRead(ref bits)
                    ?? throw new MalformedFileException("The arrangement of the channels of the AAC sound is damaged.")
                : AacLayout.Of(channels);
        if (bits.IsOver)
            throw new MalformedFileException("The head of the AAC sound is cut off.");
        if (isShorter)
            throw new UnsupportedFormatException("The AAC sound has frames of 960 samples, which are not supported.");
        // What older decoders do not look at.
        const int HighMark = 0x2B7,
            StereoMark = 0x548;
        if (hasHigh is null && bits.Length - bits.Position >= 16 && bits.Read(11) == HighMark && ReadKind(ref bits) == High)
        {
            hasHigh = bits.Read(1) != 0;
            if (hasHigh.Value)
            {
                fullRate = ReadRate(ref bits);
                if (bits.Length - bits.Position >= 12 && bits.Read(11) == StereoMark)
                    hasStereo = bits.Read(1) != 0;
            }
        }

        return Create(rate, bits.IsOver ? 0 : fullRate, bits.IsOver ? null : hasHigh, hasStereo, layout);
    }

    internal static AacConfig Create(int rate, int fullRate, bool? hasHigh, bool? hasStereo, AacLayout? layout)
    {
        if (rate <= 0)
            throw new MalformedFileException("The AAC sound has a sample rate that cannot be.");
        ReadOnlySpan<int> lowest = [92017, 75132, 55426, 46009, 37566, 27713, 23004, 18783, 13856, 11502, 9391];
        int index = 0;
        while (index < lowest.Length && rate < lowest[index])
            index++;
        return new AacConfig(rate, index, fullRate, hasHigh, hasStereo, layout);
    }

    private static int ReadKind(ref MpegBits bits)
    {
        int kind = bits.Read(5);
        return kind == 31 ? 32 + bits.Read(6) : kind;
    }

    private static int ReadRate(ref MpegBits bits)
    {
        int index = bits.Read(4);
        return index == 15 ? bits.Read(24)
            : index < AacTables.Rates.Length ? AacTables.Rates[index]
            : throw new MalformedFileException("The AAC sound has a sample rate that cannot be.");
    }
}
