using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Media.Ogg;

namespace Darkraise.Audio.Vorbis;

/// <summary>
/// Decodes Ogg Vorbis files, written from the Vorbis I specification. Files that stand behind each
/// other are one sound when they have the same channels and sample rate, or else only the first is heard; floor type
/// 0, which no libvorbis release since 2002 writes, is refused as unsupported. Seeking is exact to the frame.
/// </summary>
public sealed class VorbisDecoder : IAudioDecoder
{
    /// <inheritdoc />
    public AudioFormatInfo Format { get; } = new("ogg", "Ogg Vorbis", [".ogg", ".oga"]);

    /// <inheritdoc />
    public bool CanDecode(ReadOnlySpan<byte> header, string? extension) =>
        IsVorbis(header) || (extension is not null && Format.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase));

    // Ogg files hold other codecs too; a header too short to tell counts as Vorbis.
    private static bool IsVorbis(ReadOnlySpan<byte> header)
    {
        const int PageHead = 27;
        if (!header.StartsWith("OggS"u8))
            return false;
        int packet = header.Length < PageHead ? header.Length : PageHead + header[PageHead - 1];
        return header.Length < packet + 7 || header[packet..].StartsWith("\u0001vorbis"u8);
    }

    /// <inheritdoc />
    public AudioStream Open(IByteSource source, AudioDecodeOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        AudioLimits limits = options.Limits;
        if (source.Length > limits.MaxInputBytes)
            throw new AudioLimitExceededException(
                $"the file holds {source.Length} bytes, over the MaxInputBytes cap of {limits.MaxInputBytes}."
            );
        OggReader reader = OpenReader(source, limits, cancellationToken);
        try
        {
            foreach (MediaTrack track in reader.Tracks)
            {
                if (track.Codec == MediaCodecs.Vorbis && AudioPacketDecoder.TryCreate(track, options) is { } decoder)
                    return MediaAudioStream.Open(
                        new MediaSound(reader, track, decoder, AudioPacketDecoder.TryCreate, options, source.Length),
                        source,
                        limits,
                        cancellationToken
                    );
            }

            throw new UnsupportedFormatException("The Ogg file has no Vorbis sound.");
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }

    // Of files behind each other those are heard that go on as the first began.
    private OggReader OpenReader(IByteSource source, AudioLimits limits, CancellationToken cancellationToken)
    {
        const int HeadBytes = 64;
        try
        {
            return OggReader.Open(source, MediaSound.LimitsOf(limits), cancellationToken, isUniform: true);
        }
        catch (ImageLimitExceededException exceeded)
        {
            throw new AudioLimitExceededException(exceeded.Message);
        }
        catch (UnsupportedFormatException)
        {
            byte[] head = new byte[HeadBytes];
            if (!CanDecode(head.AsSpan(0, source.ReadAt(0, head)), null))
                throw;
            throw new MalformedFileException("The Vorbis sound is damaged: its headers are missing.");
        }
    }
}
