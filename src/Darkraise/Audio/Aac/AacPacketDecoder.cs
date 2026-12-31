using Darkraise.Imaging;
using Darkraise.Media;

namespace Darkraise.Audio.Aac;

/// <summary>Decodes the packets of a track of AAC.</summary>
internal sealed class AacPacketDecoder : AudioPacketDecoder
{
    // In so many packets encoders say anew what the added frequencies are, of which the others only tell the changes.
    private const int HighLead = 24;

    private readonly AacFrameDecoder _decoder;
    private readonly float[] _samples;

    // How far apart the samples are that are heard: 2 when what doubled the rate is not wanted at that rate.
    private readonly int _stride;

    private AacPacketDecoder(AacConfig config, AacLayout layout, Kind kind, AudioLimits limits)
        : base("AAC", kind.SampleRate, kind.IsStereoMade ? 2 : layout.Channels, limits)
    {
        _stride = kind.HasHigh && kind.SampleRate == config.SampleRate ? 2 : 1;
        _decoder = new AacFrameDecoder(config, layout, kind.HasHigh, kind.IsStereoMade, _stride == 2);
        _samples = new float[_decoder.Sound[0].Length / _stride * Channels];
        LeadFrames = _samples.Length / Channels * (kind.HasHigh ? HighLead : 2);
    }

    internal static AacPacketDecoder Create(MediaTrack track, AudioLimits limits)
    {
        AacConfig config = AacConfig.Read(track.CodecData.Span);
        AacLayout layout = config.Layout ?? throw new MalformedFileException("The AAC sound does not tell its channels.");
        // Where the head does not say it, the track may.
        bool hasHigh = config.HasHigh ?? track.SampleRate == 2 * config.SampleRate,
            isStereoMade = hasHigh && layout.Channels == 1 && (config.HasStereo ?? track.Channels == 2);
        int rate = hasHigh && config.FullRate != config.SampleRate ? 2 * config.SampleRate : config.SampleRate;
        return new AacPacketDecoder(config, layout, new Kind(rate, hasHigh, isStereoMade), limits);
    }

    public override bool TryDecode(ReadOnlySpan<byte> packet, out ReadOnlySpan<float> samples)
    {
        samples = [];
        if (!_decoder.TryDecode(packet))
        {
            _decoder.Reset();
            return false;
        }

        float[][] sound = _decoder.Sound;
        for (int c = 0; c < sound.Length; c++)
        {
            float[] one = sound[c];
            for (int from = 0, to = c; from < one.Length; from += _stride, to += sound.Length)
                _samples[to] = one[from];
        }

        // Only a damaged packet, made to do so, can come to what is no number, and the next would go on with it.
        if (_samples.AsSpan().ContainsAnyExceptInRange(float.MinValue, float.MaxValue))
        {
            _decoder.Reset();
            return false;
        }

        samples = _samples;
        return true;
    }

    public override void Reset() => _decoder.Reset();

    private readonly record struct Kind(int SampleRate, bool HasHigh, bool IsStereoMade);
}
