using Darkraise.Audio.Encoders;
using Darkraise.Media;

namespace Darkraise.Audio.Vorbis;

/// <summary>How sound is encoded as Vorbis, by <see cref="VorbisEncoder"/> or an <see cref="AudioFileWriter"/>.</summary>
public sealed record VorbisEncoderOptions : AudioEncoderOptions
{
    /// <summary>Default options.</summary>
    public static VorbisEncoderOptions Default { get; } = new();

    /// <summary>
    /// From 0 (smallest) to 1 (closest to the source): how much noise there is, which stays the same however many bits that takes.
    /// Any other number is refused with an <see cref="ArgumentOutOfRangeException"/> when the encoder is made.
    /// </summary>
    public float Quality { get; init; } = 0.5f;

    /// <summary>Comments stored in the file, as <c>NAME=value</c>.</summary>
    public IReadOnlyList<string> Comments { get; init; } = [];

    internal override AudioPacketEncoder Create(int sampleRate, int channels) =>
        new VorbisPacketEncoder(sampleRate, channels, this with { Quality = Check(Quality) });

    private static float Check(float quality) =>
        quality is >= 0 and <= 1
            ? quality
            : throw new ArgumentOutOfRangeException(nameof(quality), quality, "The quality goes from 0 to 1.");
}

/// <summary>
/// Encodes a clip as Ogg Vorbis (Vorbis I), which libvorbis, stb_vorbis and every engine that plays Ogg can read. The length is exact. For
/// sound that is not in memory there is <see cref="AudioFileWriter"/>.
/// </summary>
public static class VorbisEncoder
{
    /// <summary>Writes <paramref name="clip"/> to <paramref name="output"/> as an Ogg Vorbis file.</summary>
    /// <param name="output">Where the file goes; written from its position.</param>
    /// <param name="clip">The clip: 1 to 255 channels at any rate.</param>
    /// <param name="options">The quality and comments; <see cref="VorbisEncoderOptions.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the encode.</param>
    public static void Write(
        Stream output,
        AudioClip clip,
        VorbisEncoderOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(clip);
        if (clip.Channels > 255)
            throw new ArgumentException("Vorbis takes at most 255 channels.", nameof(clip));
        const int FramesAtOnce = 1 << 14;
        using var writer = AudioFileWriter.Create(
            output,
            MediaFormat.Ogg,
            options ?? VorbisEncoderOptions.Default,
            clip.SampleRate,
            clip.Channels
        );
        for (ReadOnlySpan<float> rest = clip.Samples; !rest.IsEmpty; )
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = Math.Min(rest.Length, FramesAtOnce * clip.Channels);
            writer.Write(rest[..count]);
            rest = rest[count..];
        }

        writer.Finish();
    }

    /// <summary>The file <see cref="Write"/> makes, as bytes.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="options">The quality and comments.</param>
    /// <param name="cancellationToken">Stops the encode.</param>
    /// <returns>The Ogg Vorbis file.</returns>
    public static byte[] Encode(
        AudioClip clip,
        VorbisEncoderOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        using var stream = new MemoryStream();
        Write(stream, clip, options, cancellationToken);
        return stream.ToArray();
    }
}
