using Darkraise.Audio.Flac;

namespace Darkraise.Audio.Encoders;

/// <summary>How sound is encoded as FLAC, which loses nothing of whole numbers.</summary>
public sealed record FlacEncoderOptions : AudioEncoderOptions
{
    private readonly int _bitsPerSample = 16;

    /// <summary>
    /// How many bits a sample has, from 8 to 24. Samples are rounded to them, and those past full scale are cut off. Sound that was
    /// decoded from as many bits or fewer comes back exactly.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The number is less than 8 or more than 24.</exception>
    public int BitsPerSample
    {
        get => _bitsPerSample;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 8);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 24);
            _bitsPerSample = value;
        }
    }

    internal override AudioPacketEncoder Create(int sampleRate, int channels) =>
        new FlacPacketEncoder(sampleRate, channels, BitsPerSample);
}
