using Darkraise.Media;

namespace Darkraise.Audio.Mpeg;

/// <summary>Decodes the packets of MPEG audio, each of which is a frame.</summary>
internal sealed class MpegPacketDecoder : AudioPacketDecoder
{
    private readonly MpegFrameDecoder _decoder = new();
    private readonly float[] _samples = new float[2 * MpegFrameDecoder.MostSamples];

    internal MpegPacketDecoder(MediaTrack track, AudioLimits limits)
        : base("MPEG audio", track.SampleRate, track.Channels, limits) =>
        LeadFrames = MpegFrameDecoder.FramesBefore * MpegFrameDecoder.MostSamples;

    public override bool TryDecode(ReadOnlySpan<byte> packet, out ReadOnlySpan<float> samples)
    {
        samples = [];
        if (MpegHeader.Read(packet) is not { } header || header.Channels != Channels || header.SampleRate != SampleRate)
            return false;
        int length = header.Length > 0 ? header.Length : MpegFrameWalker.MostLength;
        if (header.Length == 0 && packet.Length > length)
            return false;
        packet = packet[..Math.Min(packet.Length, length)];
        // What cannot be decoded yet is as long, and silent.
        Span<float> own = _samples.AsSpan(0, header.Samples * Channels);
        _decoder.TryDecode(header, packet, own);
        samples = own;
        return true;
    }

    public override void Reset() => _decoder.Reset();
}
