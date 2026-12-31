namespace Darkraise.Media.Codecs;

/// <summary>Tells how many samples of sound the packets of a track have, in the order in which they come.</summary>
internal sealed class PacketSamples(MediaTrack track)
{
    private readonly VorbisConfig? _vorbis = track.Codec == MediaCodecs.Vorbis ? VorbisConfig.Read(track.CodecData) : null;

    private readonly int _aac = track.Codec == MediaCodecs.Aac ? AacConfig.Read(track.CodecData.Span).Samples : 0;

    /// <summary>Forgets the packets before, when others than those that follow them come next.</summary>
    internal void Reset() => _vorbis?.Reset();

    /// <summary>The samples of the next packet, at the sample rate of the track; 0 when that is not known.</summary>
    internal int Of(ReadOnlySpan<byte> packet) =>
        track.Codec switch
        {
            MediaCodecs.Aac => _aac > 0 ? _aac : AacConfig.SamplesPerPacket,
            MediaCodecs.Opus => OpusConfig.SamplesOf(packet),
            MediaCodecs.Mp3 => MpegAudioHeader.Read(packet)?.Samples ?? 0,
            MediaCodecs.Ac3 or MediaCodecs.Eac3 => Ac3Header.Read(packet)?.Samples ?? 0,
            MediaCodecs.Flac => FlacConfig.SamplesOf(packet),
            MediaCodecs.Vorbis => _vorbis?.SamplesOf(packet) ?? 0,
            _ => track.BitsPerSample / 8 * track.Channels is > 0 and var size ? packet.Length / size : 0,
        };
}

/// <summary>
/// Tells times of sound in samples. A file that keeps times in thousandths of a second tells them only nearly, so a packet that
/// begins about where the last one ended begins there.
/// </summary>
internal sealed class SampleClock(MediaTrack track)
{
    private readonly PacketSamples _samples = new(track);
    private readonly MediaTimeBase _own = MediaTimeBase.PerSecond(Math.Max(track.SampleRate, 1));

    // Opus tells itself how much earlier than heard it begins.
    private long? _next = track.Codec == MediaCodecs.Opus ? -OpusConfig.PreSkipOf(track.CodecData.Span) : null;

    /// <summary>When the last packet has been played whole, also what is not heard of it.</summary>
    internal long PlayedEnd => _next ?? 0;

    /// <summary>Whether the last packet was one of which nothing is heard, and not one of an unknown duration.</summary>
    internal bool IsUnheard { get; private set; }

    /// <summary>Tells when the next packet begins, and how many samples of it are heard.</summary>
    internal (long Time, long Duration) Next(in MediaPacket packet)
    {
        const int LeastPerSecond = 1000;
        long time = MediaTimeBase.Scale(packet.Time, track.TimeBase, _own),
            duration = MediaTimeBase.Scale(packet.Duration, track.TimeBase, _own),
            // Not only the unit counts: a file can tell thousandths in a finer one that it got from another.
            most = track.HasExactTimes
                ? 0
                : Math.Max(MediaTimeBase.Scale(1, track.TimeBase, _own), track.SampleRate / LeastPerSecond) + 1,
            samples = _samples.Of(packet.Data.Span);
        if (packet.Cut > 0 && samples > 0)
            duration = Math.Max(samples - MediaTimeBase.Scale(packet.Cut, MediaTimeBase.PerSecond(1_000_000_000), _own), 0);
        // Not Math.Abs: times that cannot be end at the smallest number, which has no opposite.
        if (_next is { } next && time - next >= -most && time - next <= most)
            time = next;
        if (
            samples > 0
            && packet.Cut == 0
            && (duration == 0 && !track.HasExactTimes || duration - samples >= -most && duration - samples <= most)
        )
            duration = samples;
        _next = time + (samples > 0 ? samples : duration);
        IsUnheard = packet.Cut > 0 && duration == 0;
        return (time, duration);
    }
}
