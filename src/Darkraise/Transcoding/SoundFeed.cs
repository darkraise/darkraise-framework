using Darkraise.Audio;
using Darkraise.Audio.Aac;
using Darkraise.Audio.Encoders;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Media.Streaming;

namespace Darkraise.Transcoding;

/// <summary>Decodes one track of sound and encodes it anew.</summary>
internal sealed class SoundFeed : IDisposable
{
    // Each has a thread, and reads the file for itself.
    private const int MostTracks = 32;

    private readonly AudioStream _stream;
    private readonly AudioPacketEncoder _encoder;
    private readonly (float Left, float Right)[]? _sides;

    private SoundFeed(AudioStream stream, MediaTrack track, AudioConversion conversion)
    {
        int channels = stream.Info.Channels,
            wanted = Math.Min(channels, conversion.MaxChannels ?? channels);
        (_stream, Source) = (stream, track);
        _sides = wanted == channels ? null : ChannelMix.SidesOf(channels, channels == 4 && IsCross(track));
        _encoder = AudioPacketEncoder.Create(conversion.Encoder, stream.Info.SampleRate, wanted);
        Track = _encoder.Track with { Language = track.Language, Name = track.Name, IsDefault = track.IsDefault };
    }

    /// <summary>The track that is decoded.</summary>
    internal MediaTrack Source { get; }

    /// <summary>What it becomes.</summary>
    internal MediaTrack Track { get; }

    /// <summary>Opens the tracks of sound that can be decoded, but not more than 32.</summary>
    /// <exception cref="ArgumentException">The encoder cannot take the sound.</exception>
    /// <exception cref="UnsupportedFormatException">None of them can be.</exception>
    internal static List<SoundFeed> OpenAll(
        IByteSource source,
        IEnumerable<MediaTrack> tracks,
        AudioConversion conversion,
        TranscodeSettings settings,
        SourceTimes times,
        CancellationToken cancellationToken
    )
    {
        var feeds = new List<SoundFeed>();
        UnsupportedFormatException? failure = null;
        try
        {
            MediaAudioDecoder? decoder = settings.AudioDecoders.Decoders.OfType<MediaAudioDecoder>().FirstOrDefault();
            foreach (MediaTrack track in tracks)
            {
                if (feeds.Count == MostTracks)
                    break;
                AudioStream stream;
                try
                {
                    stream =
                        decoder?.Open(source, settings.AudioDecoding, track.Index, times.Begin, cancellationToken)
                        ?? throw new UnsupportedFormatException("The decoders have none for the sound of media files.");
                }
                catch (UnsupportedFormatException exception)
                {
                    failure ??=
                        track is { Codec: MediaCodecs.Aac, IsEncrypted: false } && decoder is { DecodesAac: false }
                            ? new UnsupportedFormatException(
                                "The sound is AAC, which is decoded only when a host adds it (WithAac)."
                            )
                            : exception;
                    continue;
                }

                try
                {
                    feeds.Add(new SoundFeed(stream, track, conversion));
                }
                catch
                {
                    stream.Dispose();
                    throw;
                }
            }

            if (feeds.Count == 0 && failure is not null)
                throw failure;
            return feeds;
        }
        catch
        {
            foreach (SoundFeed feed in feeds)
                feed.Dispose();
            throw;
        }
    }

    internal void Run(Action<MediaPacket> write, CancellationToken cancellationToken)
    {
        const int FramesAtOnce = 1 << 13;
        int channels = _stream.Info.Channels,
            wanted = Track.Channels;
        float[] samples = new float[FramesAtOnce * channels];
        float[] mixed = _sides is null ? samples : new float[FramesAtOnce * wanted];
        while (_stream.Read(samples, cancellationToken) is int count and > 0)
        {
            if (_sides is not null)
                ChannelMix.Mix(samples.AsSpan(0, count * channels), _sides, mixed, wanted);
            _encoder.Write(mixed.AsSpan(0, count * wanted));
            Drain();
        }

        _encoder.Finish();
        Drain();

        void Drain()
        {
            while (_encoder.TryTake(out MediaPacket packet))
            {
                cancellationToken.ThrowIfCancellationRequested();
                write(packet);
            }
        }
    }

    public void Dispose() => _stream.Dispose();

    // Four channels of AAC are mostly three in front and one behind, and those of other codecs two and two.
    private static bool IsCross(MediaTrack track)
    {
        if (track.Codec != MediaCodecs.Aac)
            return false;
        try
        {
            return AacConfig.Read(track.CodecData.Span).Layout is { } layout
                && Array.Exists(layout.Slots, slot => slot.Part == AacPart.Single);
        }
        catch (FileFormatException)
        {
            return false;
        }
    }
}
