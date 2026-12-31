using Darkraise.Audio.Flac;
using Darkraise.Audio.Mpeg;
using Darkraise.Audio.Opus;
using Darkraise.Audio.Vorbis;
using Darkraise.Audio.Wav;
using Darkraise.Imaging;
using Darkraise.Media;

namespace Darkraise.Audio;

/// <summary>
/// Decodes the packets of one track of sound that a <see cref="MediaReader"/> gives, one after the other. For a whole file
/// <see cref="MediaAudioDecoder"/> is easier. One caller at a time uses it.
/// </summary>
public abstract class AudioPacketDecoder
{
    private protected AudioPacketDecoder(string codec, int sampleRate, int channels, AudioLimits limits)
    {
        if (sampleRate <= 0 || channels <= 0)
            throw new MalformedFileException("The track of sound does not tell its channels or its sample rate.");
        if (channels > limits.MaxChannels || sampleRate > limits.MaxSampleRate)
            throw new AudioLimitExceededException(
                $"The sound has {channels} channels of {sampleRate} samples a second, and the limits are {limits.MaxChannels} and {limits.MaxSampleRate}."
            );
        (Codec, SampleRate, Channels) = (codec, sampleRate, channels);
    }

    /// <summary>The name of the codec, such as <c>Opus</c>.</summary>
    public string Codec { get; }

    /// <summary>Frames per second. Opus always has 48,000.</summary>
    public int SampleRate { get; }

    /// <summary>Samples per frame.</summary>
    public int Channels { get; }

    /// <summary>
    /// How many frames before a place have to be decoded for that place to be right, after a <see cref="Reset"/> in the middle of
    /// a track.
    /// </summary>
    public int LeadFrames { get; private protected init; }

    // How many frames at the start are not to be heard, where the codec tells that itself.
    internal int Delay { get; private protected init; }

    // Whether all packets but the last have the same number of frames, as a rule.
    internal bool HasEqualPackets { get; private protected init; } = true;

    // Whether the start of a packet is mixed with the end of the one right before it, and is wrong with any other.
    internal bool BlendsPackets { get; private protected init; }

    // How many bits a sample has that is not compressed, or is without loss.
    internal int? BitsPerSample { get; private protected init; }

    /// <summary>
    /// Makes a decoder for a track: of Opus, Vorbis, FLAC, MP3 and the layers I and II of MPEG audio, or uncompressed sound. For AAC
    /// there is <see cref="Aac.AacAudio.CreatePacketDecoder"/>.
    /// </summary>
    /// <param name="track">The track.</param>
    /// <param name="options">The limits; <see cref="AudioDecodeOptions.Default"/> when null.</param>
    /// <returns>The decoder; null when there is none for the codec, or the track is encrypted.</returns>
    /// <exception cref="FileFormatException">What the track says of its codec is damaged, passes a limit or is not supported.</exception>
    public static AudioPacketDecoder? TryCreate(MediaTrack track, AudioDecodeOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(track);
        AudioLimits limits = (options ?? AudioDecodeOptions.Default).Limits;
        if (track.IsEncrypted)
            return null;
        return track.Codec switch
        {
            MediaCodecs.Opus => new OpusPacketDecoder(track, limits),
            MediaCodecs.Vorbis => VorbisPacketDecoder.Create(track, limits),
            MediaCodecs.Flac => FlacPacketDecoder.Create(track, limits),
            MediaCodecs.Mp3 => new MpegPacketDecoder(track, limits),
            MediaCodecs.PcmLittleEndian or MediaCodecs.PcmBigEndian or MediaCodecs.PcmFloat => PcmPacketDecoder.Create(
                track,
                limits
            ),
            _ => null,
        };
    }

    /// <summary>Decodes the next packet of the track.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="samples">
    /// Its frames, interleaved, which are good until the next call; empty when the packet is only needed for the next one.
    /// </param>
    /// <returns>
    /// False when the packet is damaged and nothing is heard of it. MPEG audio that is damaged behind its header gives silence instead.
    /// </returns>
    public abstract bool TryDecode(ReadOnlySpan<byte> packet, out ReadOnlySpan<float> samples);

    /// <summary>Forgets the packets before, because the next one does not follow them.</summary>
    public abstract void Reset();
}
