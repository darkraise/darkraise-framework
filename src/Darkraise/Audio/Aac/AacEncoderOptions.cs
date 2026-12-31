using Darkraise.Audio.Encoders;

namespace Darkraise.Audio.Aac;

/// <summary>
/// How sound is encoded as AAC of low complexity, which almost every device plays, in <c>.m4a</c>, <c>.mp4</c> and other files. AAC is under patents in some countries, and whoever distributes an encoder has to see to the licences; that is why these
/// options are apart from those of the other codecs.
/// </summary>
public sealed record AacEncoderOptions : AudioEncoderOptions
{
    /// <summary>The fewest bits a second for each channel.</summary>
    public const int LeastBitRatePerChannel = 16_000;

    /// <summary>The most bits a second for each channel, at 48,000 samples a second; at lower rates they are as many fewer.</summary>
    public const int MostBitRatePerChannel = 256_000;

    /// <summary>
    /// How many bits a second the whole sound has on average; what is hard to encode gets more and silence almost none. Null takes 80,000
    /// for one channel, 128,000 for two and 64,000 for each of more.
    /// </summary>
    public int? BitRate { get; init; }

    internal override AudioPacketEncoder Create(int sampleRate, int channels)
    {
        int rate =
                BitRate
                ?? channels switch
                {
                    1 => 80_000,
                    _ => channels * 64_000,
                },
            most = (int)Math.Min(MostBitRatePerChannel, (long)MostBitRatePerChannel * sampleRate / 48_000);
        if (BitRate is null)
            rate = Math.Min(rate, most * channels);
        else
            rate = Check(rate, channels, Math.Min(LeastBitRatePerChannel, most), most);
        return new AacPacketEncoder(sampleRate, channels, rate);
    }
}
