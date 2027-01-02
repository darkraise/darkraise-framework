using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media;

namespace Darkraise.Audio.Aac;

/// <summary>
/// Turns on the decoding of AAC: low complexity, and high efficiency in both versions. Nothing decodes it unless a host calls one of
/// these, because AAC is under patents in some countries, and whoever distributes a decoder has to see to the licences.
/// </summary>
public static class AacAudio
{
    /// <summary>A registry of the same decoders that also plays the AAC in media files, and <c>.aac</c> files.</summary>
    /// <param name="registry">The registry.</param>
    /// <returns>The new registry.</returns>
    public static AudioDecoderRegistry WithAac(this AudioDecoderRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        bool hasMedia = registry.Decoders.Any(decoder => decoder is MediaAudioDecoder);
        return hasMedia
            ? new([.. registry.Decoders.Select(decoder => decoder is MediaAudioDecoder ? MediaAudioDecoder.WithAac() : decoder)])
            : registry.With(MediaAudioDecoder.WithAac());
    }

    /// <summary>Makes a decoder for the packets of a track of AAC.</summary>
    /// <param name="track">
    /// The track. Where its <see cref="MediaTrack.CodecData"/> does not say that high frequencies or a second channel are added to the
    /// sound, they are if <see cref="MediaTrack.SampleRate"/> is twice that of the data, and <see cref="MediaTrack.Channels"/> 2 where
    /// the data has one.
    /// </param>
    /// <param name="options">The limits; <see cref="AudioDecodeOptions.Default"/> when null.</param>
    /// <returns>The decoder.</returns>
    /// <exception cref="ArgumentException">The track is encrypted, or of another codec.</exception>
    /// <exception cref="FileFormatException">What the track says of its sound is damaged, passes a limit or is not supported.</exception>
    public static AudioPacketDecoder CreatePacketDecoder(MediaTrack track, AudioDecodeOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (track.Codec != MediaCodecs.Aac || track.IsEncrypted)
            throw new ArgumentException("The track is encrypted, or not of AAC.", nameof(track));
        return AacPacketDecoder.Create(track, (options ?? AudioDecodeOptions.Default).Limits);
    }

    /// <summary>Finds in the first packets what the head of a track leaves out, and says it in the track.</summary>
    internal static MediaTrack Settle(
        MediaReader reader,
        MediaTrack track,
        AudioLimits limits,
        CancellationToken cancellationToken
    )
    {
        // How many packets say it when nothing is added, and how many until what is added is described.
        const int Plain = 8,
            Most = 64,
            MostPlainRate = 48000;
        AacConfig config = AacConfig.Read(track.CodecData.Span);
        if (config.Layout is not { } layout || layout.Channels > limits.MaxChannels || track.IsEncrypted)
            return track;
        bool isMono = layout.Channels == 1;
        if (config is { HasHigh: not null, HasStereo: not null } || config.HasHigh is not null && !isMono)
            return track;
        if (config.HasHigh == false || config.SampleRate > MostPlainRate)
            return track with { SampleRate = config.SampleRate, Channels = layout.Channels };
        var decoder = new AacFrameDecoder(config, layout, true, isMono);
        try
        {
            reader.SelectTracks(track.Index);
            reader.Rewind(cancellationToken);
            for (int i = 0; i < Most && reader.TryRead(out MediaPacket packet, cancellationToken); i++)
            {
                decoder.TryDecode(packet.Data.Span);
                if (decoder.HasSeenStereo || decoder.HasSeenHigh && !isMono || !decoder.HasSeenHigh && i >= Plain)
                    break;
            }
        }
        catch (LimitExceededException exceeded)
        {
            throw new AudioLimitExceededException(exceeded.Message);
        }
        catch (FileFormatException)
        {
            // What comes before the damage is still heard, and tells enough.
        }

        reader.SelectTracks([.. Enumerable.Range(0, reader.Tracks.Count)]);
        reader.Rewind(cancellationToken);

        bool hasHigh = config.HasHigh ?? decoder.HasSeenHigh;
        return track with
        {
            SampleRate = hasHigh ? 2 * config.SampleRate : config.SampleRate,
            Channels = isMono && decoder.HasSeenStereo ? 2 : layout.Channels,
        };
    }
}
