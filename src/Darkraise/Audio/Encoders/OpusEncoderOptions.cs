using Darkraise.Audio.Opus;

namespace Darkraise.Audio.Encoders;

/// <summary>
/// How sound is encoded as Opus, for music and all other sound at 24,000 bits a second and channel or more. Opus always has 48,000
/// samples a second; sound of another rate is converted.
/// </summary>
public sealed record OpusEncoderOptions : AudioEncoderOptions
{
    /// <summary>The fewest bits a second for each channel.</summary>
    public const int LeastBitRatePerChannel = 16_000;

    /// <summary>The most bits a second for each channel.</summary>
    public const int MostBitRatePerChannel = 256_000;

    /// <summary>
    /// How many bits a second the whole sound has on average; what is hard to encode gets more and silence almost none. Null takes 64,000
    /// for one channel, 96,000 for two and 48,000 for each of more.
    /// </summary>
    public int? BitRate { get; init; }

    internal override AudioPacketEncoder Create(int sampleRate, int channels)
    {
        int rate =
            BitRate
            ?? channels switch
            {
                1 => 64_000,
                _ => channels * 48_000,
            };
        return new OpusPacketEncoder(sampleRate, channels, Check(rate, channels, LeastBitRatePerChannel, MostBitRatePerChannel));
    }
}
