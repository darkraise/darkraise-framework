namespace Darkraise.Audio.Encoders;

/// <summary>
/// How sound is encoded. The options of a codec name it: <see cref="FlacEncoderOptions"/>, <see cref="OpusEncoderOptions"/>,
/// <see cref="Vorbis.VorbisEncoderOptions"/> and <see cref="Aac.AacEncoderOptions"/>.
/// </summary>
public abstract record AudioEncoderOptions
{
    private protected AudioEncoderOptions() { }

    // Makes the encoder of the codec, for sound that has been checked to have channels and a rate.
    internal abstract AudioPacketEncoder Create(int sampleRate, int channels);

    private protected static int Check(int bitRate, int channels, int least, int most) =>
        bitRate / channels >= least && bitRate / channels <= most
            ? bitRate
            : throw new ArgumentOutOfRangeException(
                nameof(bitRate),
                bitRate,
                $"The sound can have {least} to {most} bits a second for each channel."
            );
}
