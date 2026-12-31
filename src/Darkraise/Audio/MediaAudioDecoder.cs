using Darkraise.Audio.Aac;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Media.Codecs;
using Darkraise.Media.Mp4;

namespace Darkraise.Audio;

/// <summary>
/// Decodes the sound of media files: MP4, Matroska and WebM, Ogg, and MPEG transport streams, with sound that
/// <see cref="AudioPacketDecoder"/> knows. Of several tracks it takes the first that is a default one, or else the first.
/// </summary>
/// <remarks>
/// Silence stands where the file has a gap. Transport streams, and most Matroska files, tell times that are rounded, so that
/// there a seek and the number of frames may be off by up to a millisecond. After a seek the samples of Opus are not to the
/// last bit what they are when the file is read from its start.
/// </remarks>
public sealed class MediaAudioDecoder : IAudioDecoder
{
    /// <inheritdoc />
    public AudioFormatInfo Format { get; private init; } =
        new("media", "Media file", [".opus", ".oga", ".m4a", ".m4b", ".mp4", ".mov", ".mka", ".mkv", ".webm", ".ts", ".m2ts"]);

    // A decoder of AAC too, which a host asks for with AacAudio.WithAac.
    internal static MediaAudioDecoder WithAac()
    {
        var decoder = new MediaAudioDecoder { DecodesAac = true };
        return new() { DecodesAac = true, Format = decoder.Format with { Extensions = [.. decoder.Format.Extensions, ".aac"] } };
    }

    internal bool DecodesAac { get; private init; }

    /// <inheritdoc />
    public bool CanDecode(ReadOnlySpan<byte> header, string? extension) =>
        header.StartsWith("OggS"u8)
        || header.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3])
        || Mp4Reader.Is(header)
        || DecodesAac && AdtsHeader.Read(header) is not null
        || (extension is not null && Format.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase));

    /// <inheritdoc />
    public AudioStream Open(IByteSource source, AudioDecodeOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        if (source.Length > options.Limits.MaxInputBytes)
            throw new AudioLimitExceededException(
                $"The file has {source.Length} bytes, and the limit is {options.Limits.MaxInputBytes}."
            );
        return Open(source, options, null, null, cancellationToken);
    }

    /// <summary>Decodes one track of a file, however large that is.</summary>
    /// <param name="source">The bytes.</param>
    /// <param name="options">The limits.</param>
    /// <param name="wanted">The index of the track; null for the first that is a default one.</param>
    /// <param name="begin">Which time of the file is that of the first sample; null to find it.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    internal AudioStream Open(
        IByteSource source,
        AudioDecodeOptions options,
        int? wanted,
        TimeSpan? begin,
        CancellationToken cancellationToken
    )
    {
        AudioLimits limits = options.Limits;
        MediaReader reader = MediaSound.OpenReader(source, limits, cancellationToken);
        try
        {
            // Of how many damaged tracks the next is tried.
            const int MostFailures = 8;
            int failures = 0;
            FileFormatException? failure = null;
            IEnumerable<MediaTrack> tracks = reader
                .Tracks.Where(track => track.Kind == MediaKind.Audio && (wanted is null || track.Index == wanted))
                .OrderBy(track => track.IsDefault ? 0 : 1);
            foreach (MediaTrack one in tracks)
            {
                MediaTrack track = one;
                cancellationToken.ThrowIfCancellationRequested();
                AudioPacketDecoder? decoder = null;
                try
                {
                    if (DecodesAac && track.Codec == MediaCodecs.Aac)
                        track = AacAudio.Settle(reader, track, limits, cancellationToken);
                    decoder = Create(track, options);
                }
                catch (FileFormatException found) when (found is not AudioLimitExceededException && ++failures < MostFailures)
                {
                    failure ??= found;
                }

                if (decoder is not null)
                    return MediaAudioStream.Open(
                        new MediaSound(reader, track, decoder, Create, options, source.Length, begin),
                        source,
                        limits,
                        cancellationToken
                    );
            }

            if (failure is not null)
                throw failure;
            string names = string.Join(", ", tracks.Select(track => track.Codec).Distinct());
            throw new UnsupportedFormatException(
                names.Length == 0 ? "The file has no sound." : $"The sound of the file is not supported: {names}."
            );
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }

    private AudioPacketDecoder? Create(MediaTrack track, AudioDecodeOptions options) =>
        DecodesAac && track is { Codec: MediaCodecs.Aac, IsEncrypted: false }
            ? AacAudio.CreatePacketDecoder(track, options)
            : AudioPacketDecoder.TryCreate(track, options);
}
